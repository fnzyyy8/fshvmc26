using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public partial class SettingsViewModel : PageViewModel
{
    const int MinMemory = 2048, ReservedForWindows = 6144;
    readonly Autostart autostart;
    readonly CliInstaller cli;

    public SettingsViewModel(AppState app, Autostart autostart, CliInstaller cli) : base(app)
    {
        this.autostart = autostart;
        this.cli = cli;
    }

    // Teks, bukan angka: isian yang salah ketik harus bisa ditampilkan dan dijelaskan.
    [ObservableProperty] public partial string Cpus { get; set; }
    [ObservableProperty] public partial string Memory { get; set; }
    [ObservableProperty] public partial bool Notify { get; set; }
    [ObservableProperty] public partial bool DockerTunnel { get; set; }
    [ObservableProperty] public partial bool OpenAtLogin { get; set; }
    [ObservableProperty] public partial bool DockerCommand { get; set; }
    /// <summary>Kosong jika tidak ada docker lain yang mendahului.</summary>
    [ObservableProperty] public partial string DockerWarning { get; set; }
    [ObservableProperty] public partial List<string> Snapshots { get; set; }
    [ObservableProperty] public partial string SelectedSnapshot { get; set; }
    [ObservableProperty] public partial string SnapshotName { get; set; }

    static int MaxMemory => Desktop.MemoryMb - ReservedForWindows;
    public string CpuHint => "1 sampai " + Environment.ProcessorCount;
    public string MemoryHint => MinMemory + " sampai " + MaxMemory + ", sisanya untuk Windows";

    protected override void OnSelected() { if (IsSelected) _ = Load(); }

    public async Task Load()
    {
        var c = app.Config;
        Cpus = c.Cpus.ToString();
        Memory = c.MemoryMb.ToString();
        Notify = c.Notify;
        DockerTunnel = c.DockerTunnel;
        OpenAtLogin = autostart.Enabled;
        DockerCommand = cli.Enabled;
        var other = cli.FindOther();
        DockerWarning = other == null ? "" : "Sudah ada docker lain di " + other + ". Selama program itu terpasang, terminal akan memakainya, bukan VM ini.";
        try
        {
            Snapshots = await app.Qemu.Snapshots();
        }
        catch (Exception e) { app.Log("Gagal membaca snapshot: " + e.Message); }
    }

    [RelayCommand]
    void Save()
    {
        if (!int.TryParse(Cpus, out int cpus) || cpus < 1 || cpus > Environment.ProcessorCount)
        {
            app.StatusText = "Jumlah CPU harus 1 sampai " + Environment.ProcessorCount + ".";
            return;
        }
        if (!int.TryParse(Memory, out int memory) || memory < MinMemory || memory > MaxMemory)
        {
            app.StatusText = "RAM harus " + MinMemory + " sampai " + MaxMemory + " MB.";
            return;
        }
        var c = app.Config;
        c.Cpus = cpus;
        c.MemoryMb = memory;
        c.Notify = Notify;
        c.DockerTunnel = DockerTunnel;
        c.Save();
        autostart.Enabled = OpenAtLogin;
        app.StatusText = "Pengaturan disimpan.";
        if (DockerCommand == cli.Enabled)
            return;
        try
        {
            cli.Enabled = DockerCommand;
            if (DockerCommand)
                app.StatusText = "Pengaturan disimpan. Buka terminal baru supaya perintah docker dikenali.";
        }
        catch (Exception e)
        {
            DockerCommand = cli.Enabled;
            app.StatusText = "Perintah docker gagal dipasang. " + e.Message;
        }
    }

    [RelayCommand]
    async Task CreateSnapshot()
    {
        var name = (SnapshotName ?? "").Trim();
        if (name.Length == 0)
        {
            app.StatusText = "Isi nama snapshot dulu.";
            return;
        }
        if (Snapshots != null && Snapshots.Contains(name))
        {
            app.StatusText = "Nama snapshot sudah dipakai.";
            return;
        }
        await RunSnapshot("-c", "Membuat snapshot", name);
    }

    [RelayCommand]
    Task RestoreSnapshot() =>
        RunSelected("-a", "Mengembalikan snapshot", "Kembalikan disk VM ke snapshot \"{0}\"? " +
        "Semua perubahan setelah snapshot itu, termasuk database, akan hilang permanen.");

    [RelayCommand]
    Task DeleteSnapshot() => RunSelected("-d", "Menghapus snapshot", "Hapus snapshot \"{0}\" secara permanen?");

    async Task RunSelected(string flag, string title, string question)
    {
        var name = SelectedSnapshot;
        if (string.IsNullOrEmpty(name))
        {
            app.StatusText = "Pilih snapshot dulu.";
            return;
        }
        if (app.Dialogs.Ask(string.Format(question, name)))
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
