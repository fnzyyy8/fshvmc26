using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public class ReadResult
{
    /// <summary>File yang sudah diganti di Windows, dengan waktunya di kedua sisi.</summary>
    public Dictionary<string, FileEntry> Done = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
    /// <summary>Tidak akan berhasil walaupun diulang, beserta alasannya.</summary>
    public Dictionary<string, string> Skipped = new Dictionary<string, string>(StringComparer.Ordinal);
    /// <summary>Terkunci, berubah di Windows, atau Git sedang bekerja: diputuskan ulang nanti.</summary>
    public List<string> Later = new List<string>();
}

/// <summary>Menulis file dari VM ke folder proyek di Windows. File yang sedang ada tidak pernah terlihat setengah jadi.</summary>
public class VmReader
{
    const string TempPrefix = ".~vmcontrol-";
    readonly string root;
    readonly Func<bool> gitBusy;

    public VmReader(string root, Func<bool> gitBusy)
    {
        this.root = root;
        this.gitBusy = gitBusy;
    }

    public static bool IsTemp(string name) => name.StartsWith(TempPrefix, StringComparison.Ordinal) && name.EndsWith(".tmp", StringComparison.Ordinal);

    public static double Unix(DateTime utc) => (utc - DateTime.UnixEpoch).TotalSeconds;

    /// <summary>null jika tidak ada.</summary>
    public static FileEntry EntryOf(string path)
    {
        var f = new FileInfo(path);
        return f.Exists ? new FileEntry { Size = f.Length, Mtime = Unix(f.LastWriteTimeUtc) } : null;
    }

    /// <summary>File biasa yang diminta saja.</summary>
    public static async Task Each(Stream tar, ISet<string> wanted, Action<string, TarEntry> onFile)
    {
        using (var reader = new TarReader(tar, true))
            for (TarEntry e; (e = await reader.GetNextEntryAsync()) != null;)
            {
                var name = e.Name.StartsWith("./") ? e.Name.Substring(2) : e.Name;
                if (wanted.Contains(name) && (e.EntryType == TarEntryType.RegularFile || e.EntryType == TarEntryType.V7RegularFile))
                    onFile(name, e);
            }
    }

    /// <param name="expected">File yang boleh ditulis, dan keadaannya di Windows saat keputusan dibuat (null = belum ada).</param>
    /// <param name="before">Dipanggil tepat sebelum file yang ada diganti, untuk mencadangkannya. Jika melempar, filenya tidak diganti.</param>
    public async Task<ReadResult> Read(Stream tar, IReadOnlyDictionary<string, FileEntry> expected, Action<string, string, FileEntry> before, CancellationToken ct = default)
    {
        var res = new ReadResult();
        using (var reader = new TarReader(tar, true))
            for (TarEntry e; (e = await reader.GetNextEntryAsync(false, ct)) != null;)
            {
                var name = e.Name.StartsWith("./") ? e.Name.Substring(2) : e.Name;
                if (!expected.TryGetValue(name, out FileEntry was))
                    continue; // tidak diminta, termasuk path yang keluar dari proyek
                if (e.EntryType != TarEntryType.RegularFile && e.EntryType != TarEntryType.V7RegularFile)
                    res.Skipped[name] = "bukan file biasa";
                else if (WindowsNames.Problem(name) is string problem)
                    res.Skipped[name] = problem;
                else if (WindowsNames.ThroughLink(root, name))
                    res.Skipped[name] = "foldernya adalah tautan di Windows";
                else if (WindowsNames.UnderFile(root, name))
                    res.Skipped[name] = "foldernya di Windows adalah file";
                else
                    await Write(e, name, was, before, res, ct);
            }
        return res;
    }

    async Task Write(TarEntry e, string name, FileEntry was, Action<string, string, FileEntry> before, ReadResult res, CancellationToken ct)
    {
        var target = Path.Combine(root, name.Replace('/', '\\'));
        var vm = new FileEntry { Size = e.Length, Mtime = (e.ModificationTime - DateTimeOffset.UnixEpoch).TotalSeconds };
        if (gitBusy())
        {
            res.Later.Add(name);
            return;
        }
        if (Directory.Exists(target))
        {
            res.Skipped[name] = "di Windows sudah ada folder dengan nama itu";
            return;
        }
        string tmp = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            tmp = Path.Combine(Path.GetDirectoryName(target), TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");
            using (var o = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
                if (e.DataStream != null)
                    await e.DataStream.CopyToAsync(o, ct);
            if (new FileInfo(tmp).Length != e.Length)
                throw new EndOfStreamException("Isi " + name + " dari VM terpotong.");
            try
            {
                File.SetLastWriteTimeUtc(tmp, e.ModificationTime.UtcDateTime);
            }
            catch (ArgumentOutOfRangeException) { } // waktu di luar jangkauan Windows: pakai waktu sekarang
            // Dibaca sebelum diganti: perubahan pengguna sesaat sesudahnya tidak boleh dianggap sudah sinkron.
            var mine = EntryOf(tmp);
            mine.VmMtime = vm.Mtime;
            bool prepared = false;
            for (int attempt = 1; ; attempt++)
            {
                var now = EntryOf(target);
                if ((now == null) != (was == null) || now != null && !SyncPlan.SameLocal(was, now) || gitBusy())
                {
                    res.Later.Add(name);
                    return;
                }
                try
                {
                    if (now != null && !prepared)
                        before(name, target, vm);
                    prepared = true;
                    File.Move(tmp, target, now != null);
                    tmp = null;
                    res.Done[name] = mine;
                    return;
                }
                catch (Exception x) when (attempt < 5 && (x is IOException || x is UnauthorizedAccessException)) { }
                await Task.Delay(150 * attempt, ct);
            }
        }
        catch (EndOfStreamException) { throw; }
        catch (Exception x) when (x is IOException || x is UnauthorizedAccessException)
        {
            res.Later.Add(name); // dikunci editor atau antivirus
        }
        finally
        {
            if (tmp != null)
                try
                {
                    File.Delete(tmp);
                }
                catch (Exception x) when (x is IOException || x is UnauthorizedAccessException) { }
        }
    }
}
