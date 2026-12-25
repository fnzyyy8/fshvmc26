using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VmControl;

/// <summary>Nama file Linux yang tidak bisa disimpan di Windows.</summary>
public static class WindowsNames
{
    static readonly HashSet<string> Reserved = new HashSet<string>(
        new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }.Concat("123456789¹²³".SelectMany(n => new[] { "COM" + n, "LPT" + n })), StringComparer.OrdinalIgnoreCase);

    /// <summary>Alasan path relatif ini tidak boleh ditulis, atau null.</summary>
    public static string Problem(string path)
    {
        foreach (var name in path.Split('/'))
        {
            if (name.Length == 0 || name == "." || name == "..")
                return "path tidak wajar";
            if (name.Equals(".git", StringComparison.OrdinalIgnoreCase))
                return "folder .git tidak diubah";
            if (name.Any(c => c < 32 || c == '\uFFFD' || "<>:\"|?*\\".Contains(c)) || name[^1] == '.' || name[^1] == ' ')
                return "nama tidak sah di Windows";
            if (Reserved.Contains(name.Split('.')[0].TrimEnd()))
                return "nama khusus Windows";
        }
        return null;
    }

    /// <summary>
    /// File dari VM yang di Windows akan menimpa atau tercampur dengan nama yang hanya berbeda huruf besar-kecil,
    /// termasuk pada nama foldernya.
    /// </summary>
    public static HashSet<string> Collisions(IEnumerable<string> local, IEnumerable<string> fromVm)
    {
        var spelling = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in local)
            foreach (var part in Prefixes(f))
                spelling.TryAdd(part, part);
        var bad = new HashSet<string>(StringComparer.Ordinal);
        var incoming = fromVm.OrderBy(f => f, StringComparer.Ordinal).ToList();
        foreach (var f in incoming)
        {
            var parts = Prefixes(f).ToList();
            if (parts.Any(p => spelling.TryGetValue(p, out string known) && known != p))
                bad.Add(f);
            else
                foreach (var p in parts)
                    spelling.TryAdd(p, p);
        }
        return bad;
    }

    static IEnumerable<string> Prefixes(string path)
    {
        for (int i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1))
            yield return path.Substring(0, i);
        yield return path;
    }

    /// <summary>true jika salah satu folder induknya di Windows ternyata file.</summary>
    public static bool UnderFile(string root, string path)
    {
        for (int i = path.IndexOf('/'); i >= 0; i = path.IndexOf('/', i + 1))
            if (File.Exists(Path.Combine(root, path.Substring(0, i).Replace('/', '\\'))))
                return true;
        return false;
    }

    /// <summary>true jika salah satu folder induknya di Windows adalah tautan, sehingga file akan tertulis di luar proyek.</summary>
    public static bool ThroughLink(string root, string path)
    {
        var parts = path.Split('/');
        var dir = root;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            dir = Path.Combine(dir, parts[i]);
            var d = new DirectoryInfo(dir);
            if (!d.Exists)
                return false;
            if ((d.Attributes & FileAttributes.ReparsePoint) != 0)
                return true;
        }
        return false;
    }
}
