using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <param name="Name">Ditulis dalam bahasanya sendiri, supaya dikenali dari bahasa mana pun.</param>
public record LanguageChoice(Language Value, string Name)
{
    public static readonly LanguageChoice[] All = { new LanguageChoice(Language.Indonesian, "Indonesia"), new LanguageChoice(Language.English, "English") };
}

public partial class SettingsViewModel : PageViewModel
{
    const int MinMemory = 2048, ReservedForWindows = 6144;
    readonly Autostart autostart;
    readonly CliInstaller cli;
    /// <summary>Pilihan sedang diisi dari keadaan sebenarnya, bukan diubah pengguna.</summary>
    bool showing;
    Language shownIn = Lang.Current;

    public SettingsViewModel(AppState app, Autostart autostart, CliInstaller cli) : base(app)
    {
        this.autostart = autostart;
        this.cli = cli;
        Update = new UpdateNotice(app);
        app.Refreshed += RefreshTexts;
        LockWhileBusy(SaveCapacityCommand, SaveAdvancedCommand, CreateSnapshotCommand, RestoreSnapshotCommand, DeleteSnapshotCommand);
    }

    // Teks, bukan angka: isian yang salah ketik harus bisa ditampilkan dan dijelaskan.
    [ObservableProperty] public partial string Cpus { get; set; }
    [ObservableProperty] public partial string MemoryGb { get; set; }
    [ObservableProperty] public partial string DiskGb { get; set; }
    [ObservableProperty] public partial bool Notify { get; set; }
    [ObservableProperty] public partial bool OpenAtLogin { get; set; }
    /// <summary>Menyalakannya juga menyalakan OpenAtLogin, karena aplikasinya yang menyalakan Docker.</summary>
    [ObservableProperty] public partial bool StartDocker { get; set; }
    /// <summary>Perintah vmc, dan docker jika PlainDocker dicentang.</summary>
    [ObservableProperty] public partial bool DockerCommand { get; set; }
    [ObservableProperty] public partial bool PlainDocker { get; set; }
    /// <summary>Berbeda dari pilihan di atasnya: baru berlaku setelah Simpan.</summary>
    [ObservableProperty] public partial bool DockerTunnel { get; set; }
    /// <summary>Lanjutan terbuka.</summary>
    [ObservableProperty] public partial bool ShowAdvanced { get; set; }
    /// <summary>Kosong jika tidak ada docker lain yang mendahului.</summary>
    public string DockerWarning => otherDocker == null ? "" : T.OtherDocker(otherDocker);
    string otherDocker;
    [ObservableProperty] public partial List<string> Snapshots { get; set; }
    [ObservableProperty] public partial string SelectedSnapshot { get; set; }
    [ObservableProperty] public partial string SnapshotName { get; set; }

    static int MaxMemory => Math.Max(MinMemory, Desktop.MemoryMb - ReservedForWindows);
    static string Gb(int mb) => (mb / 1024.0).ToString("0.##", Lang.Culture);
    /// <summary>Dibulatkan ke bawah, supaya batas yang ditampilkan selalu diterima.</summary>
    static string MaxGb => Gb(MaxMemory / 512 * 512);
    public string CpuHint => T.CpuRange(Environment.ProcessorCount);
    /// <summary>Disk hanya bisa dibesarkan. 0 jika ukurannya tidak terbaca.</summary>
    int MinDisk => app.Qemu.DiskGb();
    /// <summary>Ruang kosong di drive tempat file itu. Diganti oleh tes.</summary>
    public Func<string, long> FreeBytes = file => new DriveInfo(Path.GetPathRoot(file)).AvailableFreeSpace;
    /// <summary>Yang sudah dipakai file disknya, ditambah ruang kosong di Windows dikurangi 10 GB.</summary>
    int MaxDisk
    {
        get
        {
            try
            {
                var file = new FileInfo(app.Qemu.Disk);
                return Math.Max(MinDisk, (int)((file.Length + FreeBytes(file.FullName) >> 30) - 10));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { return MinDisk; }
        }
    }
    public string DiskHint => MinDisk == 0 ? "" : T.DiskRange(MinDisk, MaxDisk);
    public string MemoryHint => T.MemoryRange(Gb(MinMemory), MaxGb);

    void RefreshTexts()
    {
        if (shownIn != Lang.Current)
        {
            shownIn = Lang.Current;
            MemoryGb = MemoryGb?.Replace(shownIn == VmControl.Language.English ? ',' : '.', shownIn == VmControl.Language.English ? '.' : ',');
        }
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(CpuHint));
        OnPropertyChanged(nameof(MemoryHint));
        OnPropertyChanged(nameof(DiskHint));
        OnPropertyChanged(nameof(DockerWarning));
        OnPropertyChanged(nameof(VersionText));
    }

    // ---------- pembaruan ----------

    // Installer barunya diunduh lewat browser. Token GitHub tidak pernah ditanam di aplikasi.
    public string VersionText => T.InstalledVersion(AppRelease.Version);
    /// <summary>null: halaman rilisnya belum ada, jadi hanya versinya yang tampil.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUpdate))] public partial string ReleasesUrl { get; set; } = AppRelease.PageUrl;
    public UpdateNotice Update { get; }
    public Action<string> OpenPage { get; init; } = Desktop.OpenUrl;
    public bool CanUpdate => ReleasesUrl != null;

    [RelayCommand]
    void OpenReleases()
    {
        if (ReleasesUrl == null)
            return;
        try
        {
            OpenPage(ReleasesUrl);
        }
        catch (Exception e) when (e is Win32Exception || e is IOException) { app.StatusText = T.PageNotOpened(ReleasesUrl, e.Message); }
    }

    public LanguageChoice[] Languages => LanguageChoice.All;

    /// <summary>Langsung disimpan dan dipakai saat dipilih, tanpa tombol Simpan.</summary>
    public LanguageChoice Language
    {
        get => Languages.First(l => l.Value == Lang.Current);
        set
        {
            if (value == null || value.Value == Lang.Current)
                return;
            var old = app.Config.Language;
            try
            {
                if (app.IsBusy)
                    throw new InvalidOperationException(T.WaitForJob);
                app.Config.Language = Lang.Code(value.Value);
                app.Config.Save();
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidOperationException)
            {
                app.Config.Language = old;
                app.StatusText = T.LanguageNotSaved(e.Message);
                OnPropertyChanged();
                return;
            }
            Lang.Use(value.Value); // semua halaman menyusun ulang teksnya, termasuk halaman ini
        }
    }

    protected override void OnSelected() { if (IsSelected) _ = Load(); }

    public async Task Load()
    {
        var c = app.Config;
        Cpus = c.Cpus.ToString();
        MemoryGb = Gb(c.MemoryMb);
        ShowDisk();
        DockerTunnel = c.DockerTunnel;
        ShowSwitches();
        otherDocker = cli.FindOther();
        OnPropertyChanged(nameof(DockerWarning));
        try
        {
            Snapshots = await app.Qemu.Snapshots();
        }
        catch (Exception e) { app.Log(T.SnapshotsFailed(e.Message)); }
    }

    void ShowDisk()
    {
        DiskGb = MinDisk == 0 ? "" : Math.Max(MinDisk, app.Config.DiskGb).ToString();
        OnPropertyChanged(nameof(DiskHint));
    }

    // ---------- Umum: langsung tersimpan ----------

    void ShowSwitches()
    {
        showing = true;
        Notify = app.Config.Notify;
        OpenAtLogin = autostart.Enabled;
        StartDocker = OpenAtLogin && app.Config.StartAtLogin;
        DockerCommand = cli.Enabled;
        PlainDocker = cli.Docker;
        showing = false;
    }

    partial void OnNotifyChanged(bool value) => Apply(() => Store(c => c.Notify = value, c => c.Notify = !value), T.SettingsNotSaved);
    partial void OnOpenAtLoginChanged(bool value) => ApplyLogin(() => autostart.Enabled = value);
    partial void OnStartDockerChanged(bool value) => ApplyLogin(() =>
    {
        if (value)
            autostart.Install();
        Store(c => c.StartAtLogin = value, c => c.StartAtLogin = !value);
    });

    /// <summary>Kedua pilihan ini saling memengaruhi.</summary>
    void ApplyLogin(Action write)
    {
        if (showing)
            return;
        Apply(write, T.SettingsNotSaved);
        ShowSwitches();
    }
    partial void OnDockerCommandChanged(bool value) => Apply(() => cli.Enabled = value, T.CommandInstallFailed, value ? T.SavedNewTerminal : T.Saved);
    partial void OnPlainDockerChanged(bool value) => Apply(() => cli.Docker = value, T.CommandInstallFailed);

    /// <summary>Menyimpan satu pilihan. Jika gagal, semuanya kembali menampilkan keadaan sebenarnya.</summary>
    void Apply(Action write, Func<string, string> failed, string saved = null)
    {
        if (showing)
            return;
        try
        {
            if (app.IsBusy)
                throw new InvalidOperationException(T.WaitForJob);
            write();
            app.StatusText = saved ?? T.Saved;
        }
        catch (Exception e)
        {
            app.StatusText = failed(e.Message);
            ShowSwitches();
        }
    }

    /// <summary>Isi yang gagal ditulis ke file tidak boleh tetap dipakai.</summary>
    void Store(Action<AppConfig> set, Action<AppConfig> undo)
    {
        set(app.Config);
        try
        {
            app.Config.Save();
        }
        catch
        {
            undo(app.Config);
            throw;
        }
    }

    // ---------- Kapasitas dan Lanjutan: lewat Simpan ----------

    [RelayCommand(CanExecute = nameof(IsIdle))]
    void SaveCapacity()
    {
        if (!int.TryParse(Cpus, out int cpus) || cpus < 1 || cpus > Environment.ProcessorCount)
        {
            app.StatusText = T.BadCpu(Environment.ProcessorCount);
            return;
        }
        if (!ReadMemory(out int memory))
        {
            app.StatusText = T.BadMemory(Gb(MinMemory), MaxGb);
            return;
        }
        var (oldCpus, oldMemory, oldDisk) = (app.Config.Cpus, app.Config.MemoryMb, app.Config.DiskGb);
        int disk = oldDisk, min = MinDisk;
        if (min > 0 && (DiskGb ?? "").Trim() != Math.Max(min, oldDisk).ToString() && (!int.TryParse(DiskGb, out disk) || disk < min || disk > MaxDisk))
        {
            app.StatusText = T.BadDisk(min, MaxDisk);
            return;
        }
        Apply(() => Store(c => (c.Cpus, c.MemoryMb, c.DiskGb) = (cpus, memory, disk), c => (c.Cpus, c.MemoryMb, c.DiskGb) = (oldCpus, oldMemory, oldDisk)), T.SettingsNotSaved);
    }

    /// <summary>Koma dan titik sama-sama tanda desimal, apa pun bahasanya. Nilai yang tidak diubah tetap persis sama, walaupun tampilannya dibulatkan.</summary>
    bool ReadMemory(out int mb)
    {
        mb = app.Config.MemoryMb;
        var style = NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite;
        if (!double.TryParse((MemoryGb ?? "").Replace(',', '.'), style, CultureInfo.InvariantCulture, out double gb))
            return false;
        if (gb.ToString("0.##", Lang.Culture) == Gb(mb))
            return true;
        if (!(gb * 1024 >= MinMemory && gb * 1024 <= MaxMemory))
            return false;
        mb = (int)Math.Round(gb * 1024);
        return true;
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    void SaveAdvanced()
    {
        bool tunnel = DockerTunnel, old = app.Config.DockerTunnel;
        Apply(() => Store(c => c.DockerTunnel = tunnel, c => c.DockerTunnel = old), T.SettingsNotSaved);
    }

    // ---------- snapshot ----------

    [RelayCommand(CanExecute = nameof(IsIdle))]
    async Task CreateSnapshot()
    {
        var name = (SnapshotName ?? "").Trim();
        if (name.Length == 0)
        {
            app.StatusText = T.SnapshotNameFirst;
            return;
        }
        if (Snapshots != null && Snapshots.Contains(name))
        {
            app.StatusText = T.SnapshotNameTaken;
            return;
        }
        await RunSnapshot("-c", T.CreatingSnapshot, name);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    Task RestoreSnapshot() =>
        RunSelected("-a", T.RestoringSnapshot, T.AskRestoreSnapshot, T.Restore);

    [RelayCommand(CanExecute = nameof(IsIdle))]
    Task DeleteSnapshot() => RunSelected("-d", T.DeletingSnapshot, T.AskDeleteSnapshot, T.Delete);

    async Task RunSelected(string flag, string title, Func<string, string> question, string yes)
    {
        var name = SelectedSnapshot;
        if (string.IsNullOrEmpty(name))
        {
            app.StatusText = T.PickSnapshot;
            return;
        }
        if (app.Dialogs.Ask(question(name), yes, danger: true))
            await RunSnapshot(flag, title, name);
    }

    async Task RunSnapshot(string flag, string title, string name)
    {
        app.Power = PowerPhase.Stopping; // disk sedang dipakai, jadi terminal tidak boleh menyalakan VM
        try
        {
            await app.Run(title, ct => app.Qemu.Snapshot(flag, name), false);
        }
        finally { app.Power = PowerPhase.None; }
        await Load();
    }
}
