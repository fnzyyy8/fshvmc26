using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public partial class ConsoleViewModel : PageViewModel
{
    public ConsoleViewModel(AppState app) : base(app)
    {
        app.Refreshed += RefreshDirectories;
        RefreshDirectories();
        LockWhileBusy(RunInputCommand);
    }

    [ObservableProperty] public partial List<string> Directories { get; set; }
    [ObservableProperty] public partial string Directory { get; set; }
    [ObservableProperty] public partial string Input { get; set; }
    [ObservableProperty] public partial bool AsRoot { get; set; }
    public TextLog Output { get; } = new TextLog();

    /// <summary>Halaman lain menjalankan perintah di sini, jadi halaman ini perlu ditampilkan.</summary>
    public event Action Opened;

    void RefreshDirectories()
    {
        var items = new[] { "/home/" + app.Config.User }.Concat(app.Config.Projects.Select(p => p.VmDir)).ToList();
        if (Directories != null && items.SequenceEqual(Directories))
            return;
        var keep = Directory;
        Directories = items;
        Directory = items.Contains(keep) ? keep : items[0];
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    async Task RunInput()
    {
        var text = (Input ?? "").Trim();
        if (text.Length > 0)
            await Run(ConsoleCommand.In(Directory, text, AsRoot));
    }

    public async Task Run(ConsoleCommand c)
    {
        if (!app.NeedVm())
            return;
        if (app.IsBusy)
        {
            app.StatusText = T.WaitForJob;
            return;
        }
        Opened?.Invoke();
        Output.Append((c.Root ? "# " : "$ ") + c.Title);
        await app.Run(T.CommandJob, ct => app.Ssh.Stream(c.Script, c.Root, 7200, l => app.OnUi(() => Output.Append(l)), ct), true, true);
    }
}
