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
        catch (Exception e) { app.Log("Gagal membaca layanan: " + e.Message); }
    }

    bool NeedSelection()
    {
        if (!app.NeedVm())
            return false;
        if (Selected != null && Shell.SafeName(Selected.Name))
            return true;
        app.StatusText = "Pilih layanan dulu.";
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
            app.Log(name + " tidak bisa dihentikan dari sini, karena aplikasi ini terhubung lewat layanan itu.");
            app.StatusText = "Layanan ini dipakai untuk mengendalikan VM.";
            return;
        }
        if (command != UnitCommand.Start && !app.Dialogs.Ask((command == UnitCommand.Stop ? "Hentikan" : "Restart") + " layanan " + name + " di VM?"))
            return;
        await app.Run("systemctl " + command.ToString().ToLowerInvariant() + " " + name, ct => app.System.Run(command, name, app.LogOutput, ct));
        await Reload();
    }

    [RelayCommand]
    async Task ShowLog() { if (NeedSelection()) await console.Run(SystemService.ServiceLog(Selected.Name)); }

    [RelayCommand]
    async Task Upgrade()
    {
        if (app.Dialogs.Ask("Perbarui semua paket Ubuntu di VM? Docker dan container bisa ikut restart."))
            await console.Run(SystemService.Upgrade);
    }

    [RelayCommand]
    async Task Prune()
    {
        if (app.Dialogs.Ask("Hapus cache build dan image tanpa nama? Container, volume, dan database tidak disentuh."))
            await console.Run(DockerService.Prune);
    }

    [RelayCommand]
    Task DiskUsage() => console.Run(DockerService.DiskUsage);
}
