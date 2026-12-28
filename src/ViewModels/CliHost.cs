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
/// Melayani docker.exe dan vmc.exe: menyiapkan VM dan file proyek, lalu membalas dengan perintah SSH yang dijalankan program itu di terminalnya.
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
                app.Log(T.TerminalUnavailable(e.Message));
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
        if (q.Type is not ("request" or "exec") || q.Version != CliProtocol.Version)
            throw new InvalidOperationException(T.VersionMismatch);
        Action<string> info = async t =>
        {
            try
            {
                await send(new CliMessage { Type = "info", Text = t });
            }
            catch (Exception e) when (e is IOException || e is OperationCanceledException || e is ObjectDisposedException) { }
        };
        var args = q.Args ?? new string[0];
        if (q.Type == "exec")
        {
            await InContainer(q, args, inbox, send, info, ct);
            return;
        }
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
                        info(T.FolderTaken(first, plan.Match.Project.VmDir));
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
                var set = plan.ReadSet();
                if (plan.Command.CreatesContainers)
                    await app.Keeper.Prepare(plan.Match.Project, set, info, ct);
                plan.Attach(set, app.Keeper.FileFor(app.Config.Projects.FirstOrDefault(p => p.Name == plan.Match.Project.Name), set, plan.Command.CreatesContainers));
            }
            if (plan.Command.ChangesContainers)
                app.Log(T.FromTerminal(DockerInfo.MaskText(string.Join(" ", args))));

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

    /// <summary>"vmc php artisan migrate": dijalankan di container proyek yang sedang berjalan. VM dan container yang mati tidak dinyalakan.</summary>
    async Task InContainer(CliMessage q, string[] args, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        string asked = null;
        if (args.Length > 0 && args[0].StartsWith('-'))
        {
            if (args[0] is not ("-s" or "--service") || args.Length < 2)
                throw new InvalidOperationException(T.VmcOption(args[0]));
            asked = args[1];
            args = args.Skip(2).ToArray();
        }
        var match = ProjectFinder.Find(app.Config, q.Cwd);
        if (match.IsNew)
            throw new InvalidOperationException(T.VmcNoProject(match.Project.WindowsDir));
        using (app.BeginCommand(false))
        {
            if (!SetupService.Needed(app.Config) && app.Power == PowerPhase.None && !await Task.Run(() => app.Qemu.IsRunning))
                throw new InvalidOperationException(T.VmcVmOff);
            await app.EnsureVm(info, ct); // VM yang sedang menyala ditunggu
            var r = await app.Ssh.Run(ServicePicker.Script, 60, false, null, ct);
            if (!r.Ok)
                throw new InvalidOperationException(T.DockerNotAnswering);
            var p = match.Project;
            var near = ServicePicker.Near(ServicePicker.Parse(r.Out), p, match.VmPath);
            if (near.Count == 0)
                throw new InvalidOperationException(T.VmcNoContainer(p.Name));
            var service = asked ?? await Service(near, p, match.VmPath, q.CanAsk, inbox, send, ct);
            var all = near.Where(c => c.Service == service).ToList();
            if (all.Count == 0)
                throw new InvalidOperationException(T.VmcNoService(service, string.Join(", ", near.Select(c => c.Service).Distinct())));
            if (args.Length == 0)
            {
                Remember(p, near[0].WorkingDir, service);
                info(T.VmcChosen(p.Name, service));
                await send(new CliMessage { Type = "done" });
                return;
            }
            var target = all.FirstOrDefault(c => c.Running) ?? throw new InvalidOperationException(Stopped(all));
            await Flush(p, info, ct);
            var inside = target.Inside(match.VmPath);
            var plan = new CliPlan
            {
                VmPath = p.VmDir,
                Env = new Dictionary<string, string>(),
                Args = new[] { "exec", "-i" }.Concat(q.Tty ? ["-t"] : []).Concat(inside == null ? [] : ["-w", inside]).Append(target.Name).Concat(args.Select(ServicePicker.Argument)).ToList()
            };
            int code = await Execute(plan, q.Tty, inbox, send, ct);
            await FetchFiles(p, info, ct);
            await send(new CliMessage { Type = "done", Code = code });
        }
    }

    static string Stopped(IReadOnlyList<ServiceContainer> all) => all.FirstOrDefault(c => c.State == "restarting") is ServiceContainer looping
        ? T.VmcRestarting(looping.Name, looping.Service) : T.VmcContainerOff(string.Join(", ", all.Select(c => c.Name)));

    /// <summary>Ditanyakan hanya jika ada beberapa layanan yang mungkin, lalu diingat.</summary>
    async Task<string> Service(List<ServiceContainer> near, ProjectConfig p, string vmPath, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        if (p.Services.TryGetValue(near[0].WorkingDir, out var known) && near.Any(c => c.Service == known))
            return known;
        var options = ServicePicker.Services(near, p, vmPath);
        if (options.Count == 1)
            return options[0];
        var those = near.Where(c => options.Contains(c.Service)).ToList();
        if (!those.Any(c => c.Running))
            throw new InvalidOperationException(Stopped(those));
        if (!canAsk)
            throw new InvalidOperationException(T.VmcManyServices(string.Join(", ", options), options[0]));
        await send(new CliMessage { Type = "choose", Text = T.VmcWhichService(p.Name), Args = options.ToArray() });
        var answer = await Next(inbox, ct);
        if (answer.Type != "answer" || answer.Code < 1 || answer.Code > options.Count)
            throw new InvalidOperationException(T.VmcNotChosen);
        Remember(p, near[0].WorkingDir, options[answer.Code - 1]);
        return options[answer.Code - 1];
    }

    void Remember(ProjectConfig project, string workingDir, string service)
    {
        var p = app.Config.Projects.FirstOrDefault(x => x.Name == project.Name) ?? project; // setelannya bisa disimpan selama pertanyaan tadi
        p.Services = new Dictionary<string, string>(p.Services) { [workingDir] = service };
        app.Config.Save();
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
            foreach (var line in AddressLines(states, port => app.OwnerOf(port)?.Name))
                info(line);
        }
    }

    /// <summary>Port yang berpindah karena program Windows, alamat yang bisa dibuka, lalu port yang bermasalah.</summary>
    public static List<string> AddressLines(IReadOnlyList<PortState> states, Func<int, string> project)
    {
        var good = states.Where(x => x.Problem == null).ToList();
        var lines = good.Where(x => x.Holder != null && x.Asked == x.Port).Select(x => T.PortMoved(x.Port, x.Holder, project(x.Port), x.Local)).ToList();
        if (good.Count > 0)
            lines.Add(T.Addresses(string.Join(", ", good.Select(Address))));
        lines.AddRange(states.Where(x => x.Problem != null).Select(x => x.Problem));
        return lines;
    }

    static string Address(PortState x)
    {
        var text = "localhost:" + x.Local;
        // Pemakainya sudah disebut di atas, atau sebelum container dibuat.
        if (x.Local != x.Asked && (x.Holder == null || x.Asked != x.Port))
            text = T.AddressAsked(text, x.Asked);
        return x.Open ? text : T.StillConnecting(text);
    }

    /// <summary>Folder baru dan besar disalin hanya setelah disetujui.</summary>
    async Task Confirm(ProjectConfig p, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        var sync = new ProjectSync(app.Ssh, p, app.Log); // belum terdaftar, jadi tidak disimpan di SyncService
        var size = await Task.Run(() => sync.Measure());
        var text = T.CopySize(size.Files, size.Bytes >> 20, p.WindowsDir);
        if (size.Bytes > AskBytes || size.Files > AskFiles)
        {
            if (!canAsk)
                throw new InvalidOperationException(T.BigProject(text));
            await send(new CliMessage { Type = "ask", Text = T.AskCopy(text) });
            var answer = await Next(inbox, ct);
            if (answer.Type != "answer" || !answer.Yes)
                throw new InvalidOperationException(T.CopyDeclined);
        }
        info(T.NewProject(p.Name, text));
        var skipped = await Task.Run(() => sync.SkippedFolders());
        if (skipped.Count > 0)
            info(T.SkippedByGitIgnore(Some(skipped)));
    }

    async Task Flush(ProjectConfig p, Action<string> info, CancellationToken ct)
    {
        if (!p.AutoSync)
        {
            info(T.AutoSyncOff(p.Name));
            return;
        }
        var r = await app.Sync.Flush(p, ct);
        if (r.Missed.Count > 0)
            throw new InvalidOperationException(T.FilesLocked(Some(r.Missed)));
        if (r.Conflicts.Count > 0)
            info(T.NewerInVm(r.Conflicts.Count, Some(r.Conflicts)));
        if (r.Kept.Count > 0)
            info(T.KeptInVm(r.Kept.Count, Some(r.Kept)));
        Explain(p, r, info);
        if (r.CrlfScripts.Count > 0)
            info(T.CrlfScripts(Some(r.CrlfScripts)));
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
            info(T.FetchFailed(e.Message));
        }
    }

    static void Explain(ProjectConfig p, SyncResult r, Action<string> info)
    {
        if (r.TwoVersions.Count > 0)
            info(T.ChangedOnBothSides(r.TwoVersions.Count, p.Name, Some(r.TwoVersions)));
        if (r.Recovered.Count > 0)
            info(T.MovedToRecovery(r.Recovered.Count, Some(r.Recovered)));
        if (r.Waiting.Count > 0)
            info(T.WaitingForAnswer(r.Waiting.Count));
        if (r.Skipped.Count > 0)
            info(T.NotSynced(r.Skipped.Count, Some(r.Skipped.Select(s => s.Key + " (" + s.Value + ")").ToList())));
    }

    static string Some(List<string> names)
    {
        var first = string.Join(", ", names.Take(5));
        return names.Count > 5 ? T.AndMore(first, names.Count - 5) : first;
    }

    // ---------- menjalankan ----------

    static string PidFile(string id) => "/tmp/vmcontrol-" + id + ".pid";

    public static string Script(string vmPath, IEnumerable<string> args, IReadOnlyDictionary<string, string> env, string id, IEnumerable<string> folders = null, string before = null)
    {
        var dir = Shell.Quote(vmPath);
        return "echo $$ > " + PidFile(id) + "\n" + (before == null ? "" : before + " && ") +
            "mkdir -p " + string.Join(" ", (folders ?? new string[0]).Select(Shell.Quote).Prepend(dir)) + " && cd " + dir + " && exec env " + string.Concat(env.Select(e => Shell.Quote(e.Key + "=" + e.Value) + " ")) +
            "docker " + string.Join(" ", args.Select(Shell.Quote));
    }

    async Task<int> Execute(CliPlan plan, bool tty, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N").Substring(0, 12);
        var script = Script(plan.VmPath, plan.Args, plan.Env, id, plan.Folders, plan.Before);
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
                    throw new InvalidOperationException(T.UnknownReply);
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
