using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Jendela utama: judul status, tombol daya, menu, dan pemantauan berkala.</summary>
public partial class MainViewModel : ObservableObject
{
    readonly PageViewModel[] pages;
    bool pumping;
    string lastSyncError = "";
    CliHost cli;
    readonly CliInstaller installer;

    public AppState App { get; }
    public ProjectsViewModel Projects { get; }
    public VmViewModel Vm { get; }
    public ConsoleViewModel Console { get; }
    public SystemViewModel System { get; }
    public SettingsViewModel Settings { get; }

    public MainViewModel(AppState app, Autostart autostart)
    {
        App = app;
        Projects = new ProjectsViewModel(app);
        Vm = new VmViewModel(app);
        Console = new ConsoleViewModel(app);
        System = new SystemViewModel(app, Console);
        installer = new CliInstaller(app.Config.DataDir);
        Settings = new SettingsViewModel(app, autostart, installer);
        pages = new PageViewModel[] { Projects, Vm, Console, System, Settings }; // urutan sama dengan menu
        pages[0].Select(true);
        Console.Opened += () => SelectedPage = Array.IndexOf(pages, Console);
        app.Refreshed += Refresh;
        Refresh();
    }

    [ObservableProperty] public partial string Headline { get; set; }
    [ObservableProperty] public partial string Subtitle { get; set; }
    [ObservableProperty] public partial Health Health { get; set; }
    [ObservableProperty] public partial int SelectedPage { get; set; }

    partial void OnSelectedPageChanged(int oldValue, int newValue)
    {
        if (oldValue >= 0)
            pages[oldValue].Select(false);
        if (newValue >= 0)
            pages[newValue].Select(true);
    }

    void Refresh()
    {
        var s = App.Status;
        bool loaded = App.Loaded;
        bool bad = s.VmRunning && (!s.SshOk || !s.DockerOk || s.Containers.Any(c => c.Unhealthy) || s.Urls.Any(u => !u.Value && !s.Starting.Contains(u.Key)));
        Health = !loaded || !s.VmRunning ? Health.Off : s.Panic ? Health.Bad : bad ? Health.Warn : Health.Ok;
        if (!loaded)
        {
            Headline = T.CheckingVm;
            Subtitle = "";
        }
        else if (!s.VmRunning)
        {
            Headline = T.VmOff;
            Subtitle = T.VmOffHint;
        }
        else if (s.Panic)
        {
            Headline = T.VmCrashed;
            Subtitle = T.VmCrashedHint;
        }
        else if (!s.SshOk && App.WasOk)
        {
            Headline = T.VmLost;
            Subtitle = T.VmLostHint;
        }
        else if (!s.SshOk)
        {
            Headline = T.VmBooting;
            Subtitle = T.VmBootingHint;
        }
        else
        {
            Headline = !s.DockerOk ? T.DockerTrouble : bad ? T.NeedsAttention : T.AllGood;
            Subtitle = T.Totals(s.Containers.Count(c => c.Running), s.Containers.Count, s.Load);
        }
        StartCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
        RestartCommand.NotifyCanExecuteChanged();
    }

    // ---------- daya ----------

    bool Ready() => App.Loaded;

    [RelayCommand(CanExecute = nameof(Ready))]
    Task Start() => During(PowerPhase.Starting, StartCore);

    /// <summary>Perintah terminal membaca Power: menunggu saat VM dinyalakan, ditolak saat VM dimatikan.</summary>
    async Task During(PowerPhase phase, Func<Task> work)
    {
        App.Power = phase;
        try
        {
            await work();
        }
        finally { App.Power = PowerPhase.None; }
    }

    async Task StartCore()
    {
        await App.Run(T.Start, async ct =>
        {
            await App.Qemu.Start(App.Log, ct);
            if (ct.IsCancellationRequested)
                return;
            await App.Refresh(false);
            var failed = new List<string>();
            foreach (var p in App.Config.Projects.Where(x => x.AutoStart).ToList())
            {
                if (ct.IsCancellationRequested)
                    return;
                try
                {
                    await App.Up(p, ComposeCommand.Up, ct);
                }
                catch (Exception e)
                {
                    failed.Add(p.Name);
                    App.Log(p.Name + ": " + e.Message);
                }
            }
            if (failed.Count > 0)
                throw new Exception(T.SomeFailedToStart(string.Join(", ", failed)));
        });
    }

    [RelayCommand(CanExecute = nameof(Ready))]
    async Task Stop()
    {
        if (App.Dialogs.Ask(T.AskStopVm + App.CommandWarning))
            await During(PowerPhase.Stopping, () => PowerOff(T.Stop));
    }

    [RelayCommand(CanExecute = nameof(Ready))]
    async Task Restart()
    {
        if (!App.Dialogs.Ask(T.AskRestartVm + App.CommandWarning))
            return;
        await During(PowerPhase.Stopping, async () =>
        {
            if (!await PowerOff(T.TurningOffVm))
                return;
            App.Power = PowerPhase.Starting;
            await StartCore();
        });
    }

    async Task<bool> PowerOff(string name)
    {
        bool off = false;
        await App.Run(name, async ct => { off = await StopCore(ct); if (!off && !ct.IsCancellationRequested) throw new Exception(T.VmStillOn); });
        return off;
    }

    async Task<bool> StopCore(CancellationToken ct)
    {
        if (App.Status.SshOk)
            foreach (var p in App.Config.Projects.Where(x => App.ContainersOf(x).Any(c => c.Running)).ToList())
            {
                App.Log(T.StoppingProject(p.Name));
                try
                {
                    await App.Docker.Compose(p, ComposeCommand.Stop, App.LogOutput, ct, 180);
                }
                catch (Exception e) { App.Log(p.Name + ": " + e.Message); }
                if (ct.IsCancellationRequested)
                    return false;
            }
        if (ct.IsCancellationRequested)
            return false;
        // Setelah perintah mati dikirim, prosesnya tidak bisa ditarik kembali.
        App.DisallowCancel(T.PointOfNoReturn);
        if (await App.Qemu.Stop(App.Log))
            return true;
        if (!App.Dialogs.Ask(T.AskForceStop))
            return false;
        await App.Qemu.ForceStop();
        return true;
    }

    // ---------- pemantauan ----------

    public void Begin()
    {
        App.Log(T.AppOpened);
        cli = new CliHost(App, CliProtocol.InstanceId(App.Config.FilePath));
        cli.Start();
        _ = Task.Run(() => new RecoveryStore(App.Config.DataDir).Clean(DateTime.Now));
        UpdateCommand();
        Poll();
        App.Every(1000, Pump);
    }

    /// <summary>Aplikasi bisa baru saja diperbarui atau dipindah, sedangkan docker.exe masih yang lama.</summary>
    async void UpdateCommand()
    {
        try
        {
            await Task.Run(installer.Update);
        }
        catch (Exception e) { App.Log(T.CommandUpdateFailed(e.Message)); }
    }

    async void Poll()
    {
        while (!App.Quitting)
        {
            if (!App.IsBusy)
                try
                {
                    await App.Refresh(true);
                }
                catch (Exception e) { App.Log(T.StatusFailed(e.Message)); }
            await Task.Delay(App.PollDelay);
        }
    }

    /// <summary>Mengirim perubahan file proyek yang disinkronkan otomatis.</summary>
    async void Pump()
    {
        if (!App.Status.SshOk || pumping)
            return;
        pumping = true;
        bool failed = false;
        foreach (var p in App.Config.Projects.Where(x => x.AutoSync).ToList())
        {
            try
            {
                await App.Sync.Pump(p);
                App.ReviewDeletes(p);
                lastSyncError = "";
            }
            catch (Exception e)
            {
                if (e.Message != lastSyncError)
                    App.Log(T.SyncFailed(p.Name, e.Message));
                lastSyncError = e.Message;
                failed = true;
            }
        }
        if (failed)
            await Task.Delay(10000);
        pumping = false;
        Projects.RefreshProjectInfo();
    }

    /// <summary>false jika pengguna memilih tetap menunggu pekerjaan yang berjalan.</summary>
    public bool Quit()
    {
        if (App.IsBusy && !App.Dialogs.Ask(T.AskQuitBusy))
            return false;
        if (App.ActiveCommands > 0 && !App.Dialogs.Ask(T.AskQuit + App.CommandWarning))
            return false;
        cli?.Dispose();
        Projects.Log.Stop();
        App.Shutdown();
        return true;
    }
}
