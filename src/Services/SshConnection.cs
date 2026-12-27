using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace VmControl;

/// <summary>
/// Satu koneksi SSH yang dipakai bergantian oleh semua perintah latar, supaya tidak login lagi setiap kali.
/// Tersambung saat pertama dibutuhkan, dan tersambung lagi sendiri setelah putus.
/// </summary>
public class SshConnection : IDisposable
{
    /// <param name="KnownHosts">File kunci server yang dikenal.</param>
    public record Endpoint(string User, int Port, string Key, string KnownHosts);

    /// <summary>Batas waktu pemeriksaan koneksi setelah sebuah perintah habis waktu.</summary>
    public const int ProbeSeconds = 15;

    /// <summary>
    /// Setelah login, VM yang sibuk bisa belasan detik baru menanggapi. Bawaan SSH.NET menyerah lebih dulu daripada batas waktu perintahnya.
    /// </summary>
    static readonly TimeSpan PatientTime = TimeSpan.FromMinutes(1);

    readonly Func<Endpoint> endpoint;
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    // sshd menerima paling banyak 10 perintah bersamaan per koneksi. Sisanya untuk pemeriksaan koneksi.
    readonly SemaphoreSlim slots = new SemaphoreSlim(8, 8);
    volatile Renci.SshNet.SshClient current;
    Endpoint connectedTo;
    volatile bool disposed;

    public SshConnection(Func<Endpoint> endpoint) { this.endpoint = endpoint; }

    /// <summary>
    /// Kode 255 berarti koneksinya yang gagal. Perintah yang terputus di tengah jalan tidak diulang, karena mungkin sudah berjalan.
    /// onLine dipanggil dari thread lain.
    /// </summary>
    public async Task<CmdResult> Run(string command, int timeoutSec, Action<string> onLine, CancellationToken ct)
    {
        var output = new Output(onLine);
        Renci.SshNet.SshClient client = null;
        bool entered = false;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            limit.CancelAfter(timeoutSec * 1000);
            try
            {
                await slots.WaitAsync(limit.Token).ConfigureAwait(false);
                entered = true;
                client = await Task.Run(() => Connected(limit.Token)).ConfigureAwait(false);
                return output.Result(await Execute(client, command, output, limit.Token).ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                var r = output.Result(-1);
                r.TimedOut = !ct.IsCancellationRequested;
                if (r.TimedOut && client != null)
                    _ = Probe(client);
                return r;
            }
            catch (SshAuthenticationException e) { return output.Result(255, "Permission denied: " + e.Message); }
            catch (Exception e) when (IsConnectionError(e))
            {
                if (client != null && (e is SshConnectionException || e is SocketException))
                    Forget(client);
                return output.Result(255, e.Message);
            }
            finally
            {
                if (entered)
                    slots.Release();
            }
        }
    }

    static bool IsConnectionError(Exception e) =>
        e is SshException || e is SocketException || e is IOException || e is ObjectDisposedException || e is InvalidOperationException;

    static async Task<int> Execute(Renci.SshNet.SshClient client, string command, Output output, CancellationToken ct)
    {
        var cmd = client.CreateCommand(command);
        try
        {
            var run = Task.Run(() => cmd.ExecuteAsync(), ct);
            var read = Task.WhenAll(Pump(cmd.OutputStream, output, false), Pump(cmd.ExtendedOutputStream, output, true));
            await run.WaitAsync(ct).ConfigureAwait(false);
            await read.WaitAsync(ct).ConfigureAwait(false);
            if (cmd.ExitStatus == null && !client.IsConnected)
                throw new SshConnectionException(T.ConnectionLost);
            return cmd.ExitStatus ?? 255;
        }
        finally
        {
            _ = Task.Run(() => Quiet(cmd.Dispose)); // menunggu balasan VM, jadi tidak ditunggu di sini
        }
    }

    static Task Pump(Stream from, Output to, bool error) => Task.Factory.StartNew(() =>
    {
        try
        {
            using (var r = new StreamReader(from, new UTF8Encoding(false)))
                for (string line; (line = r.ReadLine()) != null;)
                    to.Add(line, error);
        }
        catch (ObjectDisposedException) { }
    }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    async Task<Renci.SshNet.SshClient> Connected(CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var to = endpoint();
            var ready = current;
            if (ready != null && ready.IsConnected && to == connectedTo)
                return ready;
            _ = Drop();
            for (int attempt = 1; ; attempt++)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                bool changed = false;
                var client = Create(to, () => changed = true);
                try
                {
                    await client.ConnectAsync(ct).ConfigureAwait(false);
                    client.ConnectionInfo.Timeout = PatientTime;
                    connectedTo = to;
                    current = client;
                    if (disposed)
                        _ = Drop();
                    return client;
                }
                catch (Exception e)
                {
                    Quiet(client.Dispose);
                    if (changed)
                        throw new SshException(T.VmKeyChanged(to.Port, to.KnownHosts));
                    // Ditutup sebelum login: perintahnya pasti belum berjalan dan aman diulang.
                    if (attempt == 4 || !(e is SshConnectionException))
                        throw;
                }
                await Task.Delay(500 * attempt, ct).ConfigureAwait(false);
            }
        }
        finally { gate.Release(); }
    }

    static Renci.SshNet.SshClient Create(Endpoint to, Action changed)
    {
        var info = new ConnectionInfo("127.0.0.1", to.Port, to.User, new PrivateKeyAuthenticationMethod(to.User, new PrivateKeyFile(to.Key))) { Timeout = TimeSpan.FromSeconds(15) };
        // Minta jenis kunci yang sudah dikenal. Jenis lain dari server yang sama akan terlihat seperti kunci yang berubah.
        var types = KnownHosts.Types(to.KnownHosts, to.Port);
        if (types.Count > 0)
            foreach (var name in info.HostKeyAlgorithms.Keys.ToList())
                if (!types.Contains(name.StartsWith("rsa-sha2-") ? "ssh-rsa" : name))
                    info.HostKeyAlgorithms.Remove(name);
        var client = new Renci.SshNet.SshClient(info) { KeepAliveInterval = TimeSpan.FromSeconds(20) };
        client.HostKeyReceived += (_, e) =>
        {
            e.CanTrust = KnownHosts.Trust(to.KnownHosts, to.Port, e.HostKey);
            if (!e.CanTrust)
                changed();
        };
        return client;
    }

    /// <summary>Jaringan yang diam tidak dilaporkan SSH.NET. Koneksi yang tidak menjawab dibuang, supaya perintah berikutnya tersambung ulang.</summary>
    async Task Probe(Renci.SshNet.SshClient client)
    {
        try
        {
            using (var limit = new CancellationTokenSource(ProbeSeconds * 1000))
                await Execute(client, "true", new Output(null), limit.Token).ConfigureAwait(false);
            return;
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (IsConnectionError(e)) { }
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (current == client)
                _ = Drop();
        }
        finally { gate.Release(); }
    }

    /// <summary>
    /// SSH.NET memberi tahu perintahnya lebih dulu, baru menandai koneksinya putus. Tanpa ini, perintah yang dikirim di antaranya memakai koneksi mati.
    /// Koneksi baru yang sudah menggantikannya tidak tersentuh.
    /// </summary>
    void Forget(Renci.SshNet.SshClient client)
    {
        if (Interlocked.CompareExchange(ref current, null, client) == client)
            _ = Task.Run(() => Quiet(client.Dispose));
    }

    Task Drop()
    {
        var old = current;
        current = null;
        return old == null ? Task.CompletedTask : Task.Run(() => Quiet(old.Dispose));
    }

    static void Quiet(Action close)
    {
        try
        {
            close();
        }
        catch (Exception e) when (IsConnectionError(e)) { }
    }

    /// <summary>Pamit dengan benar: QEMU tidak meneruskan koneksi yang diputus paksa ke VM.</summary>
    public void Dispose()
    {
        disposed = true;
        Drop().Wait(2000);
    }

    sealed class Output
    {
        readonly StringBuilder so = new StringBuilder(), se = new StringBuilder();
        readonly Action<string> onLine;
        bool closed;
        public Output(Action<string> onLine) { this.onLine = onLine; }

        public void Add(string line, bool error)
        {
            lock (so)
            {
                if (closed)
                    return;
                (error ? se : so).Append(line).Append('\n');
            }
            onLine?.Invoke(line);
        }

        public CmdResult Result(int code, string error = null)
        {
            lock (so)
            {
                closed = true;
                return new CmdResult { Code = code, Out = so.ToString(), Err = se + error };
            }
        }
    }
}
