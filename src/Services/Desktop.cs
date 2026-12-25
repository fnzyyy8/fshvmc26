using System;
using System.Diagnostics;
using System.IO;

namespace VmControl;

/// <summary>Membuka program lain di Windows.</summary>
public static class Desktop
{
    /// <summary>Tanpa UseShellExecute, .NET mencoba menjalankan alamat sebagai file.</summary>
    public static void OpenUrl(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    public static void OpenFolder(string path) => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    public static void OpenRemoteDesktop() => Process.Start("mstsc.exe", "/v:127.0.0.1:3390");
    public static int MemoryMb => (int)(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 1048576);
}

/// <summary>Shortcut di folder Startup: aplikasi terbuka di system tray saat masuk Windows.</summary>
public class Autostart
{
    readonly string link;
    public Autostart(string link) { this.link = link; }
    public Autostart() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "VM Control.lnk")) { }

    public bool Enabled
    {
        get => File.Exists(link);
        set
        {
            if (value == Enabled)
                return;
            if (!value)
            {
                File.Delete(link);
                return;
            }
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var l = sh.CreateShortcut(link);
            l.TargetPath = Environment.ProcessPath;
            l.Arguments = "--tray";
            l.Save();
        }
    }
}
