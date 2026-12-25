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
        icon.Text = "VM Control";
        icon.Visible = true;
        var m = new WF.ContextMenuStrip();
        var open = m.Items.Add("", null, (s, e) => window.Open());
        var start = m.Items.Add("", null, (s, e) => main.StartCommand.Execute(null));
        var stop = m.Items.Add("", null, (s, e) => { window.Open(); main.StopCommand.Execute(null); });
        var exit = m.Items.Add("", null, (s, e) => quit());
        // Ditulis tiap kali dibuka, jadi selalu memakai bahasa yang dipilih.
        m.Opening += (s, e) =>
        {
            open.Text = T.OpenVmControl;
            start.Text = T.Start;
            stop.Text = T.Stop;
            exit.Text = T.QuitKeepVm;
            foreach (var i in new[] { start, stop, exit })
                i.Enabled = !main.App.IsBusy && window.OwnedWindows.Count == 0;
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

    public void Warn(string message) => icon.ShowBalloonTip(10000, "VM Control", message, WF.ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}
