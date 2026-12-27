using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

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
    /// <summary>Membedakan masuk Windows dari docker.exe, yang juga membuka aplikasi dengan --tray.</summary>
    public const string LoginArgument = "--login";
    readonly string link;
    public Autostart(string link) { this.link = link; }
    public Autostart() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "VM Control.lnk")) { }

    /// <summary>Program yang dibuka shortcut itu. null jika shortcutnya tidak ada atau tidak terbaca.</summary>
    public string Target
    {
        get
        {
            if (!Enabled)
                return null;
            try
            {
                dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
                string path = sh.CreateShortcut(link).TargetPath;
                return string.IsNullOrEmpty(path) ? null : path;
            }
            catch (COMException) { return null; }
        }
    }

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
            Install();
        }
    }

    /// <summary>Menulis ulang shortcut yang sudah ada: buatan versi lama belum memuat LoginArgument.</summary>
    public void Install()
    {
        dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var l = sh.CreateShortcut(link);
        l.TargetPath = Environment.ProcessPath;
        l.Arguments = "--tray " + LoginArgument;
        l.Save();
    }
}
