using System;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Isian jendela Tambah/Ubah proyek. Proyek asli tidak berubah sampai pemanggil memakai Result.</summary>
public partial class ProjectEditViewModel : ObservableObject
{
    readonly AppConfig config;
    readonly ProjectConfig original;
    readonly IDialogs dialogs;

    /// <param name="original">null untuk proyek baru.</param>
    /// <param name="start">Isian awal proyek baru.</param>
    public ProjectEditViewModel(AppConfig config, ProjectConfig original, IDialogs dialogs, ProjectConfig start = null)
    {
        this.config = config;
        this.original = original;
        this.dialogs = dialogs;
        var p = original ?? start ?? ProjectConfig.New();
        Title = original == null ? T.AddProject : T.EditProject(original.Name);
        Name = p.Name;
        WindowsDir = p.WindowsDir;
        VmDir = p.VmDir;
        ComposeFiles = p.ComposeFiles;
        Url = p.Url;
        Ports = p.Ports;
        Exclude = p.Exclude;
        FirstCopyOnly = p.FirstCopyOnly;
        UseGitIgnore = p.UseGitIgnore;
        AutoSync = p.AutoSync;
        TwoWay = p.TwoWay;
        CopyPackages = p.CopyPackages;
        AutoStart = p.AutoStart;
        FixedPorts = p.FixedPorts;
        SkipMigrate = p.SkipMigrate;
        SkipInstall = p.SkipInstall;
        if (start != null)
            (givenName, givenVmDir) = (Name, VmDir);
    }

    public string Title { get; }
    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string WindowsDir { get; set; }
    [ObservableProperty] public partial string VmDir { get; set; }
    [ObservableProperty] public partial string ComposeFiles { get; set; }
    [ObservableProperty] public partial string Url { get; set; }
    [ObservableProperty] public partial string Ports { get; set; }
    [ObservableProperty] public partial string Exclude { get; set; }
    [ObservableProperty] public partial string FirstCopyOnly { get; set; }
    [ObservableProperty] public partial bool UseGitIgnore { get; set; }
    [ObservableProperty] public partial bool AutoSync { get; set; }
    [ObservableProperty] public partial bool TwoWay { get; set; }
    [ObservableProperty] public partial bool CopyPackages { get; set; }
    [ObservableProperty] public partial bool AutoStart { get; set; }
    [ObservableProperty] public partial bool FixedPorts { get; set; }
    [ObservableProperty] public partial bool SkipMigrate { get; set; }
    [ObservableProperty] public partial bool SkipInstall { get; set; }
    [ObservableProperty] public partial string Error { get; set; }
    /// <summary>Pengaturan lain terbuka.</summary>
    [ObservableProperty] public partial bool ShowMore { get; set; }
    // Yang diisi sendiri dari folder Windows, jadi boleh diganti saat pengguna memakai folder lain.
    string givenName = "", givenVmDir = "";

    /// <summary>Terisi setelah Simpan berhasil.</summary>
    public ProjectConfig Result { get; private set; }
    public event Action Saved;

    [RelayCommand]
    void Browse()
    {
        var dir = dialogs.PickFolder(WindowsDir);
        if (dir == null)
            return;
        WindowsDir = dir;
        var name = Path.GetFileName(dir);
        if (string.IsNullOrEmpty(Name) || Name == givenName)
            Name = givenName = name;
        if (string.IsNullOrEmpty(VmDir) || VmDir == givenVmDir)
            VmDir = givenVmDir = ProjectFinder.VmDirFor(config.User, name);
    }

    [RelayCommand]
    void Save()
    {
        // Isiannya tersembunyi, jadi harus mengikuti folder Windows yang diketik.
        if (original == null && (Trim(VmDir).Length == 0 || VmDir == givenVmDir) && Path.GetFileName(Trim(WindowsDir).TrimEnd('\\', '/')) is { Length: > 0 } folder)
            VmDir = givenVmDir = ProjectFinder.VmDirFor(config.User, folder);
        var p = original == null ? ProjectConfig.New() : original.Clone();
        p.Name = Trim(Name);
        p.WindowsDir = Trim(WindowsDir);
        p.VmDir = Trim(VmDir).TrimEnd('/');
        p.ComposeFiles = Trim(ComposeFiles);
        p.Url = Trim(Url);
        p.Ports = Trim(Ports);
        p.Exclude = Exclude ?? "";
        p.FirstCopyOnly = FirstCopyOnly ?? "";
        p.UseGitIgnore = UseGitIgnore;
        p.AutoSync = AutoSync;
        p.TwoWay = TwoWay;
        p.CopyPackages = CopyPackages;
        p.AutoStart = AutoStart;
        p.FixedPorts = FixedPorts;
        p.SkipMigrate = SkipMigrate;
        p.SkipInstall = SkipInstall;
        if (FixedPorts)
        {
            p.PortMap = new();
            p.VmPortMap = new();
        }
        p.NewVmDir |= original == null || p.VmDir != original.VmDir;
        var others = config.Projects.Where(x => x != original).ToList();
        Error = p.Validate(config.User);
        if (Error == null && original == null && p.WindowsDir.Length > 0 && ProjectFinder.TooBroad(p.WindowsDir))
            Error = T.PickedTooBroad(p.WindowsDir);
        if (Error == null && others.Any(x => x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
            Error = T.NameTaken;
        if (Error == null && others.Any(x => ProjectFinder.Overlaps(x.VmDir, p.VmDir)))
            Error = T.VmFolderOverlaps;
        if (Error != null)
        {
            // Yang salah ada di isian tersembunyi: perlihatkan.
            ShowMore |= Error != T.NameRequired && Error != T.NameTaken && Error != T.PickedTooBroad(p.WindowsDir) && Error != T.WindowsFolderMissing(p.WindowsDir);
            return;
        }
        Result = p;
        Saved?.Invoke();
    }

    static string Trim(string s) => (s ?? "").Trim();
}
