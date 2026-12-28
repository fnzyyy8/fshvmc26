using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Urutannya sama dengan isi Tabs di MainWindow.</summary>
public enum Page { Projects, Settings, Vm, Console, System, Guide, Setup }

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
    public GuideViewModel Guide { get; }
    /// <summary>null jika VM-nya sudah ada.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SetupMode), nameof(NormalMode), nameof(NeedsSetup), nameof(ShowBar))] public partial SetupViewModel Setup { get; private set; }
    /// <summary>Menu hanya berisi Siapkan dan Panduan.</summary>
    public bool SetupMode => Setup != null;
    public bool NormalMode => !SetupMode;
    /// <summary>VM belum ada atau setengah jadi, jadi tidak boleh dinyalakan, dimatikan, atau diisi dari luar penyiapan.</summary>
    public bool NeedsSetup => Setup != null && !Setup.IsDone;
    /// <summary>Selama penyiapan, kemajuan dan tombol Batal ada di halamannya.</summary>
    public bool ShowBar => Setup == null || !Setup.IsRunning || SelectedPage != Page.Setup;

    public MainViewModel(AppState app, Autostart autostart)
    {
        App = app;
        installer = new CliInstaller(app.Config.DataDir);
        Projects = new ProjectsViewModel(app, installer);
        Vm = new VmViewModel(app);
        Console = new ConsoleViewModel(app);
        System = new SystemViewModel(app, Console);
        Settings = new SettingsViewModel(app, autostart, installer);
        Guide = new GuideViewModel(app);
        if (SetupService.Needed(app.Config))
            Setup = CreateSetup();
        pages = new PageViewModel[] { Projects, Settings, Vm, Console, System, Guide, Setup }; // urutan sama dengan Page
        if (SetupMode)
            SelectedPage = Page.Setup;
        else
            pages[0].Select(true);
        Console.Opened += () => SelectedPage = Page.Console;
        Projects.LearnAsked += Learn;
        app.Refreshed += Refresh;
        app.LockWhileBusy(StartCommand, StopCommand, RestartCommand, RunHeadCommand);
        Refresh();
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasHeadAction), nameof(ShowLearn))] public partial StatusHead Head { get; private set; }
    /// <summary>Tautan ke Panduan, hanya saat Docker sendiri yang bermasalah.</summary>
    public bool ShowLearn => Head.State is DockerState.DockerDown or DockerState.Crashed;
    /// <summary>Nama proyek yang berjalan, atau null.</summary>
    [ObservableProperty] public partial string HeadTip { get; private set; }
    public bool HasHeadAction => Head.Action != HeadAction.None;
    public string HeadText => Head.Action switch { HeadAction.TurnOn => T.TurnOn, HeadAction.Restart => T.TurnOnAgain, HeadAction.Look => T.Look, _ => "" };
    /// <summary>Menu berisi Matikan. Jika tidak, berisi Nyalakan.</summary>
    [ObservableProperty] public partial bool CanTurnOff { get; private set; }

    // ---------- penyiapan ----------

    SetupViewModel CreateSetup()
    {
        var service = new SetupService(App.Config, App.Ssh, App.Qemu, installer, Path.Combine(AppContext.BaseDirectory, "qemu"));
        // Di thread lain: menyalin dan memeriksa file besar tidak boleh membekukan jendela.
        var setup = new SetupViewModel(App, (progress, ct) => Task.Run(() => service.Run(progress, ct))) { Settings = Settings };
        setup.Finished += CloseSetup;
        setup.GuideAsked += () => OpenGuide(GuideViewModel.Start);
        setup.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName != nameof(SetupViewModel.State))
                return;
            OnPropertyChanged(nameof(NeedsSetup));
            OnPropertyChanged(nameof(ShowBar));
            Refresh();
        };
        return setup;
    }

    void CloseSetup()
    {
        if (SelectedPage == Page.Setup) // yang sedang membaca Panduan tidak diganggu
            SelectedPage = Page.Projects;
        Setup = null;
        Refresh();
    }

    // ---------- menu ----------

    [ObservableProperty] public partial Page SelectedPage { get; set; }
    /// <summary>Selalu tertutup saat aplikasi dibuka; tidak diingat.</summary>
    [ObservableProperty] public partial bool AdvancedOpen { get; private set; }

    static bool IsAdvanced(Page page) => page is Page.Vm or Page.Console or Page.System;

    partial void OnSelectedPageChanged(Page oldValue, Page newValue)
    {
        pages[(int)oldValue].Select(false);
        pages[(int)newValue].Select(true);
        if (IsAdvanced(newValue))
            AdvancedOpen = true;
        OnPropertyChanged(nameof(ShowBar));
    }

    void OpenGuide(string section)
    {
        Guide.Open(section);
        SelectedPage = Page.Guide;
    }

    [RelayCommand]
    void Learn() => OpenGuide(GuideViewModel.Help);

    [RelayCommand]
    void ToggleAdvanced()
    {
        AdvancedOpen = !AdvancedOpen;
        if (!AdvancedOpen && IsAdvanced(SelectedPage))
            SelectedPage = Page.Projects;
    }

    void Refresh()
    {
        // Folder VM yang tadinya hilang sudah dikembalikan.
        if (NeedsSetup && !Setup.IsRunning && !SetupService.Needed(App.Config))
        {
            CloseSetup();
            return;
        }
        Head = NeedsSetup ? StatusHead.Of(Setup.State) : StatusHead.Of(App.Status, App.Loaded, App.WasOk, App.Power, App.Config.Projects);
        var names = Head.State == DockerState.Ready ? StatusHead.RunningProjects(App.Status, App.Config.Projects) : [];
        HeadTip = names.Count == 0 ? null : string.Join("\n", names);
        CanTurnOff = App.Loaded && App.Status.VmRunning;
        OnPropertyChanged(nameof(HeadText)); // bahasa bisa berganti tanpa mengubah tombolnya
        foreach (var command in new IRelayCommand[] { StartCommand, StopCommand, RestartCommand, RunHeadCommand })
            command.NotifyCanExecuteChanged();
    }

    // ---------- daya ----------

    bool Ready() => App.IsIdle && App.Loaded && !NeedsSetup;
    bool IsOn() => Ready() && App.Status.VmRunning;

    bool CanHead() => Head.Action switch { HeadAction.None => false, HeadAction.Restart => IsOn(), _ => Ready() };

    /// <summary>Tombol di samping judul.</summary>
    [RelayCommand(CanExecute = nameof(CanHead))]
    Task RunHead()
    {
        if (Head.Action == HeadAction.TurnOn)
            return Start();
        if (Head.Action == HeadAction.Restart)
            return Restart();
        if (Head.Action == HeadAction.Look)
        {
            SelectedPage = Page.Projects;
            Projects.SelectKey(Head.LookKey);
        }
        return Task.CompletedTask;
    }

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
        await App.Run(T.TurningOnDocker, async ct =>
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

    /// <summary>Power diisi sejak awal, supaya perintah terminal yang diketik saat booting menunggu, bukan gagal.</summary>
    internal async Task StartAtLogin()
    {
        if (NeedsSetup || !App.Config.StartAtLogin)
            return;
        try
        {
            await During(PowerPhase.Starting, async () =>
            {
                await App.Refresh(false);
                await StartCore();
            });
        }
        catch (Exception e) { App.Log(T.Error(e.Message)); }
    }

    [RelayCommand(CanExecute = nameof(IsOn))]
    async Task Stop()
    {
        if (App.Dialogs.Ask(T.AskTurnOff + App.CommandWarning, T.TurnOff))
            await During(PowerPhase.Stopping, () => PowerOff(T.TurningOffDocker));
    }

    [RelayCommand(CanExecute = nameof(IsOn))]
    async Task Restart()
    {
        if (!App.Dialogs.Ask(T.AskRestartDocker + App.CommandWarning, T.TurnOnAgain))
            return;
        await During(PowerPhase.Stopping, async () =>
        {
            if (!await PowerOff(T.TurningOffDocker))
                return;
            App.Power = PowerPhase.Starting;
            await StartCore();
        });
    }

    async Task<bool> PowerOff(string name)
    {
        bool off = false;
        await App.Run(name, async ct => { off = await StopCore(ct); if (!off && !ct.IsCancellationRequested) throw new Exception(T.DockerStillOn); });
        return off;
    }

    internal bool ConfirmForceStop() => App.Dialogs.Ask(T.AskForceStop, T.ForceOff, T.KeepWaiting, true);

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
        if (!ConfirmForceStop())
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
        App.Every(60000, () => _ = Settings.Update.Tick());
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
            if (NeedsSetup)
                App.RaiseRefreshed(); // belum ada VM yang bisa dipantau
            else if (!App.IsBusy)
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
        if (!App.Status.SshOk || pumping || NeedsSetup)
            return;
        pumping = true;
        await App.Clock.Ready(); // juga tanpa proyek yang disinkronkan: container ikut memakai jam VM
        bool failed = false;
        foreach (var p in App.Config.Projects.Where(x => x.AutoSync).ToList())
        {
            try
            {
                await App.Sync.Pump(p);
                App.Sync.Packages(p);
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
        if (App.IsBusy && !App.Dialogs.Ask(T.AskQuitBusy, T.Quit))
            return false;
        if (App.ActiveCommands > 0 && !App.Dialogs.Ask(T.AskQuit + App.CommandWarning, T.Quit))
            return false;
        cli?.Dispose();
        Projects.Log.Stop();
        App.Shutdown();
        return true;
    }
}
