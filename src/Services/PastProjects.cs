using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VmControl;

/// <summary>Folder Windows yang pernah didaftarkan. Tanpa ini, mendaftarkannya lagi memakai folder VM baru dan database-nya tampak kosong.</summary>
public static class PastProjects
{
    /// <summary>Setelan proyek dari folder ini, atau null. Folder VM yang sekarang dipakai proyek lain tidak dikembalikan.</summary>
    public static ProjectConfig Of(AppConfig config, string windowsDir)
    {
        bool usable(string vmDir) => ProjectConfig.IsSafeVmDir(vmDir, config.User) && !config.Projects.Any(p => ProjectFinder.Overlaps(p.VmDir, vmDir));
        var known = (config.Removed ?? new()).LastOrDefault(p => Same(p.WindowsDir, windowsDir) && usable(p.VmDir))?.Clone();
        if (known != null)
        {
            known.WindowsDir = windowsDir;
            return known;
        }
        if (config.FilePath == null)
            return null;
        // Setelannya sudah hilang, tetapi catatan sinkronisasinya masih menyebut folder asalnya.
        var prefix = SyncRecord.PathFor("", "/home/" + config.User + "/x");
        prefix = Path.GetFileNameWithoutExtension(prefix)[..^1];
        var folder = Path.Combine(config.DataDir, "sync");
        if (!Directory.Exists(folder))
            return null;
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles(prefix + "*.json").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            var record = SyncRecord.Load(f.FullName);
            var vmDir = "/home/" + config.User + "/" + Path.GetFileNameWithoutExtension(f.Name).Substring(prefix.Length);
            if (!record.IsFrom(windowsDir) || !usable(vmDir))
                continue;
            var p = ProjectConfig.New();
            p.WindowsDir = windowsDir;
            p.VmDir = vmDir;
            p.TwoWay = record.Token.Length > 0;
            return p;
        }
        return null;
    }

    static bool Same(string a, string b) => !string.IsNullOrWhiteSpace(a) && Path.TrimEndingDirectorySeparator(a).Equals(Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
}
