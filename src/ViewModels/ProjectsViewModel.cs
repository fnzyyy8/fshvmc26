using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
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

    public ProjectsViewModel(AppState app) : base(app)
    {
        Search = "";
        Log = new LogViewModel(app);
        app.Refreshed += Refresh;
        app.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.WindowVisible)) LoadDetail(); };
        app.Every(5000, () => { if (Showing(UsageTab)) _ = LoadUsage(); });
        Refresh();
    }

    // ---------- daftar kiri ----------

    public ObservableCollection<NavRow> Rows { get; } = new ObservableCollection<NavRow>();
    [ObservableProperty] public partial string Search { get; set; }
    [ObservableProperty] public partial string EmptyText { get; set; }
    [ObservableProperty] public partial NavRow SelectedRow { get; set; }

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
        EmptyText = Rows.Count > 0 ? "" : q.Length > 0 ? "Tidak ada yang cocok dengan \"" + q + "\"." : "Belum ada proyek. Tekan Tambah untuk memilih folder proyek.";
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
            var links = run == 0 ? new List<WebLink>() : LinksOf(p);
            var problems = run == 0 ? new List<string>() : PortsOf(p, cs).Select(x => x.Problem).Where(x => x != null).ToList();
            add(new NavRow
            {
                Key = NavRow.KeyOf(p),
                Text = p.Name,
                Count = cs.Count == 0 ? "" : run + "/" + cs.Count,
                Health = DockerInfo.Of(cs, UrlState(p)),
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
                Text = "Lainnya",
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
        var manual = p.WebLinks().Where(l => app.Web.Of(l.Key) != WebKind.Other).Select(l => new WebLink(":" + l.Key, l.Value)).ToList();
        if (manual.Count > 0)
            return manual;
        return DockerPorts.Of(app.ContainersOf(p)).Where(x => WebUrl(x.Port) != null).Take(2).Select(x => new WebLink(":" + x.Port, WebUrl(x.Port))).ToList();
    }

    string WebUrl(int port)
    {
        var kind = app.Web.Of(port);
        return kind == WebKind.Http ? "http://localhost:" + port + "/" : kind == WebKind.Https ? "https://localhost:" + port + "/" : null;
    }

    /// <param name="p">null untuk satu container saja, tanpa port yang diisi manual.</param>
    List<PortRow> PortsOf(ProjectConfig p, IEnumerable<ContainerInfo> containers)
    {
        var manual = p == null ? new List<KeyValuePair<int, string>>() : p.WebLinks();
        return DockerPorts.Of(containers).Select(x => x.Port).Union(manual.Select(l => l.Key)).Order().Select(port =>
        {
            var problem = app.Ports.FirstOrDefault(x => x.Port == port)?.Problem;
            var url = WebUrl(port) ?? (app.Web.Of(port) == WebKind.Other ? null : manual.FirstOrDefault(l => l.Key == port).Value);
            return new PortRow("localhost:" + port, problem == null ? url : null, problem);
        }).ToList();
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
        app.Log("Membuka " + url);
    }

    public void SelectKey(string key)
    {
        if (key == SelectedKey)
            return;
        SelectedKey = key;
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
        if (p != null)
        {
            var cs = app.ContainersOf(p);
            int n = cs.Count(x => x.Running);
            var url = UrlState(p);
            exists = cs.Count > 0;
            running = n > 0;
            Title = p.Name;
            Health = DockerInfo.Of(cs, url);
            Subtitle = ProjectStatus(p, cs.Count, n, url);
        }
        else if (SelectedKey != null)
        {
            exists = c != null;
            running = exists && c.Running;
            Title = SelectedKey.Substring(2);
            Health = exists ? DockerInfo.Of(c) : Health.Off;
            Subtitle = exists ? c.Status + "  ·  " + c.Image : "VM belum siap";
        }
        var ports = !running ? new List<PortRow>() : p != null ? PortsOf(p, app.ContainersOf(p)) : PortsOf(null, new[] { c });
        // Tidak diganti jika sama, supaya teks yang sedang dipilih pengguna tidak hilang.
        if (Ports == null || !Ports.SequenceEqual(ports))
            Ports = ports;
        HasProject = p != null;
        HasContainer = p == null && SelectedKey != null;
        HasDetail = HasProject || HasContainer;
        foreach (var command in new IRelayCommand[] { RunComposeCommand, RunContainerCommand, SyncCommand, TerminalCommand, OpenShellCommand })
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
            return "VM belum siap";
        if (containers == 0)
            return "Belum dibuat. Tekan Jalankan untuk menyiapkannya.";
        if (running == 0)
            return "Berhenti";
        var text = running + " dari " + containers + " container berjalan";
        if (url == null)
            return text;
        if (url == true)
            return text + ", bisa dibuka";
        return text + (app.Status.Starting.Contains(p.Name) ? ", sedang disiapkan" : ", belum bisa dibuka");
    }

    protected override void OnSelected() => LoadDetail();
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
            UsageNote = "Mengukur...";
            _ = LoadUsage();
        }
    }

    void StartLog()
    {
        var p = Project;
        var c = Container;
        if (!app.Status.SshOk)
            Log.Clear("VM belum siap.");
        else if (p != null && app.ContainersOf(p).Count == 0)
            Log.Clear("Belum ada container, jadi belum ada log.");
        else if (p != null)
            Log.Start(SelectedKey, add => app.Docker.Logs(p, add));
        else if (c == null || !Shell.SafeName(c.Name))
            Log.Clear("Container tidak ditemukan.");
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
                rows = p != null ? ProjectInfo(p) : c == null || !Shell.SafeName(c.Name) ? One("Status", "VM belum siap") : await app.Docker.Inspect(c.Name);
            }
            catch (Exception e) { rows = One("Gagal dibaca", e.Message); }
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
        add("Sinkronisasi", app.Sync.StateOf(p));
        add("Perubahan di VM", p.TwoWay ? "Diambil ke Windows (uji coba)" : "Tetap di VM");
        if (p.TwoWay)
            add("Konflik terakhir", app.Sync.LastConflict(p));
        add("Container", string.Join("\n", app.ContainersOf(p).Select(c => c.Name + "  ·  " + c.Status)));
        add("Alamat aplikasi", p.Url);
        add("Port tambahan", p.Ports);
        add("Folder Windows", p.WindowsDir);
        add("Folder di VM", p.VmDir);
        add("File compose", p.ComposeFiles);
        add("Tidak disalin", p.Exclude);
        add("Saat tombol Start", p.AutoStart ? "Ikut dijalankan" : "Tidak dijalankan");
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
                note = app.Status.SshOk ? "Tidak ada container yang berjalan." : "VM belum siap.";
                continue;
            }
            try
            {
                rows = await app.Docker.Stats(names);
                note = "Diperbarui " + DateTime.Now.ToString("HH:mm:ss") + ". CPU 100% berarti satu inti penuh.";
            }
            catch (Exception e) { note = "Gagal mengukur: " + e.Message; }
        } while (key != SelectedKey);
        usageLoading = false;
        Usage = rows;
        UsageNote = note;
    }

    // ---------- tindakan proyek ----------

    bool CanCompose(ComposeCommand command)
    {
        if (!app.Status.SshOk)
            return false;
        return command == ComposeCommand.Stop || command == ComposeCommand.Restart ? running : command != ComposeCommand.Down || exists;
    }
    bool VmReady() => app.Status.SshOk;

    [RelayCommand(CanExecute = nameof(CanCompose))]
    async Task RunCompose(ComposeCommand command)
    {
        var p = Project;
        if (p == null || !app.NeedVm())
            return;
        if (command == ComposeCommand.Down && !app.Dialogs.Ask("Hapus container " + p.Name + "? Volume dan database tetap disimpan."))
            return;
        bool up = command == ComposeCommand.Up || command == ComposeCommand.Build;
        await app.Run(p.Name, ct => up ? app.Up(p, command, ct) : app.Docker.Compose(p, command, app.LogOutput, ct));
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
        if (force && !app.Dialogs.Ask("Timpa file " + p.Name + " di VM dengan versi Windows? " +
            "Perubahan yang dibuat langsung di VM pada file yang sama, termasuk .env, akan " + (p.TwoWay ? "dipindahkan ke folder cadangan." : "hilang.")))
            return;
        await app.Run(p.Name, ct => app.SyncProject(p, force));
    }
    bool CanSync(bool force) => VmReady();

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
            app.StatusText = "Belum ada file cadangan untuk " + Project.Name + ".";
    }

    [RelayCommand(CanExecute = nameof(VmReady))]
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
                app.Log(p.Name + ": tidak ada folder dependensi di VM.");
                return;
            }
            var pick = app.Dialogs.PickMany("Folder ini hanya ada di VM. Pilih yang disalin sekali ke Windows untuk dibaca IDE. File yang berbeda di folder yang sama akan diganti.",
                found.Select(f => f.Folder + "  (" + (f.Kb >> 10).ToString("N0") + " MB" + (Directory.Exists(Path.Combine(p.WindowsDir, f.Folder)) ? ", sudah ada di Windows" : "") + ")").ToArray());
            if (pick == null || pick.Length == 0)
                return;
            var r = await app.Sync.CopyDependencies(p, pick.Select(i => found[i].Folder).ToList(), ct);
            app.Log(p.Name + ": " + r.Copied + " file dependensi disalin, " + r.Same + " sudah sama" + (r.Skipped.Count > 0
                ? ", " + r.Skipped.Count + " dilewati, misalnya " + string.Join("; ", r.Skipped.Take(3).Select(s => s.Key + " (" + s.Value + ")")) : "") + ".");
        });
    }

    [RelayCommand] void Add() => Edit(null);
    [RelayCommand] void EditSelected() { if (Project != null) Edit(Project); }

    void Edit(ProjectConfig original)
    {
        if (app.IsBusy)
        {
            app.StatusText = "Tunggu pekerjaan sebelumnya selesai.";
            return;
        }
        var edit = new ProjectEditViewModel(app.Config, original, app.Dialogs);
        if (!app.Dialogs.EditProject(edit))
            return;
        var projects = app.Config.Projects;
        if (original == null)
            projects.Add(edit.Result);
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

    [RelayCommand]
    void Remove()
    {
        var p = Project;
        if (p == null || !app.Dialogs.Ask("Lepas " + p.Name + " dari daftar? File di Windows, file di VM, dan container tidak dihapus."))
            return;
        app.Sync.Drop(p);
        app.Config.Projects.Remove(p);
        app.Config.Save();
        app.RaiseRefreshed();
    }

    // ---------- tindakan container ----------

    bool CanRunContainer(ContainerCommand command)
    {
        if (!app.Status.SshOk)
            return false;
        return command == ContainerCommand.Start ? exists && !running : command == ContainerCommand.Remove ? exists : running;
    }

    [RelayCommand(CanExecute = nameof(CanRunContainer))]
    async Task RunContainer(ContainerCommand command)
    {
        var c = Container;
        if (c == null || !Shell.SafeName(c.Name) || !app.NeedVm())
            return;
        if (command == ContainerCommand.Remove && !app.Dialogs.Ask("Hapus container " + c.Name + "? " +
            "Data di dalam container yang tidak disimpan di volume akan hilang permanen."))
            return;
        await app.Run(DockerService.Script(command, c.Name), ct => app.Docker.Run(command, c.Name, app.LogOutput, ct));
    }

    bool IsRunning() => app.Status.SshOk && running;

    [RelayCommand(CanExecute = nameof(IsRunning))]
    void OpenShell() { if (Container != null) app.Docker.OpenShell(Container.Name); }
}
