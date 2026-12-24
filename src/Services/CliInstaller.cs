using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace VmControl;

/// <summary>Menaruh docker.exe di folder pengguna dan mendaftarkannya di PATH akun ini. Tidak memerlukan admin.</summary>
public class CliInstaller
{
    readonly string binDir;
    readonly RegistryKey environment;
    readonly Func<Stream> openExe;

    public CliInstaller(string binDir, RegistryKey environmentKey, Func<Stream> openExe)
    {
        this.binDir = binDir;
        environment = environmentKey;
        this.openExe = openExe;
    }

    public CliInstaller(string dataDir) : this(Path.Combine(dataDir, "bin"), Registry.CurrentUser.CreateSubKey("Environment"),
        () => Assembly.GetExecutingAssembly().GetManifestResourceStream("docker.exe"))
    { }

    string UserPath => environment.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";

    public bool Enabled
    {
        get => UserPath.Split(';').Any(IsOurs);
        set
        {
            if (value)
                Write();
            if (value == Enabled)
                return;
            // Didahulukan, supaya melepasnya mengembalikan PATH persis seperti semula.
            var path = value ? string.Join(";", new[] { binDir, UserPath }.Where(x => x.Length > 0)) : string.Join(";", UserPath.Split(';').Where(x => !IsOurs(x)));
            var kind = environment.GetValueNames().Contains("Path", StringComparer.OrdinalIgnoreCase) ? environment.GetValueKind("Path") : RegistryValueKind.ExpandString;
            // Langsung ke registry: Environment.SetEnvironmentVariable bisa mengubah %USERPROFILE% menjadi path biasa.
            if (path.Length > 0)
                environment.SetValue("Path", path, kind);
            else
                environment.DeleteValue("Path", false);
            _ = Task.Run(Announce);
        }
    }

    bool IsOurs(string folder) => Same(folder, binDir);

    static bool Same(string a, string b) => Clean(a).Equals(Clean(b), StringComparison.OrdinalIgnoreCase);
    static string Clean(string folder) => Environment.ExpandEnvironmentVariables(folder.Trim().Trim('"')).TrimEnd('\\');

    /// <summary>Memperbarui docker.exe setelah aplikasinya diperbarui atau dipindah.</summary>
    public void Update()
    {
        if (Enabled)
            Write();
    }

    void Write()
    {
        Directory.CreateDirectory(binDir);
        foreach (var old in Directory.GetFiles(binDir, "docker.old*.exe"))
            try
            {
                File.Delete(old);
            }
            catch (UnauthorizedAccessException) { } // masih berjalan; dicoba lagi pada pembaruan berikutnya
            catch (IOException) { }

        byte[] content;
        using (var s = openExe() ?? throw new InvalidOperationException("Aplikasi ini dibangun tanpa docker.exe. Bangun ulang dengan .\\build.ps1."))
        using (var m = new MemoryStream())
        {
            s.CopyTo(m);
            content = m.ToArray();
        }
        var exe = Path.Combine(binDir, "docker.exe");
        if (!File.Exists(exe) || !File.ReadAllBytes(exe).AsSpan().SequenceEqual(content))
        {
            var fresh = Path.Combine(binDir, "docker.baru.exe");
            File.WriteAllBytes(fresh, content);
            // Program yang sedang berjalan tidak bisa ditimpa, tetapi bisa diganti namanya.
            if (File.Exists(exe))
            {
                var old = Path.Combine(binDir, "docker.old.exe");
                File.Move(exe, File.Exists(old) ? Path.Combine(binDir, "docker.old-" + Guid.NewGuid().ToString("N") + ".exe") : old);
            }
            File.Move(fresh, exe);
        }
        File.WriteAllText(Path.Combine(binDir, "app.path"), Environment.ProcessPath);
    }

    /// <summary>Memberi tahu Explorer, supaya terminal yang dibuka berikutnya memakai PATH baru.</summary>
    static unsafe void Announce()
    {
        fixed (char* name = "Environment")
            PInvoke.SendMessageTimeout(HWND.HWND_BROADCAST, PInvoke.WM_SETTINGCHANGE, default, new LPARAM((nint)name), SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, 2000, null);
    }

    /// <summary>docker milik program lain yang akan dijalankan Windows lebih dulu. null jika tidak ada.</summary>
    public static string OtherDocker(string machinePath, string userPath, string binDir)
    {
        // Windows mencari di PATH sistem dulu, baru PATH pengguna.
        var folders = (machinePath ?? "").Split(';').Concat((userPath ?? "").Split(';')).Where(f => f.Trim().Length > 0).TakeWhile(f => !Same(f, binDir));
        return folders.SelectMany(f => new[] { ".com", ".exe", ".bat", ".cmd" }.Select(x => Path.Combine(Clean(f) + "\\", "docker" + x))).FirstOrDefault(File.Exists);
    }

    public string FindOther() => OtherDocker(Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine), UserPath, binDir);
}
