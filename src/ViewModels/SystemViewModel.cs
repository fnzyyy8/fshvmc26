using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public partial class SystemViewModel : PageViewModel
{
    readonly ConsoleViewModel console;
    public SystemViewModel(AppState app, ConsoleViewModel console) : base(app)
    {
        this.console = console;
        LockWhileBusy(ReloadCommand, RunUnitCommand, ShowLogCommand, UpgradeCommand, PruneCommand, DiskUsageCommand);
        app.Refreshed += () => OnPropertyChanged(nameof(ServiceTip)); // bahasanya bisa berganti
        app.PropertyChanged += (s, e) =>
        {
            if (e.PropertyName == nameof(AppState.IsIdle))
                OnPropertyChanged(nameof(ServiceTip));
        };
        app.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.IsIdle) && app.Status.SshOk) LoadIfEmpty(); };
    }

    [ObservableProperty] public partial List<ServiceRow> Services { get; set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ServiceTip)), NotifyCanExecuteChangedFor(nameof(RunUnitCommand), nameof(ShowLogCommand))] public partial ServiceRow Selected { get; set; }
    /// <summary>Alasan tombol layanan mati. null jika bisa ditekan.</summary>
    public string ServiceTip => !IsIdle ? T.WaitForJob : Selected == null ? T.PickService : null;
    bool CanUseService => IsIdle && Selected != null;

    protected override void OnSelected() => LoadIfEmpty();

    /// <summary>Selama Docker masih dinyalakan, daftarnya menunggu dan pesan pekerjaannya tidak ditimpa.</summary>
    void LoadIfEmpty()
    {
        if (IsSelected && (Services == null || Services.Count == 0) && (IsIdle || app.Status.SshOk))
            _ = Reload();
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    async Task Reload()
    {
        if (!app.NeedVm())
            return;
        try
        {
            var rows = await app.System.List();
            var keep = Selected;
            Services = rows;
            Selected = keep == null ? null : rows.FirstOrDefault(r => r.Name == keep.Name);
        }
        catch (Exception e) { app.Log(T.ServicesFailed(e.Message)); }
    }

    bool NeedSelection()
    {
        if (!app.NeedVm())
            return false;
        if (Selected != null && Shell.SafeName(Selected.Name))
            return true;
        app.StatusText = T.PickService;
        return false;
    }

    [RelayCommand(CanExecute = nameof(CanUseService))]
    async Task RunUnit(UnitCommand command)
    {
        if (!NeedSelection())
            return;
        var name = Selected.Name;
        if (command == UnitCommand.Stop && SystemService.ControlsVm(name))
        {
            app.Log(T.ServiceProtectedLog(name));
            app.StatusText = T.ServiceProtected;
            return;
        }
        bool stop = command == UnitCommand.Stop;
        if (command != UnitCommand.Start && !app.Dialogs.Ask(stop ? T.AskStopService(name) : T.AskRestartService(name), stop ? T.StopIt : T.Restart))
            return;
        await app.Run("systemctl " + command.ToString().ToLowerInvariant() + " " + name, ct => app.System.Run(command, name, app.LogOutput, ct));
        await Reload();
    }

    [RelayCommand(CanExecute = nameof(CanUseService))]
    async Task ShowLog() { if (NeedSelection()) await console.Run(SystemService.ServiceLog(Selected.Name)); }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    async Task Upgrade()
    {
        if (app.Dialogs.Ask(T.AskUpgrade, T.Update))
            await console.Run(SystemService.Upgrade);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    async Task Prune()
    {
        if (app.Dialogs.Ask(T.AskPrune, T.Delete))
            await console.Run(DockerService.Prune);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    Task DiskUsage() => console.Run(DockerService.DiskUsage);
}
