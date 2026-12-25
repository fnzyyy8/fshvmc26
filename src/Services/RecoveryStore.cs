using System;
using System.Globalization;
using System.IO;
using System.Linq;

namespace VmControl;

/// <summary>Cadangan versi file yang akan ditimpa atau dihapus oleh sinkronisasi. Disimpan 14 hari.</summary>
public class RecoveryStore
{
    const string Stamp = "yyyy-MM-dd HH.mm.ss";
    const int KeepDays = 14;
    readonly string root;

    public RecoveryStore(string dataDir) { root = Path.Combine(dataDir, "pulih"); }

    public string FolderOf(ProjectConfig p)
    {
        var name = string.Concat(p.Name.Select(c => c < 32 || "<>:\"/|?*\\".Contains(c) ? '_' : c)).TrimEnd('.', ' ');
        return Path.Combine(root, WindowsNames.Problem(name) == null ? name : "_" + name);
    }

    /// <summary>Melempar jika gagal. Pemanggil tidak boleh mengubah file aslinya sebelum ini berhasil.</summary>
    public string Save(ProjectConfig p, string relativePath, string sourceFile, string reason)
    {
        using (var f = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            return Save(p, relativePath, f, File.GetLastWriteTimeUtc(sourceFile), reason);
    }

    public string Save(ProjectConfig p, string relativePath, Stream content, DateTime modified, string reason)
    {
        if (WindowsNames.Problem(relativePath) is string problem)
            throw new IOException(relativePath + ": " + problem);
        // "a" dan "a/x" bisa dicadangkan pada detik yang sama, tetapi tidak muat di satu folder.
        var time = DateTime.Now;
        string wanted;
        do
        {
            var folder = Path.Combine(FolderOf(p), time.ToString(Stamp, CultureInfo.InvariantCulture));
            time = time.AddSeconds(1);
            wanted = Path.Combine(folder, relativePath.Replace('/', '\\'));
            if (WindowsNames.UnderFile(folder, relativePath))
                wanted = null;
        } while (wanted == null || Directory.Exists(wanted));
        Directory.CreateDirectory(Path.GetDirectoryName(wanted));
        FileStream o = null;
        for (int n = 1; o == null; n++)
            try
            {
                var path = n == 1 ? wanted : Path.Combine(Path.GetDirectoryName(wanted), Path.GetFileNameWithoutExtension(wanted) + " (" + n + ")" + Path.GetExtension(wanted));
                o = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            }
            catch (IOException) when (n < 100 && Directory.Exists(Path.GetDirectoryName(wanted))) { }
        using (o)
        {
            content.CopyTo(o);
            o.Flush(true);
        }
        File.SetLastWriteTimeUtc(o.Name, modified);
        File.AppendAllText(Path.Combine(FolderOf(p), "catatan.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + relativePath + "  " + reason + "\r\n");
        return o.Name;
    }

    /// <summary>Hanya folder waktu buatan Save yang lebih tua dari 14 hari.</summary>
    public void Clean(DateTime now)
    {
        if (!Directory.Exists(root))
            return;
        foreach (var project in new DirectoryInfo(root).EnumerateDirectories())
            foreach (var d in project.EnumerateDirectories())
                if (DateTime.TryParseExact(d.Name, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime t) && now - t > TimeSpan.FromDays(KeepDays))
                    try
                    {
                        d.Delete(true);
                    }
                    catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // dicoba lagi lain kali
    }
}
