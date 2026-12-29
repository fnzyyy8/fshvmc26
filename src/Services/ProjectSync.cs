using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public class FileEntry
{
    public long Size; public double Mtime;
    /// <summary>Waktu file ini di VM. Hanya di catatan sinkronisasi dua arah; 0 jika tidak diketahui.</summary>
    public double VmMtime;
}

public class SyncResult
{
    public int Sent; public List<string> Conflicts = new List<string>();
    /// <summary>File terkunci yang tidak bisa dibaca.</summary>
    public List<string> Missed = new List<string>();
    /// <summary>Dihapus di Windows, tetapi dibiarkan di VM karena sudah diubah di sana.</summary>
    public List<string> Kept = new List<string>();
    public List<string> CrlfScripts = new List<string>();
    public int Deleted;

    // Hanya sinkronisasi dua arah:
    /// <summary>File yang diambil dari VM.</summary>
    public List<string> Pulled = new List<string>();
    /// <summary>Dihapus di VM, jadi versi Windows dipindahkan ke folder cadangan.</summary>
    public List<string> Recovered = new List<string>();
    /// <summary>Berubah di dua sisi. Satu versi dipakai, yang lain ada di folder cadangan.</summary>
    public List<string> TwoVersions = new List<string>();
    /// <summary>Tidak bisa disamakan, beserta alasannya.</summary>
    public Dictionary<string, string> Skipped = new Dictionary<string, string>(StringComparer.Ordinal);
    /// <summary>Dihapus di VM dalam jumlah besar, menunggu jawaban pengguna.</summary>
    public List<string> Waiting = new List<string>();
}

/// <summary>Menyamakan satu proyek antara Windows dan VM. Tanpa TwoWay, arahnya hanya Windows ke VM.</summary>
public partial class ProjectSync : IDisposable
{
    readonly SshClient client;
    public readonly ProjectConfig P;
    readonly Action<string> log;
    readonly List<string> exclude, firstOnly;
    readonly List<PackageRule> rules;
    /// <summary>Folder paket yang pernah terlihat di salah satu sisi. Tidak pernah dikeluarkan lagi, supaya isinya tidak tiba-tiba dianggap dihapus.</summary>
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> packages = new(StringComparer.Ordinal);
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
    FileSystemWatcher watcher;
    readonly SyncRecord record;
    volatile GitIgnore git;
    volatile bool needFull, disposed;
    /// <summary>Disusun saat dibaca, supaya mengikuti bahasa.</summary>
    public string State => state();
    volatile Func<string> state = () => T.NotSyncedYet;

    void Done(int newer = 0)
    {
        var time = DateTime.Now.ToString("HH:mm:ss");
        state = () => newer > 0 ? T.SyncedNewer(time, newer) : T.Synced(time);
    }

    public bool Watching => watcher != null;

    /// <summary>Folder di VM sudah dipastikan boleh dipakai. Dipanggil dari thread lain.</summary>
    public Action Claimed = () => { };
    readonly IVmFiles vm;

    /// <param name="vm">Hanya diisi oleh tes.</param>
    public ProjectSync(SshClient client, ProjectConfig p, Action<string> log, IVmFiles vm = null)
    {
        this.vm = vm ?? new VmFiles(client, p);
        this.client = client;
        P = p;
        this.log = log;
        exclude = ProjectConfig.Split(p.Exclude);
        firstOnly = ProjectConfig.Split(p.FirstCopyOnly);
        rules = exclude.Select(PackageRule.Of).Where(r => r != null).ToList();
        store = new RecoveryStore(client.DataDir);
        if (vm == null)
            StartWatcher = (prune, changed, ready) => new VmWatcher(client, p.VmDir, prune, changed, ready);
        if (p.UseGitIgnore || p.TwoWay)
            record = SyncRecord.Load(SyncRecord.PathFor(client.DataDir, p.VmDir));
    }

    string Src => P.WindowsDir.TrimEnd('\\', '/');

    public static bool Matches(string rel, List<string> patterns)
    {
        var seg = rel.Split('/');
        foreach (var raw in patterns)
        {
            var pat = raw.Replace('\\', '/').TrimEnd('/');
            if (pat.StartsWith("/"))
            {
                pat = pat.Substring(1);
                if (rel.Equals(pat, StringComparison.OrdinalIgnoreCase) || rel.StartsWith(pat + "/", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            else if (seg.Any(s => s.Equals(pat, StringComparison.OrdinalIgnoreCase)))
                return true;
        }
        return false;
    }

    /// <summary>Folder paket yang memuat path ini, atau path itu sendiri. Yang baru terlihat di Windows ikut dicatat.</summary>
    bool InPackages(string rel)
    {
        if (rules.Count == 0)
            return false;
        for (int end = rel.IndexOf('/'); ; end = rel.IndexOf('/', end + 1))
        {
            var folder = end < 0 ? rel : rel.Substring(0, end);
            if (packages.ContainsKey(folder))
                return true;
            if (IsPackage(Src, folder, rules))
            {
                packages[folder] = true;
                return true;
            }
            if (end < 0)
                return false;
        }
    }

    static bool IsPackage(string root, string rel, List<PackageRule> rules)
    {
        var name = rel.Substring(rel.LastIndexOf('/') + 1);
        return rules.Any(r => r.Name == name && File.Exists(Path.Combine(root, Parent(rel).Replace('/', '\\'), r.File)));
    }

    static double Unix(DateTime utc) => (utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;

    void ListDir(string relDir, List<string> skip, Dictionary<string, FileEntry> into, HashSet<string> folders = null)
    {
        var d = new DirectoryInfo(relDir.Length == 0 ? Src : Path.Combine(Src, relDir.Replace('/', '\\')));
        foreach (var e in d.EnumerateFileSystemInfos())
        {
            var rel = relDir.Length == 0 ? e.Name : relDir + "/" + e.Name;
            if ((e.Attributes & FileAttributes.ReparsePoint) != 0 || VmReader.IsTemp(e.Name) || Matches(rel, skip))
                continue;
            var f = e as FileInfo;
            if (f == null && InPackages(rel))
                continue;
            if (f == null && git != null && git.SkipsFolder(rel))
                continue;
            if (f != null)
                into[rel] = new FileEntry { Size = f.Length, Mtime = Unix(f.LastWriteTimeUtc) };
            else
            {
                folders?.Add(rel);
                ListDir(rel, skip, into, folders);
            }
        }
    }

    /// <summary>Hanya mengirim yang baru atau lebih baru di Windows. File yang lebih baru di VM tidak ditimpa, kecuali force.</summary>
    public async Task<SyncResult> Full(bool force)
    {
        Guard();
        if (P.TwoWay)
            return await Both(null, force);
        await gate.WaitAsync();
        try
        {
            state = () => T.Comparing;
            needFull = false;
            await Claim(force);
            LoadRules();
            Func<string, string> named = x => x.StartsWith("/") ? "-path " + Shell.Quote("." + x.TrimEnd('/')) : "-name " + Shell.Quote(x);
            var prune = string.Join(" -o ", exclude.Select(named).Concat(git == null ? new string[0] : git.LiteralFolders.Select(x => "-type d " + named(x))));
            var find = "cd " + Shell.Quote(P.VmDir) + " 2>/dev/null || { echo '@@NODIR'; exit 0; }\n" +
                "find . " + (prune.Length > 0 ? "\\( " + prune + " \\) -prune -o " : "") + "-type f -printf '%P\\t%s\\t%T@\\n' 2>/dev/null\necho '@@END'";
            var r = await client.Run(find, 180);
            bool noDir = r.Out.StartsWith("@@NODIR");
            if (!noDir && !r.Out.Contains("@@END"))
                throw client.Failure(T.ReadFolderFailed, r);
            var remote = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
            foreach (var line in r.Out.Split('\n'))
            {
                var f = line.Split('\t');
                if (f.Length != 3)
                    continue;
                remote[f[0]] = new FileEntry { Size = long.Parse(f[1], CultureInfo.InvariantCulture), Mtime = double.Parse(f[2], CultureInfo.InvariantCulture) };
            }
            var local = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
            var skip = remote.Count == 0 ? exclude : exclude.Concat(firstOnly).ToList();
            await Task.Run(() => ListDir("", skip, local));

            var res = new SyncResult();
            var send = Plan(local, remote, force, out List<string> newer);
            if (record != null)
            {
                if (noDir || !record.Source.Equals(Src, StringComparison.OrdinalIgnoreCase))
                    record.Files.Clear();
                record.Source = Src;
                // Versi VM masih sama dengan yang terakhir dikirim, jadi perubahan di Windows aman dikirim berapa pun selisih jamnya.
                var changed = local.Where(l => record.Files.TryGetValue(l.Key, out FileEntry was) && remote.TryGetValue(l.Key, out FileEntry vm) && SyncRecord.Same(was, vm)
                    && (was.Size != l.Value.Size || Math.Abs(was.Mtime - l.Value.Mtime) > 0.001)).Select(l => l.Key).ToHashSet();
                newer.RemoveAll(changed.Contains);
                send = send.Union(changed).ToList();
                var gone = record.Deleted(local, remote, f => Skipped(f, skip), out List<string> kept);
                res.Deleted = await Delete(gone, local);
                res.Kept = kept;
                if (kept.Count > 0)
                    log(P.Name + ": " + T.KeptInVm(kept.Count, string.Join(", ", kept.Take(5))) + ".");
            }
            if (newer.Count > 0)
                res.Conflicts = await ReallyDifferent(newer);
            await Send(send, res);
            res.Sent = send.Count - res.Missed.Count;
            if (record != null)
                Remember(local, remote, send, res, newer);
            Done(res.Conflicts.Count);
            return res;
        }
        catch
        {
            needFull = true;
            state = () => T.SyncFail;
            throw;
        }
        finally { gate.Release(); }
    }

    public static List<string> Plan(Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, bool force, out List<string> newer)
    {
        var send = new List<string>();
        newer = new List<string>();
        foreach (var l in local)
        {
            if (!remote.TryGetValue(l.Key, out FileEntry v))
            {
                send.Add(l.Key);
                continue;
            }
            double diff = l.Value.Mtime - v.Mtime;
            if (Math.Abs(diff) <= 2 && v.Size == l.Value.Size)
                continue;
            if (diff >= -2 || force)
                send.Add(l.Key);
            else
                newer.Add(l.Key);
        }
        return send;
    }

    async Task<List<string>> ReallyDifferent(List<string> files)
    {
        var hashes = new Dictionary<string, string>();
        foreach (var chunk in Chunks(files, 8000))
        {
            var r = await client.Run("cd " + Shell.Quote(P.VmDir) + " && for f in " + string.Join(" ", chunk.Select(Shell.Quote)) +
                "; do printf '%s\\t%s\\n' \"$(sha256sum < \"$f\" | cut -c1-64)\" \"$f\"; done", 180);
            foreach (var line in r.Out.Split('\n'))
            {
                var i = line.IndexOf('\t');
                if (i == 64)
                    hashes[line.Substring(65)] = line.Substring(0, 64);
            }
        }
        return await Task.Run(() => files.Where(f =>
        {
            return !hashes.TryGetValue(f, out string h) || h != Sha(Path.Combine(Src, f.Replace('/', '\\')));
        }).ToList());
    }

    static string Sha(string path)
    {
        using (var s = System.Security.Cryptography.SHA256.Create())
        using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
    }

    internal static IEnumerable<List<string>> Chunks(IEnumerable<string> items, int maxChars)
    {
        var cur = new List<string>();
        int n = 0;
        foreach (var i in items)
        {
            int len = Encoding.UTF8.GetByteCount(i) + 4;
            if (cur.Count > 0 && n + len > maxChars)
            {
                yield return cur;
                cur = new List<string>();
                n = 0;
            }
            cur.Add(i);
            n += len;
        }
        if (cur.Count > 0)
            yield return cur;
    }

    async Task Send(List<string> files, SyncResult res)
    {
        if (files.Count == 0)
            return;
        state = () => T.SendingFiles(files.Count);
        List<string> missed = null;
        for (int attempt = 1; missed == null; attempt++)
        {
            res.CrlfScripts.Clear();
            missed = await Task.Run(() => Pipe(files, attempt == 4, res.CrlfScripts));
            if (missed == null)
                await Task.Delay(500 * attempt);
        }
        missed.RemoveAll(m => !File.Exists(Path.Combine(Src, m.Replace('/', '\\')))); // terhapus di tengah pengiriman
        if (missed.Count == 0)
            return;
        res.Missed = missed;
        // File terkunci sesaat (editor, antivirus): coba lagi lewat antrean.
        lock (pending)
            foreach (var m in missed)
                pending[m] = DateTime.UtcNow.AddSeconds(5);
        log(P.Name + ": " + T.UnreadYet(missed.Count, string.Join(", ", missed.Take(3))) + ".");
    }

    /// <summary>null jika koneksi ditolak sebelum login dan boleh diulang.</summary>
    List<string> Pipe(List<string> files, bool last, List<string> crlf)
    {
        var missed = new List<string>();
        var remote = SshClient.RemoteCommand("mkdir -p " + Shell.Quote(P.VmDir) + " && tar --warning=no-timestamp -xf - -C " + Shell.Quote(P.VmDir), false);
        using (var ssh = Process.Start(ProcessRunner.Hidden(SshClient.SshExe, client.Options(true) + " " + client.Target + " " + remote)))
        using (var limit = new Timer(_ => ProcessRunner.TryKill(ssh), null, 1800000, Timeout.Infinite))
        {
            var err = ssh.StandardError.ReadToEndAsync();
            var output = ssh.StandardOutput.ReadToEndAsync();
            bool broken = false;
            try
            {
                var tar = new TarWriter(ssh.StandardInput.BaseStream);
                foreach (var f in files)
                    if (!tar.Add(f, Path.Combine(Src, f.Replace('/', '\\'))))
                        missed.Add(f);
                tar.Finish();
                crlf.AddRange(tar.CrlfScripts);
                ssh.StandardInput.Close();
            }
            catch (IOException)
            {
                broken = true;
                if (!ssh.WaitForExit(3000))
                    ProcessRunner.TryKill(ssh);
            }
            ssh.WaitForExit();
            if (!last && SshClient.Refused(ssh.ExitCode, err.Result))
                return null;
            if (broken || ssh.ExitCode != 0)
                throw client.Failure(T.CopyFailed, ssh.ExitCode, err.Result + output.Result);
        }
        return missed;
    }

    void Guard()
    {
        if (!ProjectConfig.IsSafeVmDir(P.VmDir, client.User))
            throw new Exception(T.UnsafeVmFolder(P.VmDir));
        if (!Directory.Exists(Src))
            throw new DirectoryNotFoundException(T.WindowsFolderMissing(Src));
    }

    /// <summary>Folder VM yang belum pernah dipakai proyek ini hanya dipakai jika kosong, atau setelah pengguna menekan Timpa VM.</summary>
    async Task Claim(bool force)
    {
        if (!P.NewVmDir)
            return;
        if (!force && !SyncRecord.Load(SyncRecord.PathFor(client.DataDir, P.VmDir)).IsFrom(Src) && await vm.HasFiles())
            throw new InvalidOperationException(T.VmFolderUsed(P.VmDir));
        P.NewVmDir = false;
        Claimed();
    }

    void LoadRules() => git = P.UseGitIgnore ? GitIgnore.Load(Src) : null;

    static string Parent(string rel)
    {
        int i = rel.LastIndexOf('/');
        return i < 0 ? "" : rel.Substring(0, i);
    }

    bool Skipped(string file, List<string> patterns) => Matches(file, patterns) || InPackages(file) || git != null && git.SkipsFolder(Parent(file));

    /// <summary>Hanya file yang benar-benar sudah tidak ada di Windows. Folder yang menjadi kosong ikut dihapus.</summary>
    async Task<int> Delete(List<string> files, Dictionary<string, FileEntry> local)
    {
        // Nama yang hanya berganti huruf besar-kecil masih "ada" bagi Windows, tetapi file lamanya di Linux harus dihapus.
        var names = new HashSet<string>(local.Keys, StringComparer.OrdinalIgnoreCase);
        files = files.Where(f => names.Contains(f) || !File.Exists(Path.Combine(Src, f.Replace('/', '\\')))).ToList();
        if (files.Count == 0 || !Directory.Exists(Src))
            return 0;
        foreach (var c in Chunks(files, 8000))
        {
            var r = await client.Run("cd " + Shell.Quote(P.VmDir) + " && rm -f -- " + string.Join(" ", c.Select(x => Shell.Quote("./" + x))), 60);
            if (!r.Ok)
                throw client.Failure(T.DeleteFailed, r);
        }
        var folders = new HashSet<string>();
        foreach (var f in files)
            for (var d = Parent(f); d.Length > 0 && !Directory.Exists(Path.Combine(Src, d.Replace('/', '\\'))); d = Parent(d))
                folders.Add(d);
        foreach (var c in Chunks(folders.OrderByDescending(d => d.Count(x => x == '/')), 8000))
            await client.Run("cd " + Shell.Quote(P.VmDir) + " && rmdir -- " + string.Join(" ", c.Select(x => Shell.Quote("./" + x))) + " 2>/dev/null", 60);
        return files.Count;
    }

    /// <summary>Mencatat semua yang sekarang pasti sama. File yang dibiarkan di VM keluar dari catatan, jadi cukup diberitahukan sekali.</summary>
    void Remember(Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, List<string> sent, SyncResult res, List<string> newer)
    {
        var pushed = sent.ToHashSet();
        var unsure = res.Missed.Concat(res.Conflicts).ToHashSet();
        var sameContent = newer.ToHashSet();
        foreach (var l in local)
            if (!unsure.Contains(l.Key))
                record.Files[l.Key] = sameContent.Contains(l.Key) && !pushed.Contains(l.Key) ? remote[l.Key] : l.Value;
        foreach (var f in record.Files.Keys.Where(f => !local.ContainsKey(f)).ToList())
            record.Files.Remove(f);
        record.Save(true);
    }

    /// <summary>Path index.lock selama Git mengubah folder kerja, selain itu null.</summary>
    public static string GitLock(string root)
    {
        var git = Path.Combine(root, ".git");
        if (File.Exists(git))
        {
            // Worktree dan submodule: isinya "gitdir: path".
            var line = File.ReadAllText(git).Trim();
            if (!line.StartsWith("gitdir:"))
                return null;
            git = Path.GetFullPath(Path.Combine(root, line.Substring(7).Trim()));
        }
        var file = Path.Combine(git, "index.lock");
        return File.Exists(file) ? file : null;
    }

    /// <summary>Setelah ini isi VM sama dengan Windows, atau perbedaannya disebutkan di hasilnya.</summary>
    public async Task<SyncResult> Flush(CancellationToken ct = default)
    {
        Guard();
        var limit = DateTime.UtcNow.AddSeconds(60);
        for (string file; (file = GitLock(Src)) != null; await Task.Delay(200, ct))
            if (DateTime.UtcNow > limit)
                throw new Exception(T.GitBusy(file));
        List<string> due;
        lock (pending)
        {
            due = pending.Keys.ToList();
            pending.Clear();
            fromVm.Clear();
        }
        if (P.TwoWay)
            return await Both(null, false); // jika gagal, needFull tetap menyala
        var first = new SyncResult();
        try
        {
            if (due.Count > 0)
                first = await Apply(due);
            var r = await Full(false);
            r.Sent += first.Sent;
            r.Missed = r.Missed.Union(first.Missed).ToList();
            r.CrlfScripts = r.CrlfScripts.Union(first.CrlfScripts).ToList();
            return r;
        }
        catch
        {
            lock (pending)
                foreach (var d in due)
                    pending.TryAdd(d, DateTime.UtcNow);
            throw;
        }
    }

    /// <summary>Ukuran salinan pertama.</summary>
    public (int Files, long Bytes) Measure()
    {
        Guard();
        LoadRules();
        var local = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        ListDir("", exclude, local);
        return (local.Count, local.Values.Sum(f => f.Size));
    }

    /// <summary>Folder yang ada di Windows tetapi dilewati karena .gitignore.</summary>
    public List<string> SkippedFolders()
    {
        LoadRules();
        return git == null ? new List<string>() : git.LiteralFolders.Where(f => f[0] == '/').Select(f => f.Substring(1))
            .Where(f => Directory.Exists(Path.Combine(Src, f.Replace('/', '\\')))).ToList();
    }

    // ---------- pantau perubahan ----------

    public void Watch()
    {
        if (watcher != null)
            return;
        Guard();
        needFull = true;
        var w = new FileSystemWatcher(Src)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = 65536,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
        };
        w.Changed += (s, e) => Queue(e.FullPath);
        w.Created += (s, e) => Queue(e.FullPath);
        w.Deleted += (s, e) => Queue(e.FullPath);
        w.Renamed += (s, e) => { Queue(e.OldFullPath); Queue(e.FullPath); };
        w.Error += (s, e) => needFull = true; // antrean penuh: bandingkan semuanya
        w.EnableRaisingEvents = true;
        watcher = w;
    }

    void Queue(string full)
    {
        if (full.Length <= Src.Length + 1)
            return;
        var rel = full.Substring(Src.Length + 1).Replace('\\', '/');
        if (Matches(rel, exclude) || Matches(rel, firstOnly) || InPackages(rel))
            return;
        var g = git;
        if (g != null && g.SkipsFolder(Parent(rel)))
            return;
        // Penghapusan memakai catatan: rm -rf satu folder bisa ikut menghapus dependensi yang hanya ada di VM.
        if (P.TwoWay)
        {
            if (rel == ".gitignore" || rel.EndsWith("/.gitignore"))
                needFull = true;
            if (VmReader.IsTemp(Path.GetFileName(full)))
                return;
        }
        else if (record != null && (rel == ".gitignore" || rel.EndsWith("/.gitignore") || !File.Exists(full)))
        {
            if (!Directory.Exists(full))
                needFull = true;
            else if (g != null && g.SkipsFolder(rel))
                return;
        }
        lock (pending)
            pending[rel] = DateTime.UtcNow;
    }

    /// <summary>Dipanggil berkala saat VM siap. Yang gagal tetap di antrean.</summary>
    public async Task Pump()
    {
        if (disposed || watcher == null)
            return;
        if (GitLock(Src) != null)
        {
            state = () => T.WaitingForGit;
            return;
        }
        if (P.TwoWay)
        {
            await PumpBoth();
            return;
        }
        List<string> due;
        lock (pending)
        {
            var limit = DateTime.UtcNow.AddMilliseconds(-600);
            due = pending.Where(x => x.Value < limit).Select(x => x.Key).ToList();
            foreach (var d in due)
                pending.Remove(d);
        }
        try
        {
            if (due.Count > 0)
                await Apply(due);
            if (needFull)
            {
                var r = await Full(false);
                log(P.Name + ": " + T.SentToVm(r.Sent) + (r.Deleted > 0 ? ", " + T.AlsoDeleted(r.Deleted) : "") + (r.Conflicts.Count > 0
                    ? "; " + T.NewerKept(r.Conflicts.Count, string.Join(", ", r.Conflicts.Take(5))) : "") + ".");
            }
        }
        catch
        {
            lock (pending)
                foreach (var d in due)
                    if (!pending.ContainsKey(d))
                        pending[d] = DateTime.UtcNow;
            state = () => T.SyncRetry;
            throw;
        }
    }

    async Task<SyncResult> Apply(List<string> due)
    {
        Guard();
        await gate.WaitAsync();
        try
        {
            await Claim(false);
            var send = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
            var res = new SyncResult();
            var gone = new List<string>();
            foreach (var rel in due)
            {
                var full = Path.Combine(Src, rel.Replace('/', '\\'));
                if (File.Exists(full))
                {
                    var f = new FileInfo(full);
                    send[rel] = new FileEntry { Size = f.Length, Mtime = Unix(f.LastWriteTimeUtc) };
                }
                else if (Directory.Exists(full))
                    ListDir(rel, exclude.Concat(firstOnly).ToList(), send);
                else if (record != null)
                    needFull = true;
                else
                    gone.Add(rel);
            }
            // Folder sumber hilang (drive dicabut) bukan berarti semua file dihapus.
            if (gone.Count > 0 && Directory.Exists(Src))
                foreach (var c in Chunks(gone, 8000))
                {
                    var r = await client.Run("cd " + Shell.Quote(P.VmDir) + " && rm -rf -- " + string.Join(" ", c.Select(x => Shell.Quote("./" + x))), 60);
                    if (!r.Ok)
                        throw client.Failure(T.DeleteFailed, r);
                }
            await Send(send.Keys.ToList(), res);
            if (record != null && send.Count > 0)
            {
                foreach (var s in send)
                    if (!res.Missed.Contains(s.Key))
                        record.Files[s.Key] = s.Value;
                record.Save(true);
            }
            Done();
            log(P.Name + ": " + T.SentAndDeleted(send.Count, gone.Count) +
                (due.Count <= 3 ? " (" + string.Join(", ", due) + ")" : "") + ".");
            return res;
        }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        disposed = true;
        packingStop.Cancel();
        vmWatcher?.Dispose();
        if (watcher != null)
        {
            watcher.Dispose();
            watcher = null;
        }
    }
}
