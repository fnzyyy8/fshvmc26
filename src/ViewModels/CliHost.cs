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
    /// <summary>Perintah yang prosesnya di VM mungkin masih berjalan.</summary>
    readonly HashSet<string> active = new HashSet<string>();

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
                Func<CliMessage, Task> send = m =>
                {
                    m.Text = Lang.English(m.Text);
                    return CliProtocol.Write(pipe, m, gone.Token);
                };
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
            await Exec(q, args, inbox, send, info, ct);
            return;
        }
        if (q.Vmc)
            ProjectFinder.Registered(app.Config, q.Cwd);
        var plan = CliPlan.Create(app.Config, args, q.Cwd, q.Env ?? new Dictionary<string, string>());
        if (plan.Match is { IsNew: true })
            throw new InvalidOperationException(T.VmcNoProject(plan.Match.Project.WindowsDir));
        using (app.BeginCommand(plan.Command.ChangesContainers))
        {
            await app.EnsureVm(info, ct);
            if (plan.Match != null)
            {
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
            if (plan.Command.ChangesContainers && plan.Match != null)
                app.Sync.PackagesSoon(plan.Match.Project);
            if (code == 0 && plan.Command.LeavesRunning)
                await ShowAddresses(plan.Match?.Project, before, refresh, info);
            await send(new CliMessage { Type = "done", Code = code });
            await refresh; // terminal tidak perlu menunggu ini
        }
    }

    /// <summary>
    /// "vmc php artisan migrate". Proyek dengan file compose: di container-nya yang sedang berjalan, atau di container sementara jika mati atau belum ada.
    /// Proyek lain: langsung di VM, seperti komputer biasa.
    /// </summary>
    async Task Exec(CliMessage q, string[] args, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        if (args.Length > 0 && args[0] == "init")
        {
            await Register(q, args.Length, inbox, send, info, ct);
            return;
        }
        var match = ProjectFinder.Registered(app.Config, q.Cwd);
        if (args.Length == 1 && args[0] == "ping") // "vmc ping db" tetap program ping di container
        {
            await Ping(match.Project, send, info);
            return;
        }
        if (args.Length == 1 && args[0] == "langs")
        {
            await ListLanguages(match, send, info, ct);
            return;
        }
        if (args.Length > 0 && args[0] == "install")
        {
            await Install(q, args.Skip(1).ToList(), inbox, send, info, ct);
            return;
        }
        if (args.Length > 0 && args[0] == "git")
            throw new InvalidOperationException(T.VmcGit);
        string asked = null;
        var env = new List<string>();
        while (args.Length > 0 && args[0].StartsWith('-'))
        {
            if (args[0] is not ("-s" or "--service" or "-e" or "--env") || args.Length < 2)
                throw new InvalidOperationException(T.VmcOption(args[0]));
            if (args[0] is "-e" or "--env")
                env.Add(TerminalInput.Variable(args[1], q.Env));
            else
                asked = args[1];
            args = args.Skip(2).ToArray();
        }
        if (args.Length == 0 && (asked == null || env.Count > 0))
            throw new InvalidOperationException(T.VmcOption(env.Count > 0 ? "-e" : "-s"));
        if (args.Length > 0)
        {
            var known = TerminalInput.Variables(match.Project, q.Cwd, q.Env, env);
            if (known.Count > 0)
                info(T.VmcVariables(string.Join(", ", known.Select(v => v.Substring(0, v.IndexOf('='))))));
            env.InsertRange(0, known);
        }
        bool compose = ProjectFinder.HasCompose(match.Project, q.Cwd);
        using (app.BeginCommand(false))
        {
            if (compose && !SetupService.Needed(app.Config) && app.Power == PowerPhase.None && !await Task.Run(() => app.Qemu.IsRunning))
                throw new InvalidOperationException(T.VmcVmOff);
            await app.EnsureVm(info, ct);
            var r = await app.Ssh.Run(ServicePicker.Script, 60, false, null, ct);
            if (!r.Ok)
                throw new InvalidOperationException(T.DockerNotAnswering);
            var near = ServicePicker.Near(ServicePicker.Parse(r.Out), match.Project, match.VmPath, asked != null);
            if (near.Count > 0)
                await InContainer(q, args, env, asked, match, near, inbox, send, info, ct);
            else if (compose || asked != null)
                await InTemporary(q, args, env, asked, match, T.VmcNoContainer(match.Project.Name), inbox, send, info, ct);
            else
                await InVm(q, args, env, match, inbox, send, info, ct);
        }
    }

    async Task InContainer(CliMessage q, string[] args, List<string> env, string asked, ProjectMatch match, List<ServiceContainer> near, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        var p = match.Project;
        var service = asked ?? await Service(near, p, match.VmPath, args.Length > 0 ? TerminalInput.Program(args[0]) : "", q.CanAsk, inbox, send, ct);
        var all = near.Where(c => c.Service == service).ToList();
        if (service == null || all.Count == 0 || args.Length > 0 && !all.Any(c => c.Running))
        {
            if (all.Any(c => c.State == "restarting"))
                throw new InvalidOperationException(Stopped(all));
            await InTemporary(q, args, env, service, match, asked != null && all.Count == 0 ? T.VmcNoService(asked, string.Join(", ", near.Select(c => c.Service).Distinct())) : Stopped(all.Count > 0 ? all : near), inbox, send, info, ct);
            return;
        }
        if (args.Length == 0)
        {
            Remember(p, near[0].WorkingDir, service);
            info(T.VmcChosen(p.Name, service));
            await send(new CliMessage { Type = "done" });
            return;
        }
        var target = all.First(c => c.Running);
        await Flush(p, info, ct);
        var inside = target.Inside(match.VmPath);
        Func<string, string> typed = a => TerminalInput.Argument(a, p, target.Inside, TerminalInput.FromGitBash(q.Env));
        var plan = new CliPlan
        {
            VmPath = p.VmDir,
            Folders = [match.VmPath], // folder kosong tidak disinkronkan, jadi bisa belum ada di VM
            Env = new Dictionary<string, string>(),
            Args = new[] { "exec", "-i" }.Concat(q.Tty ? ["-t"] : []).Concat(inside == null ? [] : ["-w", inside]).Concat(env.SelectMany(v => new[] { "-e", typed(v) })).Append(target.Name).Concat(args.Select(typed)).ToList()
        };
        int code = await Execute(plan, q.Tty, inbox, send, ct);
        await FetchFiles(p, info, ct);
        await send(new CliMessage { Type = "done", Code = code });
    }

    /// <summary>Container layanannya mati atau belum ada. Container proyek dan layanan lain tidak dinyalakan.</summary>
    /// <param name="service">null jika belum dipilih.</param>
    /// <param name="unknown">Pesan jika file compose-nya tidak ditemukan dari folder ini.</param>
    async Task InTemporary(CliMessage q, string[] args, List<string> env, string service, ProjectMatch match, string unknown, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        var p = match.Project;
        await Flush(p, info, ct); // file compose dibaca di VM
        var name = "vmc-" + Guid.NewGuid().ToString("N").Substring(0, 12);
        var plan = CliPlan.Create(app.Config, TemporaryRun.Arguments("x", null, name, q.Tty, []), q.Cwd, q.Env ?? new Dictionary<string, string>());
        var set = plan.ReadSet() ?? throw new InvalidOperationException(unknown);
        var r = await app.Ssh.Run(PortKeeper.ReadScript(set), 60, false, null, ct);
        if (!r.Ok)
            throw new InvalidOperationException(T.VmcComposeUnreadable(p.Name, r.Message));
        var all = TemporaryRun.Read(r.Out);
        if (all.Count == 0)
            throw new InvalidOperationException(unknown);
        if (service != null && all.All(s => s.Service != service))
            throw new InvalidOperationException(T.VmcNoService(service, string.Join(", ", all.Select(s => s.Service))));
        var folder = set.Files[0].Substring(0, set.Files[0].LastIndexOf('/'));
        if (args.Length == 0)
        {
            Remember(p, folder, service);
            info(T.VmcChosen(p.Name, service));
            await send(new CliMessage { Type = "done" });
            return;
        }
        if (service == null && p.Services.TryGetValue(folder, out var chosen) && all.Any(s => s.Service == chosen))
            service = chosen;
        var options = service != null ? [service] : TemporaryRun.Candidates(all, match.VmPath);
        var images = all.Where(s => options.Contains(s.Service)).Select(s => s.Name);
        var found = (await app.Ssh.Run(TemporaryRun.Look(images, options.Count > 1 && !TerminalInput.Program(args[0]).Contains('/') ? args[0] : null), 120, false, null, ct)).Out.Split('\n', StringSplitOptions.TrimEntries).ToHashSet();
        var having = options.Where(o => found.Contains("PUNYA " + all.First(s => s.Service == o).Name)).ToList();
        service ??= await Choose(having.Count > 0 ? having : options, p, folder, q.CanAsk, inbox, send, ct);
        var target = all.First(s => s.Service == service);
        if (!found.Contains("ADA " + target.Name))
            throw new InvalidOperationException(T.VmcNotBuilt(service));

        info(T.VmcTemporary(service));
        Func<string, string> typed = a => TerminalInput.Argument(a, p, target.Inside, TerminalInput.FromGitBash(q.Env));
        plan.Args = TemporaryRun.Arguments(service, target.Inside(match.VmPath), name, q.Tty, args.Select(typed), env.Select(typed));
        plan.Attach(set, new PortFile("/home/" + app.Config.User + "/.vmcontrol/sementara/" + PortKeeper.Hash(string.Join(":", set.Files) + "\n" + service).Substring(0, 16) + ".yaml", TemporaryRun.Override(r.Out, service)));
        plan.Before += " && " + TemporaryRun.Cleanup(name);
        plan.Env["COMPOSE_IGNORE_ORPHANS"] = "1"; // peringatannya hanya berguna untuk "up"
        int code = await Execute(plan, q.Tty, inbox, send, ct);
        await FetchFiles(p, info, ct);
        await send(new CliMessage { Type = "done", Code = code });
    }

    /// <summary>"vmc init": satu-satunya perintah yang mendaftarkan folder, juga saat VM mati. File-nya disalin oleh sinkronisasi biasa.</summary>
    async Task Register(CliMessage q, int count, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        if (count > 1)
            throw new InvalidOperationException(T.VmcInitAlone);
        var match = ProjectFinder.Find(app.Config, q.Cwd, null, true);
        if (!match.IsNew)
            info(T.VmcAlready(match.Project.Name, match.Project.WindowsDir));
        else
        {
            bool past = match.Known && await UseAgain(match.Project, q.CanAsk, inbox, send, info, ct);
            var old = match.Known && !past ? match.Project.VmDir : null;
            var used = await TakenFolders(match.Project.WindowsDir);
            Func<string, bool> taken = dir => dir == old || used != null && used(dir);
            var first = ProjectFinder.Find(app.Config, q.Cwd, null, true, past).Project.VmDir;
            match = ProjectFinder.Find(app.Config, q.Cwd, taken, true, past);
            bool compose = ProjectFinder.HasCompose(match.Project, q.Cwd);
            Func<ProjectMatch, ProjectConfig> ready = m => compose || m.Known ? m.Project : ProjectConfig.NewInVm(m.Project);
            if (match.IsNew)
            {
                if (match.Project.VmDir != first)
                    info(T.FolderTaken(first, match.Project.VmDir));
                await Confirm(ready(match), q.CanAsk, inbox, send, info, ct);
                match = ProjectFinder.Find(app.Config, q.Cwd, taken, true, past); // terminal lain bisa sudah mendaftarkannya selama pertanyaan tadi
            }
            if (match.IsNew)
            {
                app.Config.Add(ready(match));
                app.Config.Save();
                app.RaiseRefreshed();
            }
            info(T.VmcRegistered(match.Project.Name, match.Project.WindowsDir));
        }
        await send(new CliMessage { Type = "done" });
    }

    /// <summary>Folder ini pernah terdaftar. Tanpa terminal untuk bertanya, folder VM lamanya dipakai: datanya ada di sana.</summary>
    static async Task<bool> UseAgain(ProjectConfig old, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        if (canAsk)
        {
            await send(new CliMessage { Type = "ask", Text = T.AskKnownFolder(old.VmDir) });
            var answer = await Next(inbox, ct);
            if (answer.Type != "answer" || !answer.Yes)
                return false;
        }
        info(T.KnownFolder(old.VmDir));
        return true;
    }

    /// <summary>null jika VM mati atau tidak menjawab. Sinkronisasi pertama tetap menolak folder yang berisi data lain.</summary>
    async Task<Func<string, bool>> TakenFolders(string windowsDir)
    {
        if (app.Power != PowerPhase.None || !await Task.Run(() => app.Qemu.IsRunning))
            return null;
        try
        {
            return await app.Sync.TakenFolders(windowsDir);
        }
        catch (Exception) { return null; }
    }

    /// <summary>"vmc ping": folder ini terdaftar atau tidak, dan keadaan VM. Tidak menyalakan apa pun.</summary>
    async Task Ping(ProjectConfig p, Func<CliMessage, Task> send, Action<string> info)
    {
        info(T.VmcPing(p.Name, p.WindowsDir, await Task.Run(() => app.Qemu.IsRunning) ? T.VmcPingOn : T.VmcPingOff));
        await send(new CliMessage { Type = "done" });
    }

    /// <summary>"vmc langs": bahasa di VM dan di container proyek yang sedang berjalan. Tidak menyalakan apa pun dan tidak menyalin file.</summary>
    async Task ListLanguages(ProjectMatch match, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        using (app.BeginCommand(false))
        {
            if (!SetupService.Needed(app.Config) && app.Power == PowerPhase.None && !await Task.Run(() => app.Qemu.IsRunning))
                throw new InvalidOperationException(T.VmcLanguagesVmOff);
            await app.EnsureVm(info, ct);
            var vm = app.Ssh.Run(ToolInstaller.Paths + "\n" + LanguageCheck.Script, 180, false, null, ct);
            var list = await app.Ssh.Run(ServicePicker.Script, 60, false, null, ct);
            var running = !list.Ok ? [] : ServicePicker.Near(ServicePicker.Parse(list.Out), match.Project, match.VmPath).Where(c => c.Running).DistinctBy(c => c.Service).ToList();
            var inside = running.Select(c => app.Ssh.Run("docker exec " + Shell.Quote(c.Name) + " sh -c " + Shell.Quote(LanguageCheck.Script), 180, false, null, ct)).ToList();
            var r = await vm;
            await Task.WhenAll(inside);
            if (!r.Ok)
                throw app.Ssh.Failure(T.VmcLanguagesFailed, r);
            // Image tanpa sh tidak bisa diperiksa, jadi tidak ditampilkan seolah-olah kosong.
            var all = running.Zip(inside, (c, t) => (c.Service, t.Result)).Where(x => x.Result.Ok).Select(x => (x.Service, LanguageCheck.Read(x.Result.Out))).Prepend(("VM", LanguageCheck.Read(r.Out))).ToList();
            info(T.VmcLanguages(LanguageCheck.Table(all)));
            var missing = LanguageCheck.Missing(all);
            if (missing.Count > 0)
                info(T.VmcLanguagesMissing(string.Join(", ", missing)));
            await send(new CliMessage { Type = "done" });
        }
    }

    async Task InVm(CliMessage q, string[] args, List<string> env, ProjectMatch match, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        var p = match.Project;
        await Flush(p, info, ct);
        if (!p.TwoWay)
            info(T.VmcOneWay(p.Name));
        Func<string, string> typed = a => TerminalInput.Argument(a, p, x => x, TerminalInput.FromGitBash(q.Env));
        args = args.Select(typed).ToArray();
        var variables = new Dictionary<string, string>();
        foreach (var v in env.Select(typed))
            variables[v.Substring(0, v.IndexOf('='))] = v.Substring(v.IndexOf('=') + 1);
        var plan = new CliPlan
        {
            OnVm = true,
            VmPath = match.VmPath,
            Env = variables,
            Args = args.ToList(),
            Before = ToolInstaller.Prepare(args[0], Lang.English(ToolInstaller.For(args[0]) is string tool ? T.VmcMissing(args[0], tool) : T.VmcMissingUnknown(args[0])))
        };
        int code;
        using (var ended = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            _ = OpenPorts(p, app.AppPorts(p), info, ended.Token);
            try
            {
                code = await Execute(plan, q.Tty, inbox, send, ct);
            }
            finally { ended.Cancel(); }
        }
        _ = RefreshPorts(); // port yang baru ditutup tidak boleh dianggap masih terbuka oleh perintah berikutnya
        await FetchFiles(p, info, ct);
        await send(new CliMessage { Type = "done", Code = code });
    }

    /// <summary>Aplikasi yang baru dijalankan langsung di VM segera terbuka di localhost, dan alamatnya ditampilkan. Tidak ada "docker events" yang memberi tahu portnya.</summary>
    /// <param name="known">Port yang sudah terbuka sebelum perintah ini.</param>
    async Task OpenPorts(ProjectConfig p, List<int> known, Action<string> info, CancellationToken ended)
    {
        try
        {
            for (int i = 0; ; i++)
            {
                await Task.Delay(i < 30 ? 2000 : 10000, ended);
                await RefreshPorts();
                var now = app.AppPorts(p);
                var fresh = now.Except(known).ToList();
                known = now;
                if (fresh.Count == 0)
                    continue;
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ended);
                limit.CancelAfter(5000);
                var states = await app.WaitPorts(fresh, limit.Token);
                // Program di terminal menulis port VM. Di Windows nomornya bisa lain.
                if (!ended.IsCancellationRequested)
                    foreach (var line in AddressLines(states, port => app.OwnerOf(port)?.Name))
                        info(line);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) { app.Log(T.StatusFailed(e.Message)); }
    }

    async Task RefreshPorts()
    {
        try
        {
            if (!app.IsBusy && !app.Quitting)
                await app.Refresh(true, true);
        }
        catch (Exception e) { app.Log(T.StatusFailed(e.Message)); }
    }

    async Task Install(CliMessage q, List<string> names, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        if (names.Count == 0)
            throw new InvalidOperationException(T.VmcInstallWhat);
        var script = ToolInstaller.Script(names);
        if (ProjectFinder.HasCompose(ProjectFinder.Registered(app.Config, q.Cwd).Project, q.Cwd))
            info(T.VmcInstallCompose);
        using (app.BeginCommand(false))
        {
            await app.EnsureVm(info, ct);
            app.Log(T.VmcInstalling(string.Join(" ", names)));
            var plan = new CliPlan { OnVm = true, VmPath = "/home/" + app.Config.User, Env = new Dictionary<string, string>(), Args = ["sudo", "-n", "bash", "-c", script] };
            await send(new CliMessage { Type = "done", Code = await Execute(plan, q.Tty, inbox, send, ct) });
        }
    }

    async Task Agree(string question, string cannotAsk, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        if (!canAsk)
            throw new InvalidOperationException(cannotAsk);
        await send(new CliMessage { Type = "ask", Text = question });
        var answer = await Next(inbox, ct);
        if (answer.Type != "answer" || !answer.Yes)
            throw new InvalidOperationException(T.CopyDeclined);
    }

    static string Stopped(IReadOnlyList<ServiceContainer> all) => all.FirstOrDefault(c => c.State == "restarting") is ServiceContainer looping
        ? T.VmcRestarting(looping.Name, looping.Service) : T.VmcContainerOff(string.Join(", ", all.Select(c => c.Name)));

    /// <summary>Layanan yang punya program ini. Ditanyakan hanya jika ada beberapa, lalu diingat. null jika semua container yang berisi kode proyek mati.</summary>
    async Task<string> Service(List<ServiceContainer> near, ProjectConfig p, string vmPath, string program, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        var known = p.Services.TryGetValue(near[0].WorkingDir, out var chosen) ? near.Where(c => c.Service == chosen).ToList() : [];
        if (known.Count > 0 && !known.Any(c => c.Running))
            return chosen; // pilihan pengguna tidak diganti diam-diam; pemanggilnya memakai container sementara
        var options = ServicePicker.Services(near, p, vmPath);
        var those = near.Where(c => options.Contains(c.Service)).ToList();
        if (known.Count == 0 && !those.Any(c => c.Running))
            return !those.Any(c => c.State == "restarting") ? null : throw new InvalidOperationException(Stopped(those));
        var running = near.Where(c => c.Running).ToList();
        if (running.Select(c => c.Service).Distinct().Count() > 1 && !program.Contains('/'))
        {
            var r = await app.Ssh.Run(ServicePicker.WhoHas(running.Select(c => c.Name), program), 60, false, null, ct);
            var having = r.Out.Split('\n', StringSplitOptions.TrimEntries).ToHashSet();
            if (known.Any(c => having.Contains(c.Name)))
                return chosen;
            options = ServicePicker.Route(options, near, having);
        }
        else if (known.Count > 0)
            return chosen;
        return await Choose(options, p, near[0].WorkingDir, canAsk, inbox, send, ct);
    }

    async Task<string> Choose(List<string> options, ProjectConfig p, string workingDir, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        if (options.Count == 1)
            return options[0];
        if (!canAsk)
            throw new InvalidOperationException(T.VmcManyServices(string.Join(", ", options), options[0]));
        await send(new CliMessage { Type = "choose", Text = T.VmcWhichService(p.Name), Args = options.ToArray() });
        var answer = await Next(inbox, ct);
        if (answer.Type != "answer" || answer.Code < 1 || answer.Code > options.Count)
            throw new InvalidOperationException(T.VmcNotChosen);
        Remember(p, workingDir, options[answer.Code - 1]);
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
            foreach (var line in AddressLines(states, port => app.OwnerOf(port)?.Name, p == null))
                info(line);
            if (p != null)
                info(T.VmcServices(p.Name, ServiceTable(app.ContainersOf(p), states)));
        }
    }

    /// <summary>Satu baris untuk setiap layanan: namanya, keadaannya, dan alamatnya di Windows.</summary>
    public static string ServiceTable(IEnumerable<ContainerInfo> containers, IReadOnlyList<PortState> states)
    {
        var rows = containers.Select(c => new[] { string.IsNullOrEmpty(c.Service) ? c.Name : c.Service, c.Unhealthy ? "unhealthy" : c.State,
            string.Join(", ", !c.Running ? [] : DockerPorts.Parse(c.Ports).Select(x => states.FirstOrDefault(s => s.Port == x.Port)).Where(s => s != null && s.Problem == null).Select(Address)) })
            .Prepend(["SERVICE", "STATUS", "ADDRESS"]).ToList();
        return string.Concat(rows.Select(r => "\n  " + (r[0].PadRight(rows.Max(x => x[0].Length) + 3) + r[1].PadRight(rows.Max(x => x[1].Length) + 3) + r[2]).TrimEnd()));
    }

    /// <summary>Port yang berpindah karena program Windows, alamat yang bisa dibuka, lalu port yang bermasalah.</summary>
    public static List<string> AddressLines(IReadOnlyList<PortState> states, Func<int, string> project, bool addresses = true)
    {
        var good = states.Where(x => x.Problem == null).ToList();
        var lines = good.Where(x => x.Holder != null && x.Asked == x.Port).Select(x => T.PortMoved(x.Port, x.Holder, project(x.Port), x.Local)).ToList();
        if (addresses && good.Count > 0)
            lines.Add(T.Addresses(string.Join(", ", good.Select(Address))));
        lines.AddRange(states.Where(x => x.Problem != null).Select(x => x.Problem));
        return lines;
    }

    static string Address(PortState x)
    {
        var text = "localhost:" + x.Local;
        // Pemakainya sudah disebut di atas, atau sebelum container dibuat.
        if (x.Local != x.Asked && (x.Holder == null || x.Asked != x.Port))
            text = Lang.English(T.AddressAsked(text, x.Asked));
        return x.Open ? text : Lang.English(T.StillConnecting(text));
    }

    /// <summary>Folder baru dan besar disalin hanya setelah disetujui.</summary>
    async Task Confirm(ProjectConfig p, bool canAsk, Channel<CliMessage> inbox, Func<CliMessage, Task> send, Action<string> info, CancellationToken ct)
    {
        var sync = new ProjectSync(app.Ssh, p, app.Log); // belum terdaftar, jadi tidak disimpan di SyncService
        var size = await Task.Run(() => sync.Measure());
        var text = T.CopySize(size.Files, size.Bytes >> 20, p.WindowsDir);
        if (size.Bytes > AskBytes || size.Files > AskFiles)
        {
            await Agree(T.AskCopy(text), T.BigProject(text), canAsk, inbox, send, ct);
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
        if (p == null || !p.AutoSync)
            return;
        app.Sync.PackagesSoon(p);
        if (!p.TwoWay)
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
            info(T.NotSynced(r.Skipped.Count, Some(r.Skipped.Select(s => s.Key + " (" + Lang.English(s.Value) + ")").ToList())));
    }

    static string Some(List<string> names)
    {
        var first = string.Join(", ", names.Take(5));
        return names.Count > 5 ? T.AndMore(first, names.Count - 5) : first;
    }

    // ---------- menjalankan ----------

    static string PidFile(string id) => "/tmp/vmcontrol-" + id + ".pid";

    public static string Script(string vmPath, IEnumerable<string> args, IReadOnlyDictionary<string, string> env, string id, IEnumerable<string> folders = null, string before = null, string program = "docker ")
    {
        var dir = Shell.Quote(vmPath);
        return "echo $$ > " + PidFile(id) + "\n" + (before == null ? "" : before + " && ") +
            "mkdir -p " + string.Join(" ", (folders ?? new string[0]).Select(Shell.Quote).Prepend(dir)) + " && cd " + dir + " && exec env " + string.Concat(env.Select(e => Shell.Quote(e.Key + "=" + e.Value) + " ")) +
            program + string.Join(" ", args.Select(Shell.Quote));
    }

    async Task<int> Execute(CliPlan plan, bool tty, Channel<CliMessage> inbox, Func<CliMessage, Task> send, CancellationToken ct)
    {
        var id = Guid.NewGuid().ToString("N").Substring(0, 12);
        var script = Script(plan.VmPath, plan.Args, plan.Env, id, plan.Folders, plan.Before, plan.OnVm ? "" : "docker ");
        // Pilihan pertama yang dipakai ssh, jadi pesan "Connection closed" tidak muncul setelah tiap perintah.
        var arguments = "-o LogLevel=ERROR " + app.Ssh.Options(true) + (tty ? " -t " : " -T ") + app.Ssh.Target + " " +
            (tty ? SshClient.TerminalCommand(script) : SshClient.RemoteCommand(script, false));
        active.Add(id);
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
                    active.Remove(id);
                    _ = app.Ssh.Run("rm -f " + PidFile(id), 20);
                    return end.Code;
                }
                // 255: bisa dari ssh sendiri. Tanpa file PID, perintahnya pasti belum pernah berjalan.
                var started = await app.Ssh.Run("test -e " + PidFile(id) + " && echo ADA || echo BELUM", 30);
                if (started.Out.Contains("BELUM") && attempt <= 3)
                    continue;
                _ = End(id);
                return end.Code;
            }
        }
        catch (Exception e) when (e is OperationCanceledException || e is IOException || e is ObjectDisposedException)
        {
            _ = End(id); // terminal ditutup: prosesnya di VM tidak boleh tertinggal
            throw new OperationCanceledException();
        }
    }

    async Task End(string id)
    {
        await Kill(id);
        active.Remove(id);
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

    /// <summary>Aplikasi ditutup. Terminal yang masih terbuka ikut terputus, jadi prosesnya di VM dihentikan lebih dulu. ssh.exe yang sudah berjalan menyelesaikannya sendiri jika melewati batas waktu.</summary>
    public void Dispose()
    {
        if (stop.IsCancellationRequested)
            return;
        var left = active.ToList();
        stop.Cancel();
        Task.WaitAll(left.Select(id => Task.Run(() => Kill(id))).ToArray(), 5000);
    }
}
