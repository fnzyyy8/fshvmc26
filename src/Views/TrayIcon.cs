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
        m.Items.Add("Buka VM Control", null, (s, e) => window.Open());
        var locked = new[] {
            m.Items.Add("Start", null, (s, e) => main.StartCommand.Execute(null)),
            m.Items.Add("Stop", null, (s, e) => { window.Open(); main.StopCommand.Execute(null); }),
            m.Items.Add("Keluar (VM tetap berjalan)", null, (s, e) => quit()) };
        m.Opening += (s, e) => { foreach (var i in locked) i.Enabled = !main.App.IsBusy && window.OwnedWindows.Count == 0; };
        icon.ContextMenuStrip = m;
        icon.DoubleClick += (s, e) => window.Open();
        icon.BalloonTipClicked += (s, e) => window.Open();
        window.HiddenByUser += () =>
        {
            if (hinted)
                return;
            hinted = true;
            icon.ShowBalloonTip(4000, "VM Control", "Masih berjalan di sini dan terus memantau VM.", WF.ToolTipIcon.Info);
        };
    }

    public void Warn(string message) => icon.ShowBalloonTip(10000, "VM Control", message, WF.ToolTipIcon.Warning);

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
    }
}
