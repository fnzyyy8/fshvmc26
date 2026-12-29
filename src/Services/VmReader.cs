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
    /// <param name="writers">Lebih dari 1: file kecil ditulis bersamaan. Yang lama adalah membuat filenya di Windows, bukan mengirimnya. "before" lalu dipanggil dari beberapa thread.</param>
    /// <param name="before">Dipanggil tepat sebelum file yang ada diganti, untuk mencadangkannya. Jika melempar, filenya tidak diganti.</param>
    public async Task<ReadResult> Read(Stream tar, IReadOnlyDictionary<string, FileEntry> expected, Action<string, string, FileEntry> before, CancellationToken ct = default, int writers = 1)
    {
        var res = new ReadResult();
        var running = new List<Task>();
        using var slots = new SemaphoreSlim(writers);
        try
        {
            await ReadAll();
        }
        finally { await Task.WhenAll(running).ContinueWith(_ => { }, TaskScheduler.Default); } // tidak ada yang menulis lagi setelah ini
        await Task.WhenAll(running);
        return res;

        async Task ReadAll()
        {
            using (var reader = new TarReader(tar, true))
                for (TarEntry e; (e = await reader.GetNextEntryAsync(false, ct)) != null;)
                {
                    var name = e.Name.StartsWith("./") ? e.Name.Substring(2) : e.Name;
                    if (!expected.TryGetValue(name, out FileEntry was))
                        continue; // tidak diminta, termasuk path yang keluar dari proyek
                    if (e.EntryType != TarEntryType.RegularFile && e.EntryType != TarEntryType.V7RegularFile)
                        Say(res, () => res.Skipped[name] = T.NotAFile);
                    else if (WindowsNames.Problem(name) is string problem)
                        Say(res, () => res.Skipped[name] = problem);
                    else if (WindowsNames.ThroughLink(root, name))
                        Say(res, () => res.Skipped[name] = T.ParentLinkInWindows);
                    else if (WindowsNames.UnderFile(root, name))
                        Say(res, () => res.Skipped[name] = T.ParentFileInWindows);
                    else if (writers == 1 || e.Length > Small)
                        await Write(e.DataStream, e.Length, e.ModificationTime, name, was, before, res, ct);
                    else
                    {
                        // Isi tar hanya bisa dibaca berurutan, jadi disimpan dulu di memori.
                        var data = new MemoryStream((int)e.Length);
                        if (e.DataStream != null)
                            await e.DataStream.CopyToAsync(data, ct);
                        data.Position = 0;
                        var (length, time) = (e.Length, e.ModificationTime);
                        await slots.WaitAsync(ct);
                        running.RemoveAll(t => t.IsCompletedSuccessfully);
                        running.Add(Task.Run(async () =>
                        {
                            try
                            {
                                if (was == null)
                                    WriteNew(data, time, name, res);
                                else
                                    await Write(data, length, time, name, was, before, res, ct);
                            }
                            finally { slots.Release(); }
                        }));
                    }
                }
        }
    }

    const int Small = 4 << 20;

    static void Say(ReadResult res, Action note) { lock (res) note(); }

    /// <summary>
    /// File baru langsung ditulis di tempatnya: mengganti nama membuat antivirus memeriksanya dua kali, dan salinan pertama berisi puluhan ribu file.
    /// Yang terputus di tengah jalan waktunya berbeda dari di VM, jadi disalin ulang.
    /// </summary>
    void WriteNew(MemoryStream data, DateTimeOffset time, string name, ReadResult res)
    {
        var target = Path.Combine(root, name.Replace('/', '\\'));
        if (Directory.Exists(target))
        {
            Say(res, () => res.Skipped[name] = T.FolderInTheWay);
            return;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            FileEntry mine;
            using (var o = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.Read, 0))
            {
                o.Write(data.GetBuffer(), 0, (int)data.Length);
                try
                {
                    File.SetLastWriteTimeUtc(o.SafeFileHandle, time.UtcDateTime);
                }
                catch (ArgumentOutOfRangeException) { } // waktu di luar jangkauan Windows: pakai waktu sekarang
                mine = new FileEntry { Size = data.Length, Mtime = Unix(File.GetLastWriteTimeUtc(o.SafeFileHandle)), VmMtime = (time - DateTimeOffset.UnixEpoch).TotalSeconds };
            }
            Say(res, () => res.Done[name] = mine);
        }
        catch (Exception x) when (x is IOException || x is UnauthorizedAccessException)
        {
            Say(res, () => res.Later.Add(name));
        }
    }

    async Task Write(Stream data, long length, DateTimeOffset time, string name, FileEntry was, Action<string, string, FileEntry> before, ReadResult res, CancellationToken ct)
    {
        var target = Path.Combine(root, name.Replace('/', '\\'));
        var vm = new FileEntry { Size = length, Mtime = (time - DateTimeOffset.UnixEpoch).TotalSeconds };
        if (gitBusy())
        {
            Say(res, () => res.Later.Add(name));
            return;
        }
        if (Directory.Exists(target))
        {
            Say(res, () => res.Skipped[name] = T.FolderInTheWay);
            return;
        }
        string tmp = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            tmp = Path.Combine(Path.GetDirectoryName(target), TempPrefix + Guid.NewGuid().ToString("N") + ".tmp");
            using (var o = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
                if (data != null)
                    await data.CopyToAsync(o, ct);
            if (new FileInfo(tmp).Length != length)
                throw new EndOfStreamException(T.ContentCut(name));
            try
            {
                File.SetLastWriteTimeUtc(tmp, time.UtcDateTime);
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
                    Say(res, () => res.Later.Add(name));
                    return;
                }
                try
                {
                    if (now != null && !prepared)
                        before(name, target, vm);
                    prepared = true;
                    File.Move(tmp, target, now != null);
                    tmp = null;
                    Say(res, () => res.Done[name] = mine);
                    return;
                }
                catch (Exception x) when (attempt < 5 && (x is IOException || x is UnauthorizedAccessException)) { }
                await Task.Delay(150 * attempt, ct);
            }
        }
        catch (EndOfStreamException) { throw; }
        catch (Exception x) when (x is IOException || x is UnauthorizedAccessException)
        {
            Say(res, () => res.Later.Add(name)); // dikunci editor atau antivirus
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
