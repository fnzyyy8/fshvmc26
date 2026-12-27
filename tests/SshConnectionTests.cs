using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Koneksi SSH bersama. Jaringan "diputus" di perantara lokal, bukan di VM.</summary>
static partial class Tests
{
    static byte[] HostKey(string type, byte fill)
    {
        var name = Encoding.ASCII.GetBytes(type);
        return new byte[] { 0, 0, 0, (byte)name.Length }.Concat(name).Concat(new byte[] { 0, 0, 0, 4, fill, fill, fill, fill }).ToArray();
    }

    static void KnownHostsRules()
    {
        var file = Path.Combine(TempDir(), "data", "known_hosts");
        byte[] a = HostKey("ssh-ed25519", 1), b = HostKey("ssh-ed25519", 2), rsa = HostKey("ssh-rsa", 1);
        Ok(KnownHosts.Trust(file, 2222, a) && File.ReadAllText(file).Trim() == "[127.0.0.1]:2222 ssh-ed25519 " + Convert.ToBase64String(a), "kunci server pertama disimpan dengan format ssh.exe");
        Ok(KnownHosts.Trust(file, 2222, a) && File.ReadAllLines(file).Length == 1, "kunci yang sama diterima tanpa disimpan ulang");
        Ok(!KnownHosts.Trust(file, 2222, b) && !KnownHosts.Trust(file, 2222, rsa) && File.ReadAllLines(file).Length == 1, "kunci yang berbeda ditolak");
        Ok(KnownHosts.Trust(file, 2299, b), "port lain punya kunci sendiri");
        Ok(string.Join(",", KnownHosts.Types(file, 2222)) == "ssh-ed25519" && KnownHosts.Types(file + "x", 2222).Count == 0, "jenis kunci yang dikenal");
        File.WriteAllText(file, "[127.0.0.1]:2222 ssh-ed25519 " + Convert.ToBase64String(a)); // tanpa baris baru di akhir
        Ok(KnownHosts.Trust(file, 2299, b) && File.ReadAllLines(file).Length == 2, "baris terakhir tanpa akhiran tidak tersambung");
    }

    sealed class Proxy : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        readonly List<TcpClient> open = new();
        public volatile bool Frozen;
        /// <summary>Data ditahan dulu, tidak dibuang: VM yang sangat sibuk.</summary>
        public volatile bool Held;
        public int Connections;
        public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
        public Proxy(int target) { listener.Start(); _ = Accept(target); }
        async Task Accept(int target)
        {
            try
            {
                while (true)
                {
                    var a = await listener.AcceptTcpClientAsync();
                    Interlocked.Increment(ref Connections);
                    var b = new TcpClient();
                    await b.ConnectAsync("127.0.0.1", target);
                    a.NoDelay = b.NoDelay = true;
                    lock (open)
                    { open.Add(a); open.Add(b); }
                    _ = Copy(a, b);
                    _ = Copy(b, a);
                }
            }
            catch (Exception e) when (e is SocketException || e is ObjectDisposedException) { }
        }
        async Task Copy(TcpClient from, TcpClient to)
        {
            var buf = new byte[65536];
            try
            {
                for (int n; (n = await from.GetStream().ReadAsync(buf)) > 0;)
                {
                    while (Held)
                        await Task.Delay(50);
                    if (!Frozen)
                        await to.GetStream().WriteAsync(buf.AsMemory(0, n));
                }
            }
            catch (Exception e) when (e is IOException || e is ObjectDisposedException || e is InvalidOperationException) { }
            from.Dispose();
            to.Dispose();
        }
        public void Drop() { lock (open) { foreach (var c in open) c.Dispose(); open.Clear(); } Frozen = false; }
        public void Dispose() { listener.Stop(); Drop(); }
    }

    static async Task ConnectionLive(AppConfig cfg)
    {
        int real = cfg.SshPort;
        using var proxy = new Proxy(real);
        cfg.SshPort = proxy.Port;
        using var ssh = new SshClient(cfg);

        var r = await ssh.Run("echo keluar; echo salah >&2; printf tanpa-akhir; exit 7");
        Ok(r.Code == 7 && r.Out == "keluar\ntanpa-akhir\n" && r.Err == "salah\n", "kode keluar, stdout, dan stderr terpisah: " + r.Code + " " + r.Out.Replace("\n", "|") + r.Err.Trim());
        r = await ssh.Run("cat; echo selesai", 15);
        Ok(r.Ok && r.Out == "selesai\n", "perintah yang membaca stdin tidak menggantung");

        var ms = new List<double>();
        for (int i = 0; i < 10; i++)
        {
            var w = Stopwatch.StartNew();
            await ssh.Run("true");
            ms.Add(w.Elapsed.TotalMilliseconds);
        }
        Ok(proxy.Connections == 1, "semua perintah lewat satu koneksi, nilai tengah " + (int)ms.OrderBy(x => x).ElementAt(5) + " ms");

        // Uji 0E: tunnel SSH.NET kadang memotong data. Keluaran perintah tidak boleh ikut terpotong.
        int whole = 0;
        for (int round = 0; round < 8; round++)
            whole += (await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => ssh.Run("seq 1 20000; seq 1 2000 >&2", 60))))
                .Count(x => x.Ok && x.Out.Length == 108894 && x.Out.EndsWith("\n20000\n") && x.Err.EndsWith("\n2000\n"));
        Ok(whole == 96, "keluaran besar dan bersamaan utuh: " + whole + " dari 96");

        var lines = new System.Collections.Concurrent.ConcurrentQueue<string>();
        var slow = ssh.Run("echo mulai; sleep 30", 40, false, lines.Enqueue);
        Ok(await Eventually(() => lines.Contains("mulai")) && !slow.IsCompleted, "baris diteruskan selagi perintah berjalan");
        var t0 = Stopwatch.StartNew();
        proxy.Drop();
        r = await slow;
        Ok(r.Code == 255 && !r.TimedOut && r.Err != "" && t0.Elapsed.TotalSeconds < 10, "koneksi putus di tengah perintah dilaporkan, tidak diulang: " + r.Code + " " + r.Message);
        r = await ssh.Run("echo pulih");
        Ok(r.Out == "pulih\n" && proxy.Connections == 2, "perintah berikutnya tersambung lagi sendiri: " + r.Code + " " + r.Message + ", koneksi " + proxy.Connections);

        // Tepat setelah putus, koneksi lama sempat masih terlihat hidup.
        int stale = 0;
        for (int round = 0; round < 15; round++)
        {
            lines.Clear();
            slow = ssh.Run("echo mulai; sleep 30", 40, false, lines.Enqueue);
            await Eventually(() => lines.Contains("mulai"));
            proxy.Drop();
            await slow;
            r = await ssh.Run("echo pulih");
            if (r.Out != "pulih\n")
                stale++;
        }
        Ok(stale == 0, "perintah tepat setelah koneksi putus tidak memakai koneksi mati: " + stale + " dari 15 gagal");
        int before = proxy.Connections;

        t0.Restart();
        r = await ssh.Run("echo awal; sleep 20", 3);
        Ok(r.TimedOut && r.Out == "awal\n" && t0.Elapsed.TotalSeconds < 6, "batas waktu dihormati, keluaran sebelumnya tetap ada");
        Ok((await ssh.Run("echo tetap")).Out == "tetap\n" && proxy.Connections == before, "satu perintah yang habis waktu tidak memutus koneksi yang sehat");

        proxy.Frozen = true;
        r = await ssh.Run("true", 3);
        Ok(r.TimedOut, "jaringan diam: perintah habis waktu");
        await Task.Delay(SshConnection.ProbeSeconds * 1000 + 1000); // koneksi diperiksa, lalu dibuang
        proxy.Frozen = false;
        Ok((await ssh.Run("echo pulih")).Out == "pulih\n" && proxy.Connections == before + 1, "koneksi yang diam diganti: " + proxy.Connections);

        proxy.Held = true;
        _ = Task.Delay(18000).ContinueWith(_ => proxy.Held = false);
        t0.Restart();
        r = await ssh.Run("echo sabar", 45);
        proxy.Held = false;
        Ok(r.Out == "sabar\n" && proxy.Connections == before + 1, "VM yang baru menjawab setelah " + (int)t0.Elapsed.TotalSeconds + " detik tetap ditunggu: " + r.Message);

        using (var stop = new CancellationTokenSource())
        {
            var run = ssh.Run("sleep 20", 30, false, null, stop.Token);
            await Task.Delay(500);
            t0.Restart();
            stop.Cancel();
            r = await run;
            Ok(!r.Ok && !r.TimedOut && t0.Elapsed.TotalSeconds < 3, "pembatalan langsung kembali");
        }

        var known = Path.Combine(cfg.DataDir, "known_hosts");
        var text = File.ReadAllText(known);
        File.WriteAllText(known, "[127.0.0.1]:" + proxy.Port + " ssh-ed25519 " + Convert.ToBase64String(HostKey("ssh-ed25519", 9)) + "\n");
        using (var other = new SshClient(cfg))
        {
            r = await other.Run("echo masuk");
            Ok(r.Code == 255 && r.Out == "" && r.Err.Contains("HOST IDENTIFICATION") && r.Err.Contains(known), "kunci server yang berubah ditolak: " + r.Message);
        }
        File.WriteAllText(known, text);
        cfg.SshPort = real;
    }
}
