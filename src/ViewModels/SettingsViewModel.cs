using System;
using System.Collections.Generic;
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

    public SettingsViewModel(AppState app, Autostart autostart, CliInstaller cli) : base(app)
    {
        this.autostart = autostart;
        this.cli = cli;
        app.Refreshed += RefreshTexts;
        LockWhileBusy(SaveCommand, CreateSnapshotCommand, RestoreSnapshotCommand, DeleteSnapshotCommand);
    }

    // Teks, bukan angka: isian yang salah ketik harus bisa ditampilkan dan dijelaskan.
    [ObservableProperty] public partial string Cpus { get; set; }
    [ObservableProperty] public partial string Memory { get; set; }
    [ObservableProperty] public partial bool Notify { get; set; }
    [ObservableProperty] public partial bool DockerTunnel { get; set; }
    [ObservableProperty] public partial bool OpenAtLogin { get; set; }
    [ObservableProperty] public partial bool DockerCommand { get; set; }
    /// <summary>Kosong jika tidak ada docker lain yang mendahului.</summary>
    public string DockerWarning => otherDocker == null ? "" : T.OtherDocker(otherDocker);
    string otherDocker;
    [ObservableProperty] public partial List<string> Snapshots { get; set; }
    [ObservableProperty] public partial string SelectedSnapshot { get; set; }
    [ObservableProperty] public partial string SnapshotName { get; set; }

    static int MaxMemory => Desktop.MemoryMb - ReservedForWindows;
    public string CpuHint => T.CpuRange(Environment.ProcessorCount);
    public string MemoryHint => T.MemoryRange(MinMemory, MaxMemory);

    void RefreshTexts()
    {
        OnPropertyChanged(nameof(Language));
        OnPropertyChanged(nameof(CpuHint));
        OnPropertyChanged(nameof(MemoryHint));
        OnPropertyChanged(nameof(DockerWarning));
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
        Memory = c.MemoryMb.ToString();
        Notify = c.Notify;
        DockerTunnel = c.DockerTunnel;
        OpenAtLogin = autostart.Enabled;
        DockerCommand = cli.Enabled;
        otherDocker = cli.FindOther();
        OnPropertyChanged(nameof(DockerWarning));
        try
        {
            Snapshots = await app.Qemu.Snapshots();
        }
        catch (Exception e) { app.Log(T.SnapshotsFailed(e.Message)); }
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    void Save()
    {
        if (!int.TryParse(Cpus, out int cpus) || cpus < 1 || cpus > Environment.ProcessorCount)
        {
            app.StatusText = T.BadCpu(Environment.ProcessorCount);
            return;
        }
        if (!int.TryParse(Memory, out int memory) || memory < MinMemory || memory > MaxMemory)
        {
            app.StatusText = T.BadMemory(MinMemory, MaxMemory);
            return;
        }
        var c = app.Config;
        c.Cpus = cpus;
        c.MemoryMb = memory;
        c.Notify = Notify;
        c.DockerTunnel = DockerTunnel;
        c.Save();
        autostart.Enabled = OpenAtLogin;
        app.StatusText = T.Saved;
        if (DockerCommand == cli.Enabled)
            return;
        try
        {
            cli.Enabled = DockerCommand;
            if (DockerCommand)
                app.StatusText = T.SavedNewTerminal;
        }
        catch (Exception e)
        {
            DockerCommand = cli.Enabled;
            app.StatusText = T.CommandInstallFailed(e.Message);
        }
    }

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
