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
    public SystemViewModel(AppState app, ConsoleViewModel console) : base(app) { this.console = console; }

    [ObservableProperty] public partial List<ServiceRow> Services { get; set; }
    [ObservableProperty] public partial ServiceRow Selected { get; set; }

    protected override void OnSelected() { if (IsSelected && (Services == null || Services.Count == 0)) _ = Reload(); }

    [RelayCommand]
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

    [RelayCommand]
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
        if (command != UnitCommand.Start && !app.Dialogs.Ask(command == UnitCommand.Stop ? T.AskStopService(name) : T.AskRestartService(name)))
            return;
        await app.Run("systemctl " + command.ToString().ToLowerInvariant() + " " + name, ct => app.System.Run(command, name, app.LogOutput, ct));
        await Reload();
    }

    [RelayCommand]
    async Task ShowLog() { if (NeedSelection()) await console.Run(SystemService.ServiceLog(Selected.Name)); }

    [RelayCommand]
    async Task Upgrade()
    {
        if (app.Dialogs.Ask(T.AskUpgrade))
            await console.Run(SystemService.Upgrade);
    }

    [RelayCommand]
    async Task Prune()
    {
        if (app.Dialogs.Ask(T.AskPrune))
            await console.Run(DockerService.Prune);
    }

    [RelayCommand]
    Task DiskUsage() => console.Run(DockerService.DiskUsage);
}
