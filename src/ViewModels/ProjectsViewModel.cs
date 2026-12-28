using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Halaman Proyek: daftar proyek dan container di kiri, rinciannya di kanan.</summary>
public partial class ProjectsViewModel : PageViewModel
{
    public const int LogTab = 0, InfoTab = 1, UsageTab = 2;
    readonly HashSet<string> collapsed = new HashSet<string>();
    bool infoLoading, usageLoading;
    readonly CliInstaller cli;

    public ProjectsViewModel(AppState app, CliInstaller cli) : base(app)
    {
        this.cli = cli;
        Search = "";
        Buttons = ProjectButtons.For(true, 0, 0, 0);
        OpenLinks = new List<WebLink>();
        PortProblems = new List<string>();
        PortMoves = new List<PortMove>();
        EnsureVm = app.EnsureVm;
        Up = app.Up;
        Log = new LogViewModel(app);
        app.Refreshed += Refresh;
        app.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.WindowVisible)) LoadDetail(); if (e.PropertyName == nameof(AppState.IsIdle)) RefreshTips(); };
        app.Every(5000, () => { if (Showing(UsageTab)) _ = LoadUsage(); });
        LockWhileBusy(RunMainCommand, AddCommand, EditSelectedCommand, RemoveCommand, RunComposeCommand, RunContainerCommand, SyncCommand, CopyDependenciesCommand, EnableDockerCommand, RestorePortCommand);
        Refresh();
    }

    // ---------- daftar kiri ----------

    public ObservableCollection<NavRow> Rows { get; } = new ObservableCollection<NavRow>();
    [ObservableProperty] public partial string Search { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; }
    [ObservableProperty] public partial NavRow SelectedRow { get; set; }

    // ---------- belum ada proyek ----------

    /// <summary>Tidak ada proyek dan tidak ada container: daftarnya diganti bantuan untuk memulai.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStartLine))] public partial bool NoProjectsYet { get; private set; }
    /// <summary>Perintah docker belum bisa dipakai di terminal Windows. Hanya diperiksa saat belum ada proyek.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowStartLine))] public partial bool DockerCommandOff { get; private set; }
    public bool ShowStartLine => NoProjectsYet && !DockerCommandOff;
    public string StartLine => "vmc init";

    [RelayCommand]
    void CopyStart() => app.StatusText = app.Dialogs.Copy(StartLine) ? T.CommandCopied : T.ClipboardBusy;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    void EnableDocker()
    {
        try
        {
            cli.Enabled = true;
            var other = cli.FindOther();
            app.StatusText = other == null ? T.DockerEnabled : T.OtherDocker(other);
        }
        catch (Exception e) { app.StatusText = T.CommandInstallFailed(e.Message); }
        Refresh();
    }

    /// <summary>"p:nama proyek" atau "c:nama container". Tetap diingat saat barisnya dilipat atau tersaring.</summary>
    public string SelectedKey { get; private set; }

    ProjectConfig Project => SelectedKey == null ? null : app.Config.Projects.FirstOrDefault(p => NavRow.KeyOf(p) == SelectedKey);
    ContainerInfo Container => SelectedKey == null ? null : app.Status.Containers.FirstOrDefault(c => NavRow.KeyOf(c) == SelectedKey);

    partial void OnSearchChanged(string value) { if (Log != null) Refresh(); }
    partial void OnSelectedRowChanged(NavRow value) { if (value != null && value.Key != NavRow.Other) SelectKey(value.Key); }

    bool? UrlState(ProjectConfig p) => app.Status.Urls.TryGetValue(p.Name, out bool ok) ? ok : (bool?)null;

    void Refresh()
    {
        Merge(BuildRows());
        var projects = app.Config.Projects;
        var q = Search.Trim();
        EmptyText = Rows.Count == 0 && q.Length > 0 ? T.NoMatch(q) : "";
        NoProjectsYet = app.Loaded && Rows.Count == 0 && q.Length == 0;
        DockerCommandOff = NoProjectsYet && !cli.Enabled;
        // Pilihan awal, atau pilihan yang sudah tidak ada.
        bool isContainer = SelectedKey != null && SelectedKey.StartsWith("c:");
        bool gone = isContainer ? app.Status.SshOk && Container == null : Project == null;
        if (gone && app.Loaded)
        {
            var other = Others().FirstOrDefault();
            SelectKey(projects.Count > 0 ? NavRow.KeyOf(projects[0]) : other != null ? NavRow.KeyOf(other) : null);
        }
        else
            RefreshDetail();
        ShowSelection();
    }

    List<ContainerInfo> Others() =>
        app.Status.Containers.Where(c => app.Config.Projects.All(p => !p.Owns(c.WorkingDir)))
            .OrderBy(c => c.Name, StringComparer.Ordinal).ToList();

    List<NavRow> BuildRows()
    {
        var q = Search.Trim();
        var rows = new List<NavRow>();
        Func<string, bool> hit = n => q.Length == 0 || n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        Action<NavRow, List<ContainerInfo>> add = (group, cs) =>
        {
            var show = hit(group.Text) ? cs : cs.Where(c => hit(c.Name)).ToList();
            if (!hit(group.Text) && show.Count == 0)
                return;
            bool open = q.Length > 0 || !collapsed.Contains(group.Key);
            group.Expanded = cs.Count == 0 ? (bool?)null : open;
            rows.Add(group);
            if (open)
                rows.AddRange(show.Select(c => new NavRow { Key = NavRow.KeyOf(c), Text = c.Name, Health = DockerInfo.Of(c), Links = new List<WebLink>() }));
        };
        foreach (var p in app.Config.Projects)
        {
            var cs = app.ContainersOf(p);
            int run = cs.Count(c => c.Running);
            // Tombol port hanya untuk proyek yang sedang berjalan.
            bool on = run > 0 || app.AppPorts(p).Count > 0;
            var links = !on ? new List<WebLink>() : LinksOf(p);
            var problems = !on ? new List<string>() : PortsOf(p, cs).Select(x => x.Problem).Where(x => x != null).ToList();
            add(new NavRow
            {
                Key = NavRow.KeyOf(p),
                Text = p.Name,
                Count = cs.Count == 0 ? "" : run + "/" + cs.Count,
                Health = HealthOf(p, cs),
                Links = links,
                Problem = problems.Count == 0 ? null : string.Join("\n", problems)
            }, cs);
        }
        var others = Others();
        if (others.Count > 0)
        {
            add(new NavRow
            {
                Key = NavRow.Other,
                Text = T.Others,
                Count = others.Count(c => c.Running) + "/" + others.Count,
                Health = DockerInfo.Of(others, null),
                Links = new List<WebLink>()
            }, others);
        }
        return rows;
    }

    /// <summary>Tombol di daftar kiri: yang diisi manual, atau paling banyak dua port web yang dikenali. Selebihnya ada di panel kanan.</summary>
    List<WebLink> LinksOf(ProjectConfig p)
    {
        var manual = p.WebLinks(app.LocalPort).Where(l => app.Web.Of(l.Key) != WebKind.Other).Select(l => new WebLink(":" + app.LocalPort(l.Key), l.Value)).ToList();
        if (manual.Count > 0)
            return manual;
        return DockerPorts.Of(app.ContainersOf(p)).Select(x => x.Port).Union(app.AppPorts(p)).Where(x => WebUrl(x) != null).Take(2).Select(x => new WebLink(":" + app.LocalPort(x), WebUrl(x))).ToList();
    }

    Health HealthOf(ProjectConfig p, List<ContainerInfo> containers)
    {
        var health = DockerInfo.Of(containers, UrlState(p));
        return health == Health.Off && app.AppPorts(p).Count > 0 ? Health.Ok : health;
    }

    string WebUrl(int port)
    {
        var kind = app.Web.Of(port);
        return kind == WebKind.Http ? "http://localhost:" + app.LocalPort(port) + "/" : kind == WebKind.Https ? "https://localhost:" + app.LocalPort(port) + "/" : null;
    }

    /// <param name="p">null untuk satu container saja, tanpa port yang diisi manual.</param>
    List<PortRow> PortsOf(ProjectConfig p, IEnumerable<ContainerInfo> containers)
    {
        var manual = p == null ? new List<KeyValuePair<int, string>>() : p.WebLinks(app.LocalPort);
        return DockerPorts.Of(containers).Select(x => x.Port).Union(p == null ? [] : app.AppPorts(p)).Union(manual.Select(l => l.Key)).Order().Select(port =>
        {
            var problem = app.Ports.FirstOrDefault(x => x.Port == port)?.Problem;
            // Alamat aplikasi bisa menunjuk halaman tertentu, jadi didahulukan.
            bool own = Uri.TryCreate(p?.Url, UriKind.Absolute, out var address) && p.VmPort(address.Port) == port && app.Web.Of(port) != WebKind.Other;
            var url = (own ? manual.FirstOrDefault(l => l.Key == port).Value : null) ?? WebUrl(port) ?? (app.Web.Of(port) == WebKind.Other ? null : manual.FirstOrDefault(l => l.Key == port).Value);
            return new PortRow("localhost:" + app.LocalPort(port), problem == null ? url : null, problem);
        }).ToList();
    }

    /// <summary>Port proyek ini yang tidak memakai nomor aslinya.</summary>
    List<PortMove> MovesOf(ProjectConfig p)
    {
        var mine = DockerPorts.Of(app.ContainersOf(p)).Select(x => x.Port).Union(app.AppPorts(p)).Union(p.WebLinks(x => x).Select(l => l.Key)).ToHashSet();
        return app.Ports.Where(x => mine.Contains(x.Port) && x.Problem == null && x.Local != x.Asked)
            .Select(x => new PortMove(x.Port, x.Holder == null ? T.PortNote(x.Local, x.Asked) : T.PortNoteUsed(x.Local, x.Asked, x.Holder), x.Holder == null ? T.RestorePort(x.Asked) : null)).ToList();
    }

    /// <summary>Mengubah daftar seperlunya, supaya pilihan, fokus, dan posisi gulir tidak hilang.</summary>
    void Merge(List<NavRow> want)
    {
        for (int i = Rows.Count - 1; i >= 0; i--)
            if (want.All(r => r.Key != Rows[i].Key))
                Rows.RemoveAt(i);
        for (int i = 0; i < want.Count; i++)
        {
            int at = i;
            while (at < Rows.Count && Rows[at].Key != want[i].Key)
                at++;
            if (at == Rows.Count)
            {
                Rows.Insert(i, want[i]);
                continue;
            }
            if (at != i)
                Rows.Move(at, i);
            Rows[i].CopyFrom(want[i]);
        }
    }

    void ShowSelection()
    {
        var row = Rows.FirstOrDefault(r => r.Key == SelectedKey);
        if (SelectedRow == null || !Rows.Contains(SelectedRow) || SelectedRow.Key != NavRow.Other)
            SelectedRow = row;
    }

    [RelayCommand]
    void Toggle(NavRow row)
    {
        if (row == null || row.Expanded == null)
            return;
        if (!collapsed.Remove(row.Key))
            collapsed.Add(row.Key);
        Refresh();
    }

    [RelayCommand]
    void OpenLink(string url)
    {
        Desktop.OpenUrl(url);
        app.Log(T.Opening(url));
    }

    public void SelectKey(string key)
    {
        if (key == SelectedKey)
            return;
        SelectedKey = key;
        ShowPortProblems = false;
        SelectedRow = Rows.FirstOrDefault(r => r.Key == key);
        RefreshDetail();
        LoadDetail();
    }

    // ---------- panel kanan ----------

    [ObservableProperty] public partial string Title { get; set; }
    [ObservableProperty] public partial string Subtitle { get; set; }
    [ObservableProperty] public partial Health Health { get; set; }
    [ObservableProperty] public partial bool HasProject { get; set; }
    [ObservableProperty] public partial bool HasContainer { get; set; }
    [ObservableProperty] public partial bool HasDetail { get; set; }
    /// <summary>Port milik pilihan ini. Kosong jika tidak ada yang berjalan.</summary>
    [ObservableProperty] public partial List<PortRow> Ports { get; set; }
    /// <summary>Port yang tampil di bawah tombol.</summary>
    [ObservableProperty] public partial List<PortRow> ShownPorts { get; set; }
    /// <summary>Port yang dialihkan karena nomor aslinya dipakai program lain.</summary>
    [ObservableProperty] public partial List<PortMove> PortMoves { get; private set; }
    /// <summary>Tiap kalimat menyebut port, penyebab, dan sarannya.</summary>
    [ObservableProperty] public partial List<string> PortProblems { get; private set; }
    /// <summary>Kosong jika semua port terbuka.</summary>
    public string PortSummary => PortProblems.Count == 0 ? "" : PortProblems.Count == 1 ? PortProblems[0] : T.PortsBlocked(PortProblems.Count);
    /// <summary>Ringkasannya punya rincian yang bisa dibuka.</summary>
    public bool HasPortDetails => PortProblems.Count > 1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(PortToggleText))] public partial bool ShowPortProblems { get; private set; }
    public string PortToggleText => ShowPortProblems ? T.HideDetails : T.Look;
    [RelayCommand] void TogglePortProblems() => ShowPortProblems = HasPortDetails && !ShowPortProblems;
    [ObservableProperty] public partial int SelectedTab { get; set; }

    public LogViewModel Log { get; }
    [ObservableProperty] public partial List<InfoRow> Info { get; set; }
    [ObservableProperty] public partial List<StatRow> Usage { get; set; }
    [ObservableProperty] public partial string UsageNote { get; set; }

    /// <summary>Pilihan punya container, dan ada yang berjalan.</summary>
    bool exists, running;

    bool Showing(int tab) => IsVisible && SelectedTab == tab && SelectedKey != null;

    void RefreshDetail()
    {
        var p = Project;
        var c = Container;
        bool ssh = app.Status.SshOk;
        exists = running = false;
        bool direct = false;
        if (p != null)
        {
            var cs = app.ContainersOf(p);
            int n = cs.Count(x => x.Running);
            var url = UrlState(p);
            exists = cs.Count > 0;
            running = n > 0;
            Title = p.Name;
            Health = HealthOf(p, cs);
            direct = ssh && app.AppPorts(p).Count > 0;
            Subtitle = ProjectStatus(p, cs.Count, n, url);
        }
        else if (SelectedKey != null)
        {
            exists = c != null;
            running = exists && c.Running;
            Title = SelectedKey.Substring(2);
            Health = exists ? DockerInfo.Of(c) : Health.Off;
            Subtitle = exists ? c.Status + "  ·  " + c.Image : T.DockerNotReadyShort;
        }
        var ports = !running && !direct ? new List<PortRow>() : p != null ? PortsOf(p, app.ContainersOf(p)) : PortsOf(null, new[] { c });
        // Tidak diganti jika sama, supaya teks yang sedang dipilih pengguna tidak hilang.
        if (Ports == null || !Ports.SequenceEqual(ports))
            Ports = ports;
        // Alamat web proyek sudah punya tombol Buka.
        var shown = p == null ? ports.ToList() : ports.Where(x => x.Url == null).ToList();
        shown.RemoveAll(x => x.Problem != null); // sudah disebut di ringkasannya
        var moves = (running || direct) && p != null ? MovesOf(p) : new List<PortMove>();
        shown.RemoveAll(x => moves.Any(m => x.Text == "localhost:" + app.LocalPort(m.Port)));
        if (ShownPorts == null || !ShownPorts.SequenceEqual(shown))
            ShownPorts = shown;
        if (!PortMoves.SequenceEqual(moves))
            PortMoves = moves;
        var problems = ports.Where(x => x.Problem != null).Select(x => x.Problem).Distinct().ToList();
        if (!PortProblems.SequenceEqual(problems))
            PortProblems = problems;
        if (PortProblems.Count < 2)
            ShowPortProblems = false;
        var links = p == null ? new List<WebLink>() : ports.Where(x => x.Url != null).Select(x => new WebLink(x.Text, x.Url)).ToList();
        if (!OpenLinks.SequenceEqual(links))
            OpenLinks = links;
        var all = p == null ? new List<ContainerInfo>() : app.ContainersOf(p);
        Buttons = ProjectButtons.For(ssh, all.Count, all.Count(x => x.Running), links.Count);
        HasProject = p != null;
        HasContainer = p == null && SelectedKey != null;
        HasDetail = HasProject || HasContainer;
        RefreshTips();
        foreach (var command in new IRelayCommand[] { RunMainCommand, RunComposeCommand, RunContainerCommand, SyncCommand, CopyDependenciesCommand, TerminalCommand, OpenShellCommand })
            command.NotifyCanExecuteChanged();
        // Container menyala lagi setelah restart: sambungkan ulang log-nya.
        if (Showing(LogTab) && !Log.Streaming && ssh && running)
            StartLog();
        if (Showing(InfoTab))
            _ = LoadInfo();
    }

    string ProjectStatus(ProjectConfig p, int containers, int running, bool? url)
    {
        if (!app.Status.SshOk)
            return T.DockerNotReadyShort;
        if (running == 0 && app.AppPorts(p).Count > 0)
            return T.RunsInVm;
        if (containers == 0)
            return T.NotCreated;
        if (running == 0)
            return T.Stopped;
        var text = T.ContainersRunning(running, containers);
        if (url == null)
            return text;
        if (url == true)
            return T.CanBeOpened(text);
        return app.Status.Starting.Contains(p.Name) ? T.BeingPrepared(text) : T.CannotBeOpened(text);
    }

    protected override void OnSelected()
    {
        if (NoProjectsYet)
            Refresh(); // perintah docker bisa baru diaktifkan atau dimatikan di Setelan
        LoadDetail();
    }
    partial void OnSelectedTabChanged(int value) { LoadDetail(); }

    void LoadDetail()
    {
        if (Showing(LogTab))
        {
            if (Log.Key != SelectedKey || !Log.Streaming)
                StartLog();
        }
        else
            Log.Stop(); // VM tidak perlu mengirim log yang tidak dilihat
        if (Showing(InfoTab))
        {
            Info = null;
            _ = LoadInfo();
        }
        if (Showing(UsageTab))
        {
            Usage = null;
            UsageNote = T.Measuring;
            _ = LoadUsage();
        }
    }

    void StartLog()
    {
        var p = Project;
        var c = Container;
        if (!app.Status.SshOk)
            Log.Clear(() => T.DockerNotReady);
        else if (p != null && app.ContainersOf(p).Count == 0)
            Log.Clear(() => T.NoContainerNoLog);
        else if (p != null)
            Log.Start(SelectedKey, add => app.Docker.Logs(p, add));
        else if (c == null || !Shell.SafeName(c.Name))
            Log.Clear(() => T.ContainerNotFound);
        else
            Log.Start(SelectedKey, add => app.Docker.Logs(c.Name, add));
    }

    /// <summary>Status sinkronisasi berubah lebih sering daripada status VM.</summary>
    public void RefreshProjectInfo() { if (Showing(InfoTab) && Project != null) _ = LoadInfo(); }

    async Task LoadInfo()
    {
        if (infoLoading)
            return;
        infoLoading = true;
        List<InfoRow> rows;
        string key;
        do
        {
            key = SelectedKey;
            var p = Project;
            var c = Container;
            try
            {
                rows = p != null ? ProjectInfo(p) : c == null || !Shell.SafeName(c.Name) ? One(T.Status, T.DockerNotReadyShort) : await app.Docker.Inspect(c.Name);
            }
            catch (Exception e) { rows = One(T.ReadFailed, e.Message); }
        } while (key != SelectedKey); // pilihannya diganti saat sedang dibaca
        infoLoading = false;
        // Tidak diganti jika sama, supaya teks yang sedang dipilih pengguna tidak hilang.
        if (Info == null || !Info.Select(r => r.Name + "\0" + r.Value).SequenceEqual(rows.Select(r => r.Name + "\0" + r.Value)))
            Info = rows;
    }

    static List<InfoRow> One(string name, string value) => new List<InfoRow> { new InfoRow { Name = name, Value = value } };

    List<InfoRow> ProjectInfo(ProjectConfig p)
    {
        var rows = new List<InfoRow>();
        Action<string, string> add = (n, v) => rows.Add(new InfoRow { Name = n, Value = string.IsNullOrWhiteSpace(v) ? "-" : v });
        add(T.Sync, app.Sync.StateOf(p));
        add(T.ChangesInVm, p.TwoWay ? T.BroughtToWindows : T.StaysInVm);
        if (p.TwoWay)
            add(T.LastConflict, app.Sync.LastConflict(p));
        add(T.Container, string.Join("\n", app.ContainersOf(p).Select(c => c.Name + "  ·  " + c.Status)));
        add(T.AppAddress, p.LocalUrl);
        add(T.ExtraPorts, p.Ports);
        add(T.WindowsFolder, p.WindowsDir);
        add(T.VmFolder, p.VmDir);
        add(T.ComposeFiles, p.ComposeFiles);
        add(T.NotCopied, p.Exclude);
        add(T.OnStart, p.AutoStart ? T.AlsoRun : T.NotRun);
        return rows;
    }

    async Task LoadUsage()
    {
        if (usageLoading)
            return;
        usageLoading = true;
        List<StatRow> rows;
        string note, key;
        do
        {
            key = SelectedKey;
            var p = Project;
            var c = Container;
            rows = Usage;
            var names = (p != null ? app.ContainersOf(p) : c != null ? new List<ContainerInfo> { c } : new List<ContainerInfo>())
                .Where(x => x.Running && Shell.SafeName(x.Name)).Select(x => x.Name).ToList();
            if (!app.Status.SshOk || names.Count == 0)
            {
                rows = null;
                note = app.Status.SshOk ? T.NothingRunning : T.DockerNotReady;
                continue;
            }
            try
            {
                rows = await app.Docker.Stats(names);
                note = T.UsageUpdated(DateTime.Now.ToString("HH:mm:ss"));
            }
            catch (Exception e) { note = T.MeasureFailed(e.Message); }
        } while (key != SelectedKey);
        usageLoading = false;
        Usage = rows;
        UsageNote = note;
    }

    // ---------- tombol ----------

    [ObservableProperty] public partial ProjectButtons Buttons { get; private set; }
    /// <summary>Alamat proyek yang bisa dibuka di browser.</summary>
    [ObservableProperty] public partial List<WebLink> OpenLinks { get; private set; }

    string OneAddress => OpenLinks.Count == 0 ? T.OpenLink : T.OpenAddress(OpenLinks[0].Text);
    public string MainText => Buttons.Main switch
    {
        MainAction.Run => T.Run,
        MainAction.Open => OneAddress,
        MainAction.TurnOnAndRun => T.TurnOnAndRun,
        _ => ""
    };
    public string OpenText => OneAddress;
    public bool ShowMain => HasProject && Buttons.Main != MainAction.None && !(Buttons.Main == MainAction.Open && OpenLinks.Count > 1);
    public bool ShowOpen => HasProject && Buttons.Open && OpenLinks.Count == 1;
    /// <summary>Beberapa alamat: satu tombol Buka dengan pilihan.</summary>
    public bool ShowOpenMenu => HasProject && OpenLinks.Count > 1 && (Buttons.Open || Buttons.Main == MainAction.Open);
    public bool ShowStart => HasContainer && !running;
    public bool ShowStop => HasContainer && running;

    // Alasan tombol redup, atau null jika bisa dipakai.
    public string IdleTip => IsIdle ? null : T.WaitForJob;
    public string TerminalTip => VmReady() ? null : T.DockerNotReady;
    public string ReadyTip => TerminalTip ?? IdleTip;
    public string DownTip => ReadyTip ?? (exists ? null : T.NoContainersTip);
    public string MainTip => Buttons.Main switch
    {
        MainAction.Open => OpenLinks.Count > 0 ? OpenLinks[0].Url : null,
        MainAction.TurnOnAndRun => IdleTip,
        _ => ReadyTip
    };
    public string DependenciesTip => ReadyTip ?? T.CopyDependenciesTip;
    public string ShellTip => TerminalTip ?? (running ? null : T.ContainerStoppedTip);
    public string ContainerRestartTip => ReadyTip ?? (running ? null : T.ContainerStoppedTip);

    void RefreshTips()
    {
        foreach (var name in new[] { nameof(MainText), nameof(OpenText), nameof(ShowMain), nameof(ShowOpen), nameof(ShowOpenMenu), nameof(ShowStart), nameof(ShowStop), nameof(IdleTip), nameof(TerminalTip), nameof(ReadyTip), nameof(DownTip), nameof(MainTip), nameof(DependenciesTip), nameof(ShellTip), nameof(ContainerRestartTip), nameof(PortSummary), nameof(HasPortDetails), nameof(PortToggleText) })
            OnPropertyChanged(name);
    }

    // Diganti saat diuji.
    internal Func<Action<string>, CancellationToken, Task> EnsureVm;
    internal Func<ProjectConfig, ComposeCommand, CancellationToken, Task> Up;

    bool CanRunMain() => Buttons.Main switch
    {
        MainAction.Open => OpenLinks.Count > 0,
        MainAction.Run => CanCompose(ComposeCommand.Up),
        MainAction.TurnOnAndRun => IsIdle && app.Loaded,
        _ => false
    };

    [RelayCommand(CanExecute = nameof(CanRunMain))]
    async Task RunMain()
    {
        if (Buttons.Main == MainAction.Open)
            OpenLink(OpenLinks[0].Url);
        else if (Buttons.Main == MainAction.Run)
            await RunCompose(ComposeCommand.Up);
        else
            await TurnOnAndRun();
    }

    async Task TurnOnAndRun()
    {
        var name = Project?.Name;
        int cancelled = app.Cancelled;
        try
        {
            // Di luar App.Run, karena menyalakan Docker adalah pekerjaan tersendiri.
            await EnsureVm(s => app.Log(app.StatusText = s), CancellationToken.None);
        }
        catch (Exception e)
        {
            if (app.Cancelled == cancelled)
                app.Fail(T.TurningOnDocker, e.Message);
            return;
        }
        while (app.IsBusy) // pekerjaan lain sempat dimulai selama menunggu Docker
            await Task.Delay(200);
        // Proyeknya bisa diubah atau dilepas, dan pilihannya bisa pindah, selama menunggu.
        var p = app.Config.Projects.FirstOrDefault(x => x.Name == name);
        if (p != null)
            await Compose(p, ComposeCommand.Up);
    }

    // ---------- tindakan proyek ----------

    bool CanCompose(ComposeCommand command)
    {
        if (!CanChange())
            return false;
        return command == ComposeCommand.Stop || command == ComposeCommand.Restart ? running : command != ComposeCommand.Down || exists;
    }
    bool VmReady() => app.Status.SshOk;
    /// <summary>Perintah yang mengubah VM juga menunggu pekerjaan yang berjalan.</summary>
    bool CanChange() => IsIdle && VmReady();

    /// <summary>Kembali ke port aslinya. Jika ternyata baru saja dipakai lagi, dipilihkan port lain.</summary>
    [RelayCommand(CanExecute = nameof(IsIdle))]
    async Task RestorePort(PortMove move)
    {
        var p = Project;
        if (p == null)
            return;
        int asked = p.AskedPort(move.Port);
        p.PortMap = new Dictionary<int, int>(p.PortMap) { [move.Port] = move.Port };
        if (asked != move.Port)
        {
            p.PortMap.Remove(move.Port);
            p.VmPortMap = p.VmPortMap.Where(m => m.Key != asked).ToDictionary(m => m.Key, m => m.Value);
        }
        app.Config.Save();
        if (asked == move.Port)
            await app.Refresh(false, true);
        else
            await Compose(p, ComposeCommand.Up); // port container hanya bisa diganti dengan membuatnya ulang
    }

    /// <summary>Pelajari di pesan port ditekan.</summary>
    public event Action LearnAsked;

    [RelayCommand]
    void Learn() => LearnAsked?.Invoke();

    [RelayCommand(CanExecute = nameof(CanCompose))]
    async Task RunCompose(ComposeCommand command)
    {
        var p = Project;
        if (p == null || !app.NeedVm())
            return;
        if (command == ComposeCommand.Down && !app.Dialogs.Ask(T.AskDeleteContainers(p.Name), T.DeleteContainers, danger: true))
            return;
        await Compose(p, command);
    }

    async Task Compose(ProjectConfig p, ComposeCommand command)
    {
        bool up = command == ComposeCommand.Up || command == ComposeCommand.Build;
        await app.Run(p.Name, ct => up ? Up(p, command, ct) : app.Docker.Compose(p, command, app.LogOutput, ct));
        // Container bisa dibuat ulang; log lama tidak berlaku lagi.
        if (Showing(LogTab))
            StartLog();
    }

    /// <param name="force">true untuk menimpa file yang lebih baru di VM.</param>
    [RelayCommand(CanExecute = nameof(CanSync))]
    async Task Sync(bool force)
    {
        var p = Project;
        if (p == null || !app.NeedVm())
            return;
        if (force && !app.Dialogs.Ask(p.TwoWay ? T.AskOverwriteKept(p.Name) : T.AskOverwrite(p.Name), T.ReplaceFiles, danger: true))
            return;
        await app.Run(p.Name, ct => app.SyncProject(p, force));
    }
    bool CanSync(bool force) => CanChange();

    [RelayCommand(CanExecute = nameof(VmReady))]
    void Terminal() { if (Project != null) app.Ssh.OpenTerminalAt(Project.VmDir); }

    [RelayCommand]
    void OpenRecovery()
    {
        if (Project == null)
            return;
        var dir = new RecoveryStore(app.Config.DataDir).FolderOf(Project);
        if (Directory.Exists(dir))
            Desktop.OpenFolder(dir);
        else
            app.StatusText = T.NoRecovery(Project.Name);
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    async Task CopyDependencies()
    {
        var p = Project;
        if (p == null || !app.NeedVm())
            return;
        await app.Run(p.Name, async ct =>
        {
            var found = await app.Sync.Dependencies(p);
            if (found.Count == 0)
            {
                app.Log(T.NoDependencies(p.Name));
                return;
            }
            var pick = app.Dialogs.PickMany(T.PickDependencies,
                found.Select(f => Directory.Exists(Path.Combine(p.WindowsDir, f.Folder)) ? T.FolderSizeExists(f.Folder, f.Kb >> 10) : T.FolderSize(f.Folder, f.Kb >> 10)).ToArray());
            if (pick == null || pick.Length == 0)
                return;
            var r = await app.Sync.CopyDependencies(p, pick.Select(i => found[i].Folder).ToList(), ct);
            app.Log(r.Skipped.Count == 0 ? T.DependenciesCopied(p.Name, r.Copied, r.Same)
                : T.DependenciesSkipped(p.Name, r.Copied, r.Same, r.Skipped.Count, string.Join("; ", r.Skipped.Take(3).Select(s => s.Key + " (" + s.Value + ")"))));
        });
    }

    [RelayCommand(CanExecute = nameof(IsIdle))] Task Add() => AddFrom(null);
    [RelayCommand(CanExecute = nameof(IsIdle))] void EditSelected() { if (Project != null) Edit(Project); }

    /// <summary>Membuka jendela Hubungkan.</summary>
    /// <param name="folder">Folder yang diseret ke jendela, atau null.</param>
    public async Task AddFrom(string folder)
    {
        if (app.IsBusy)
        {
            app.StatusText = T.WaitForJob;
            return;
        }
        var connect = new ConnectViewModel(app);
        if (folder != null)
            _ = connect.Choose(folder);
        if (!await app.Dialogs.Connect(connect))
            return;
        if (connect.Details != null)
        {
            Edit(null, connect.Details);
            return;
        }
        ProjectConfig last = null;
        foreach (var dir in connect.Folders)
        {
            try
            {
                var n = NewProject.From(app.Config, dir, await TakenFolders(dir));
                if (n.IsNew)
                    app.Config.Add(n.Project);
                last = n.Project;
            }
            catch (Exception e) { app.Fail(T.ConnectProject, e.Message); }
        }
        if (last == null)
            return;
        app.Config.Save();
        Log.Stop();
        app.RaiseRefreshed();
        SelectedKey = NavRow.KeyOf(last);
        LoadDetail();
        if (!connect.Run)
            return;
        if (app.Status.SshOk)
            await Compose(last, ComposeCommand.Up);
        else
            await TurnOnAndRun();
    }

    /// <summary>null jika VM tidak bisa ditanya. Sinkronisasi pertama tetap menolak folder yang berisi data lain.</summary>
    async Task<Func<string, bool>> TakenFolders(string dir)
    {
        if (!app.Status.SshOk)
            return null;
        try
        {
            return await app.Sync.TakenFolders(dir);
        }
        catch (Exception) { return null; }
    }

    void Edit(ProjectConfig original, ProjectConfig start = null)
    {
        if (app.IsBusy)
        {
            app.StatusText = T.WaitForJob;
            return;
        }
        var edit = new ProjectEditViewModel(app.Config, original, app.Dialogs, start);
        if (!app.Dialogs.EditProject(edit))
            return;
        var projects = app.Config.Projects;
        if (original == null)
            app.Config.Add(edit.Result);
        else
        {
            app.Sync.Drop(original);
            projects[projects.IndexOf(original)] = edit.Result;
        }
        app.Config.Save();
        // Folder atau file compose bisa berubah, jadi rinciannya dimuat ulang.
        Log.Stop();
        SelectedKey = NavRow.KeyOf(edit.Result);
        app.RaiseRefreshed();
        LoadDetail();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    void Remove()
    {
        var p = Project;
        if (p == null || !app.Dialogs.Ask(T.AskRemove(p.Name), T.RemoveIt))
            return;
        app.Sync.Drop(p);
        app.Config.Remove(p);
        app.Config.Save();
        app.RaiseRefreshed();
    }

    // ---------- tindakan container ----------

    bool CanRunContainer(ContainerCommand command)
    {
        if (!CanChange())
            return false;
        return command == ContainerCommand.Start ? exists && !running : command == ContainerCommand.Remove ? exists : running;
    }

    [RelayCommand(CanExecute = nameof(CanRunContainer))]
    async Task RunContainer(ContainerCommand command)
    {
        var c = Container;
        if (c == null || !Shell.SafeName(c.Name) || !app.NeedVm())
            return;
        if (command == ContainerCommand.Remove && !app.Dialogs.Ask(T.AskDeleteContainer(c.Name), T.DeleteContainer, danger: true))
            return;
        await app.Run(DockerService.Script(command, c.Name), ct => app.Docker.Run(command, c.Name, app.LogOutput, ct));
    }

    bool IsRunning() => app.Status.SshOk && running;

    [RelayCommand(CanExecute = nameof(IsRunning))]
    void OpenShell() { if (Container != null) app.Docker.OpenShell(Container.Name); }
}
