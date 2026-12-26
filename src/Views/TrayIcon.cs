using System;
using WF = System.Windows.Forms;

namespace VmControl;

/// <summary>Ikon dan menu di system tray.</summary>
public class TrayIcon : IDisposable
{
    readonly WF.NotifyIcon icon = new WF.NotifyIcon();
    bool hinted;

    public TrayIcon(MainWindow window, MainViewModel main, Action quit)
    {
        // Windows memilih sendiri ukuran yang pas dari app.ico.
        using (var s = Program.Logo())
            icon.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
        Action title = () => icon.Text = main.Head.Title;
        title();
        main.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(MainViewModel.Head)) title(); };
        icon.Visible = true;
        var m = new WF.ContextMenuStrip();
        var open = m.Items.Add("", null, (s, e) => window.Open());
        var power = m.Items.Add("", null, (s, e) =>
        {
            if (!main.CanTurnOff)
            {
                main.StartCommand.Execute(null);
                return;
            }
            window.Open(); // pertanyaannya muncul di atas jendela
            main.StopCommand.Execute(null);
        });
        var exit = m.Items.Add("", null, (s, e) => quit());
        // Ditulis tiap kali dibuka, jadi selalu memakai bahasa yang dipilih.
        m.Opening += (s, e) =>
        {
            open.Text = T.OpenVmControl;
            power.Text = main.CanTurnOff ? T.TurnOffDocker : T.TurnOnDocker;
            exit.Text = T.QuitKeepDocker;
            exit.Enabled = !main.App.IsBusy && window.OwnedWindows.Count == 0;
            power.Enabled = exit.Enabled && main.App.Loaded && !main.NeedsSetup;
        };
        icon.ContextMenuStrip = m;
        icon.DoubleClick += (s, e) => window.Open();
        icon.BalloonTipClicked += (s, e) => window.Open();
        window.HiddenByUser += () =>
        {
            if (hinted)
                return;
            hinted = true;
            icon.ShowBalloonTip(4000, "VM Control", T.StillRunning, WF.ToolTipIcon.Info);
        };
    }

    public void Tell(string message, bool good) => icon.ShowBalloonTip(10000, "VM Control", message, good ? WF.ToolTipIcon.Info : WF.ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}
