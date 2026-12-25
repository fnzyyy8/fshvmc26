using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Melayani docker.exe: menyiapkan VM dan file proyek, lalu membalas dengan perintah SSH yang dijalankan docker.exe di terminalnya.
/// Berjalan di thread tampilan seperti ViewModel lain; pekerjaan berat dijalankan service di thread lain.
/// </summary>
public class CliHost : IDisposable
{
    const long AskBytes = 1L << 30;
    const int AskFiles = 50000;

    readonly AppState app;
    readonly string pipeName;
    readonly CancellationTokenSource stop = new CancellationTokenSource();

    public CliHost(AppState app, string pipeName)
    {
        this.app = app;
        this.pipeName = pipeName;
    }

    public void Start() => Listen();

    async void Listen()
    {
        while (!stop.IsCancellationRequested)
        {
            NamedPipeServerStream pipe = null;
            try
            {
                pipe = new NamedPipeServerStream(pipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                Serve(pipe);
            }
            catch (OperationCanceledException) { pipe?.Dispose(); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                pipe?.Dispose();
                app.Log("Perintah docker dari terminal belum bisa dilayani: " + e.Message);
                await Task.Delay(5000);
            }
        }
    }

    async void Serve(NamedPipeServerStream pipe)
    {
        using (pipe)
        using (var gone = CancellationTokenSource.CreateLinkedTokenSource(stop.Token))
        {
            var inbox = Channel.CreateUnbounded<CliMessage>();
            var reading = Receive(pipe, inbox.Writer, gone);
            try
            {
                var request = await Next(inbox, gone.Token);
                Func<CliMessage, Task> send = m => CliProtocol.Write(pipe, m, gone.Token);
                try
                {
                    await Handle(request, inbox, send, gone.Token);
                }
                catch (Exception e) when (!(e is OperationCanceledException) && !(e is IOException && gone.IsCancellationRequested))
                {
                    await send(new CliMessage { Type = "fail", Text = e.Message });
                }
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
            catch (ObjectDisposedException) { }
            if (!gone.IsCancellationRequested)
                gone.Cancel();
            await reading;
        }
    }

    /// <summary>Terus membaca, supaya terminal yang ditutup langsung ketahuan walaupun aplikasi sedang bekerja.</summary>
    static async Task Receive(Stream pipe, ChannelWriter<CliMessage> inbox, CancellationTokenSource gone)
    {
        try
        {
            using (var r = new StreamReader(pipe, null, true, -1, true))
                for (CliMessage m; (m = await CliProtocol.Read(r, gone.Token)) != null;)
                    inbox.TryWrite(m);
        }
        catch (OperationCanceledException) { }
        catch (ObjectDisposedException) { }
        inbox.TryComplete();
        if (!gone.IsCancellationRequested)
            gone.Cancel();
    }

    /// <summary>Pesan yang sudah diterima tetap dibaca walaupun koneksinya baru saja terputus.</summary>
    static async Task<CliMessage> Next(Channel<CliMessage> inbox, CancellationToken ct)
    {
        try
        {
            return await inbox.Reader.ReadAsync();
        }
        catch (ChannelClosedException) { throw new OperationCanceledException(ct); }
    }

    async Task Handle(CliMessage q, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        if (q.Type != "request" || q.Version != CliProtocol.Version)
            throw new InvalidOperationException("Versi perintah docker dan VM Control tidak sama. Tutup lalu buka ulang VM Control, kemudian ulangi perintahnya.");
        Action<string> info = async t =>
        {
            try
            {
                await send(new CliMessage { Type = "info", Text = t });
            }
            catch (Exception e) when (e is IOException || e is OperationCanceledException || e is ObjectDisposedException) { }
        };
        var args = q.Args ?? new string[0];
        Func<string, bool> taken = null;
        Func<CliPlan> create = () => CliPlan.Create(app.Config, args, q.Cwd, q.Env ?? new Dictionary<string, string>(), taken);
        var plan = create();
        using (app.BeginCommand(plan.Command.ChangesContainers))
        {
            await app.EnsureVm(info, ct);
            if (plan.Match != null)
            {
                if (plan.Match.IsNew)
                {
                    var first = plan.Match.Project.VmDir;
                    taken = await app.Sync.TakenFolders(plan.Match.Project.WindowsDir);
                    plan = create();
                    if (plan.Match.IsNew && plan.Match.Project.VmDir != first)
                        info("Folder " + first + " di VM sudah berisi data lain dan tidak disentuh. Proyek ini memakai " + plan.Match.Project.VmDir + ".");
                    await Confirm(plan.Match.Project, q.CanAsk, inbox, send, info, ct);
                    plan = create(); // terminal lain bisa sudah mendaftarkan folder ini selama pertanyaan tadi
                    if (plan.Match.IsNew)
                    {
                        app.Config.Projects.Add(plan.Match.Project);
                        app.Config.Save();
                        app.RaiseRefreshed();
                    }
                }
                await Flush(plan.Match.Project, info, ct);
            }
            if (plan.Command.ChangesContainers)
                app.Log("Terminal: docker " + DockerInfo.MaskText(string.Join(" ", args)));

            var before = DockerPorts.Of(app.Status.Containers);
            int code = await Execute(plan, q.Tty, inbox, send, ct);
            var refresh = plan.Command.ChangesContainers ? app.Refresh(false, true) : Task.CompletedTask;
            if (plan.Command.MayWriteFiles)
                await FetchFiles(plan.Match?.Project ?? app.Config.Projects.FirstOrDefault(x => ProjectFinder.ToVm(x, q.Cwd) != null), info, ct);
            if (code == 0 && plan.Command.LeavesRunning)
                await ShowAddresses(plan.Match?.Project, before, refresh, info);
            await send(new CliMessage { Type = "done", Code = code });
            await refresh; // terminal tidak perlu menunggu ini
        }
    }

    /// <summary>Menunggu port terbuka paling lama 5 detik, lalu menampilkan alamatnya. Kode keluar perintahnya tidak terpengaruh.</summary>
    async Task ShowAddresses(ProjectConfig p, List<PublishedPort> before, Task refresh, Action<string> info)
    {
        if (await Task.WhenAny(refresh, Task.Delay(10000)) != refresh || !refresh.IsCompletedSuccessfully)
            return; // VM terlalu sibuk; alamatnya tetap muncul di aplikasi
        using (var limit = new CancellationTokenSource(5000))
        {
            // Tanpa proyek: hanya port yang baru muncul karena perintah ini.
            var ports = p != null ? DockerPorts.Of(app.ContainersOf(p)) : DockerPorts.Of(app.Status.Containers).Except(before);
            var states = await app.WaitPorts(ports.Select(x => x.Port).ToHashSet(), limit.Token);
            var open = states.Where(x => x.Problem == null).Select(x => "localhost:" + x.Port + (x.Open ? "" : " (masih disambungkan)")).ToList();
            if (open.Count > 0)
                info("Alamat: " + string.Join(", ", open));
            foreach (var x in states.Where(x => x.Problem != null))
                info(x.Problem);
        }
    }

    /// <summary>Folder baru dan besar disalin hanya setelah disetujui.</summary>
    async Task Confirm(ProjectConfig p, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        var sync = new ProjectSync(app.Ssh, p, app.Log); // belum terdaftar, jadi tidak disimpan di SyncService
        var size = await Task.Run(() => sync.Measure());
        var text = size.Files.ToString("N0") + " file (" + (size.Bytes >> 20).ToString("N0") + " MB) dari " + p.WindowsDir;
        if (size.Bytes > AskBytes || size.Files > AskFiles)
        {
            if (!canAsk)
                throw new InvalidOperationException("Proyek baru ini besar: " + text + ". Jalankan perintahnya sekali langsung di terminal untuk menyetujui penyalinannya, atau tambahkan folder yang tidak perlu ke .gitignore.");
            await send(new CliMessage { Type = "ask", Text = "Salin " + text + " ke VM?" });
            var answer = await Next(inbox, ct);
            if (answer.Type != "answer" || !answer.Yes)
                throw new InvalidOperationException("Dibatalkan. Tidak ada file yang disalin.");
        }
        info("Proyek baru " + p.Name + ": menyalin " + text + "...");
        var skipped = await Task.Run(() => sync.SkippedFolders());
        if (skipped.Count > 0)
            info("Tidak disalin karena .gitignore: " + Some(skipped));
    }

    async Task Flush(ProjectConfig p, Action<string> info, CancellationToken ct)
    {
        if (!p.AutoSync)
        {
            info("Sinkronisasi otomatis " + p.Name + " mati, jadi perintah ini memakai file yang sudah ada di VM.");
            return;
        }
        var r = await app.Sync.Flush(p, ct);
        if (r.Missed.Count > 0)
            throw new InvalidOperationException("Perintah dibatalkan karena file ini sedang dikunci program lain: " + Some(r.Missed) + ". Tutup program itu, lalu ulangi.");
        if (r.Conflicts.Count > 0)
            info(r.Conflicts.Count + " file di VM lebih baru dan tidak ditimpa: " + Some(r.Conflicts));
        if (r.Kept.Count > 0)
            info(r.Kept.Count + " file sudah dihapus di Windows, tetapi dibiarkan di VM karena berubah di sana: " + Some(r.Kept));
        Explain(p, r, info);
        if (r.CrlfScripts.Count > 0)
            info("Skrip berakhiran baris Windows (CRLF) sering gagal di Linux: " + Some(r.CrlfScripts) + ". Tambahkan \"*.sh text eol=lf\" ke .gitattributes.");
    }

    /// <summary>File buatan container sudah ada di Windows saat perintahnya selesai. Kode keluar perintahnya tidak terpengaruh.</summary>
    async Task FetchFiles(ProjectConfig p, Action<string> info, CancellationToken ct)
    {
        if (p == null || !p.TwoWay || !p.AutoSync)
            return;
        try
        {
            Explain(p, await app.Sync.Flush(p, ct), info);
        }
        catch (Exception e) when (!(e is OperationCanceledException))
        {
            info("Perintahnya selesai, tetapi file dari VM belum bisa diambil: " + e.Message + " Akan dicoba lagi.");
        }
    }

    static void Explain(ProjectConfig p, SyncResult r, Action<string> info)
    {
        if (r.TwoVersions.Count > 0)
            info(r.TwoVersions.Count + " file berubah di Windows dan di VM. Satu versi dipakai, yang lain ada di folder cadangan proyek " + p.Name + ": " + Some(r.TwoVersions));
        if (r.Recovered.Count > 0)
            info(r.Recovered.Count + " file dihapus di VM, jadi versi Windows dipindahkan ke folder cadangan: " + Some(r.Recovered));
        if (r.Waiting.Count > 0)
            info(r.Waiting.Count + " file dihapus di VM tetapi masih ada di Windows. Jawab pertanyaannya di jendela VM Control.");
        if (r.Skipped.Count > 0)
            info(r.Skipped.Count + " file tidak disamakan: " + Some(r.Skipped.Select(s => s.Key + " (" + s.Value + ")").ToList()));
    }

    static string Some(List<string> names) => string.Join(", ", names.Take(5)) + (names.Count > 5 ? ", dan " + (names.Count - 5) + " lainnya" : "");

    // ---------- menjalankan ----------

    static string PidFile(string id) => "/tmp/vmcontrol-" + id + ".pid";

    public static string Script(string vmPath, IEnumerable<string> args, IReadOnlyDictionary<string, string> env, string id, IEnumerable<string> folders = null)
    {
        var dir = Shell.Quote(vmPath);
        return "echo $$ > " + PidFile(id) + "\n" +
            "mkdir -p " + string.Join(" ", (folders ?? new string[0]).Select(Shell.Quote).Prepend(dir)) + " && cd " + dir + " && exec env " + string.Concat(env.Select(e => Shell.Quote(e.Key + "=" + e.Value) + " ")) +
            "docker " + string.Join(" ", args.Select(Shell.Quote));
    }

    async Task<int> Execute(CliPlan plan, bool tty, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N").Substring(0, 12);
        var script = Script(plan.VmPath, plan.Args, plan.Env, id, plan.Folders);
        // Pilihan pertama yang dipakai ssh, jadi pesan "Connection closed" tidak muncul setelah tiap perintah.
        var arguments = "-o LogLevel=ERROR " + app.Ssh.Options(true) + (tty ? " -t " : " -T ") + app.Ssh.Target + " " +
            (tty ? SshClient.TerminalCommand(script) : SshClient.RemoteCommand(script, false));
        try
        {
            for (int attempt = 1; ; attempt++)
            {
                await send(new CliMessage { Type = "run", Exe = SshClient.SshExe, Arguments = arguments });
                var end = await Next(inbox, ct);
                if (end.Type != "exit")
                    throw new InvalidOperationException("Balasan docker.exe tidak dikenali. Tutup lalu buka ulang VM Control, kemudian ulangi perintahnya.");
                if (end.Code != 255)
                {
                    _ = app.Ssh.Run("rm -f " + PidFile(id), 20);
                    return end.Code;
                }
                // 255: bisa dari ssh sendiri. Tanpa file PID, perintahnya pasti belum pernah berjalan.
                var started = await app.Ssh.Run("test -e " + PidFile(id) + " && echo ADA || echo BELUM", 30);
                if (started.Out.Contains("BELUM") && attempt <= 3)
                    continue;
                _ = Kill(id);
                return end.Code;
            }
        }
        catch (Exception e) when (e is OperationCanceledException || e is IOException || e is ObjectDisposedException)
        {
            _ = Kill(id); // terminal ditutup: prosesnya di VM tidak boleh tertinggal
            throw new OperationCanceledException();
        }
    }

    /// <summary>Menghentikan seluruh grup proses: dengan sopan dulu, lalu TERM setelah 15 detik.</summary>
    Task Kill(string id) => app.Ssh.RunProcess(
        "f=" + PidFile(id) + "\n" +
        "for i in 1 2 3 4 5 6 7 8 9 10; do test -s $f && break; sleep 0.5; done\n" + // koneksi ssh bisa baru saja masuk
        "p=$(cat $f 2>/dev/null)\n" +
        "case \"$p\" in ''|*[!0-9]*) exit 0;; esac\n" +
        "kill -INT -- -$p 2>/dev/null\n" +
        "for i in $(seq 30); do kill -0 -- -$p 2>/dev/null || break; sleep 0.5; done\n" +
        "kill -TERM -- -$p 2>/dev/null\n" +
        "rm -f $f", 60);

    public void Dispose() => stop.Cancel();
}
