using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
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
    public ProjectEditViewModel(AppConfig config, ProjectConfig original, IDialogs dialogs)
    {
        this.config = config;
        this.original = original;
        this.dialogs = dialogs;
        var p = original ?? new ProjectConfig();
        Title = original == null ? "Tambah proyek" : "Ubah " + original.Name;
        Name = p.Name;
        WindowsDir = p.WindowsDir;
        VmDir = p.VmDir;
        ComposeFiles = p.ComposeFiles;
        Url = p.Url;
        Ports = p.Ports;
        Exclude = p.Exclude;
        FirstCopyOnly = p.FirstCopyOnly;
        AutoSync = p.AutoSync;
        AutoStart = p.AutoStart;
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
    [ObservableProperty] public partial bool AutoSync { get; set; }
    [ObservableProperty] public partial bool AutoStart { get; set; }
    [ObservableProperty] public partial string Error { get; set; }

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
        if (string.IsNullOrEmpty(Name))
            Name = name;
        if (string.IsNullOrEmpty(VmDir))
            VmDir = "/home/" + config.User + "/" + Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9._-]+", "-").Trim('-', '.');
    }

    [RelayCommand]
    void Save()
    {
        var p = original == null ? new ProjectConfig() : original.Clone();
        p.Name = Trim(Name);
        p.WindowsDir = Trim(WindowsDir);
        p.VmDir = Trim(VmDir).TrimEnd('/');
        p.ComposeFiles = Trim(ComposeFiles);
        p.Url = Trim(Url);
        p.Ports = Trim(Ports);
        p.Exclude = Exclude ?? "";
        p.FirstCopyOnly = FirstCopyOnly ?? "";
        p.AutoSync = AutoSync;
        p.AutoStart = AutoStart;
        var others = config.Projects.Where(x => x != original).ToList();
        Error = p.Validate(config.User);
        if (Error == null && others.Any(x => x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
            Error = "Nama proyek sudah dipakai.";
        if (Error == null && others.Any(x => (x.VmDir + "/").StartsWith(p.VmDir + "/") || (p.VmDir + "/").StartsWith(x.VmDir + "/")))
            Error = "Folder VM bertumpuk dengan proyek lain.";
        if (Error != null)
            return;
        Result = p;
        Saved?.Invoke();
    }

    static string Trim(string s) => (s ?? "").Trim();
}
