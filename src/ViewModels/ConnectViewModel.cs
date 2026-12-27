using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Jendela Hubungkan: memeriksa satu folder dan meringkasnya. Tidak ada yang disimpan di sini; pemanggil memakai hasilnya.</summary>
public partial class ConnectViewModel : ObservableObject
{
    readonly AppState app;
    int turn; // folder yang dipilih terakhir yang menang

    public ConnectViewModel(AppState app)
    {
        this.app = app;
        Notes = new List<string>();
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty)), NotifyCanExecuteChangedFor(nameof(ConnectCommand), nameof(ConnectAndRunCommand), nameof(EditDetailsCommand))]
    public partial bool HasProject { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmpty))] public partial bool IsChecking { get; private set; }
    public bool IsEmpty => !HasProject && !IsChecking;
    [ObservableProperty] public partial string Name { get; private set; }
    [ObservableProperty] public partial string Folder { get; private set; }
    [ObservableProperty] public partial string Size { get; private set; }
    [ObservableProperty] public partial string Compose { get; private set; }
    [ObservableProperty] public partial string Ports { get; private set; }
    /// <summary>Yang membuat proyeknya belum bisa dijalankan.</summary>
    [ObservableProperty] public partial string Problem { get; private set; }
    /// <summary>Yang perlu diketahui, tetapi tidak menghalangi.</summary>
    [ObservableProperty] public partial List<string> Notes { get; private set; }

    ProjectConfig found;
    bool canConnect, canRun;

    /// <summary>Pemeriksaan yang sedang berjalan.</summary>
    public Task Loading { get; private set; }

    // ---------- hasil ----------

    /// <summary>Folder yang dihubungkan. Kosong jika pengguna memilih mengubah rinciannya dulu.</summary>
    public List<string> Folders { get; } = new List<string>();
    public bool Run { get; private set; }
    /// <summary>Isian awal formulir rincian, atau null.</summary>
    public ProjectConfig Details { get; private set; }
    public event Action Done;

    [RelayCommand]
    void Browse()
    {
        var dir = app.Dialogs.PickFolder(Folder);
        if (dir != null)
            _ = Choose(dir);
    }

    public Task Choose(string dir) => Loading = Check(dir);

    async Task Check(string dir)
    {
        int mine = ++turn;
        HasProject = canConnect = canRun = false;
        found = null;
        Problem = null;
        Notes = new List<string>();
        IsChecking = true;
        try
        {
            NewProject n = null;
            string problem = null;
            (int Files, long Bytes) size = (0, 0);
            try
            {
                (n, size) = await Task.Run(() =>
                {
                    var x = NewProject.From(app.Config, dir);
                    return (x, x.IsNew ? new ProjectSync(app.Ssh, x.Project, app.Log).Measure() : (0, 0L));
                });
            }
            catch (UnknownProjectException) { problem = T.NoComposeHere; }
            catch (Exception e) when (e is InvalidOperationException or IOException or UnauthorizedAccessException) { problem = e.Message; }
            if (mine != turn)
                return;
            if (n is { IsNew: false })
                problem = T.AlreadyConnected(dir, n.Project.Name);
            else if (n != null)
                Show(n, size);
            else if (problem == T.NoComposeHere)
            {
                // Formulir lengkap tetap bisa dipakai, misalnya untuk nama file compose yang tidak biasa.
                found = ProjectConfig.New();
                found.WindowsDir = dir;
                found.Name = Path.GetFileName(dir.TrimEnd('\\', '/'));
                found.VmDir = ProjectFinder.VmDirFor(app.Config.User, found.Name);
            }
            Problem = problem ?? Problem;
        }
        finally
        {
            if (mine == turn)
                IsChecking = false;
        }
        EditDetailsCommand.NotifyCanExecuteChanged();
    }

    void Show(NewProject n, (int Files, long Bytes) size)
    {
        var (p, look) = (n.Project, n.Look);
        found = p;
        Name = p.Name;
        Folder = p.WindowsDir;
        Size = T.FolderContents(size.Files, size.Bytes >> 20);
        Compose = look == null ? T.NoComposeFile : string.Join(" + ", look.Files.Select(f => Path.GetRelativePath(p.WindowsDir, f).Replace('\\', '/'))) + (look.Services > 0 ? ", " + T.ContainerCount(look.Services) : "");
        var ports = look == null ? new List<(int Asked, int Now, string User)>() : app.Keeper.Preview(p, look.Ports);
        Ports = ports.Count == 0 ? T.NoPorts : string.Join(", ", ports.Select(x => x.Now == x.Asked ? x.Asked.ToString() : x.User == null ? T.PortWillMove(x.Asked, x.Now) : T.PortWillMoveFrom(x.Asked, x.Now, x.User)));
        Problem = look == null ? T.NoComposeHere : look.Broken ? T.ComposeBroken(Path.GetFileName(look.Files[0])) : null;
        if (look != null && Path.GetDirectoryName(look.Files[0]) is string at && !File.Exists(Path.Combine(at, ".env")) && File.Exists(Path.Combine(at, ".env.example")))
            Notes = new List<string> { T.EnvMissing };
        canConnect = true;
        canRun = Problem == null;
        HasProject = true;
    }

    bool CanConnect() => HasProject && canConnect;
    bool CanRun() => HasProject && canRun;
    bool CanEdit() => found != null;

    [RelayCommand(CanExecute = nameof(CanRun))]
    void ConnectAndRun()
    {
        Run = true;
        Connect();
    }

    [RelayCommand(CanExecute = nameof(CanConnect))]
    void Connect()
    {
        // Yang dipakai folder compose-nya, supaya pemeriksaan ulangnya menghasilkan proyek yang sama.
        var first = ProjectConfig.Split(found.ComposeFiles).FirstOrDefault();
        Folders.Add(first == null ? found.WindowsDir : Path.GetDirectoryName(Path.Combine(found.WindowsDir, first)));
        Done?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    void EditDetails()
    {
        Details = found;
        Done?.Invoke();
    }
}
