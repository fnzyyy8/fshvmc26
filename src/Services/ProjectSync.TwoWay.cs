using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Sinkronisasi dua arah. Aturan utamanya: sebelum sebuah versi file ditimpa atau dihapus, versi itu sudah ada di sisi lain
/// atau di folder cadangan. Tiap penulisan memeriksa ulang bahwa filenya masih seperti saat diputuskan.
/// </summary>
public partial class ProjectSync
{
    /// <summary>Lebih dari ini, dibandingkan seluruhnya.</summary>
    const int MaxScope = 200;
    const int MassDelete = 100;

    readonly RecoveryStore store;
    /// <summary>Path yang berubah di VM: kapan pertama dan terakhir terlihat. Dikunci dengan "pending".</summary>
    readonly Dictionary<string, (DateTime First, DateTime Last)> fromVm = new Dictionary<string, (DateTime, DateTime)>(StringComparer.Ordinal);
    readonly HashSet<string> told = new HashSet<string>();
    readonly List<(DateTime Time, int Count)> recentlyRecovered = new List<(DateTime, int)>();
    volatile List<string> waiting = new List<string>();
    readonly Dictionary<string, bool> answers = new Dictionary<string, bool>();

    /// <summary>File yang dihapus di VM dan menunggu jawaban pengguna.</summary>
    public IReadOnlyList<string> Waiting => waiting;
    /// <summary>File terakhir yang berubah di dua sisi.</summary>
    public string LastConflict => lastConflict();
    volatile Func<string> lastConflict = () => "";

    /// <param name="remove">true: ikut dihapus di Windows (dipindahkan ke cadangan). false: dikirim kembali ke VM.</param>
    public void Answer(IEnumerable<string> files, bool remove)
    {
        lock (pending)
            foreach (var f in files)
                answers[f] = remove;
        needFull = true;
    }

    /// <summary>Dipanggil pemantau VM. Folder berarti seluruh isinya.</summary>
    public void VmChanged(IEnumerable<string> paths)
    {
        var now = DateTime.UtcNow;
        lock (pending)
            foreach (var f in paths)
                fromVm[f] = (fromVm.TryGetValue(f, out var was) ? was.First : now, now);
    }

    VmWatcher vmWatcher;
    string watched = "";
    GitIgnore watchedRules;
    /// <summary>Diganti oleh tes, yang tidak punya VM.</summary>
    public Func<List<string>, Action<string>, Action, VmWatcher> StartWatcher;

    /// <summary>Tanpa pemantau, dibandingkan seluruhnya tiap menit.</summary>
    void WatchVm()
    {
        if (StartWatcher == null)
            return;
        if (P.UseGitIgnore && git == null)
            LoadRules();
        if (vmWatcher != null && !vmWatcher.Ended && watchedRules == git)
            return;
        var prune = Prune(exclude.Concat(firstOnly).Append(".git").ToList());
        var key = string.Join("\n", prune);
        if (vmWatcher != null && !vmWatcher.Ended && key == watched)
        {
            watchedRules = git;
            return;
        }
        if (vmWatcher != null && vmWatcher.Ended)
        {
            if (vmWatcher.Started > DateTime.UtcNow.AddMinutes(-1))
                return;
            needFull = true;
        }
        vmWatcher?.Dispose();
        watched = key;
        watchedRules = git;
        // Perubahan sebelum pemantaunya siap tidak dilaporkan, jadi setelah siap semuanya dibandingkan sekali.
        vmWatcher = StartWatcher(prune, f => VmChanged(new[] { f }), () => needFull = true);
    }

    async Task PumpBoth()
    {
        if (record.Open)
            WatchVm();
        List<string> due;
        lock (pending)
        {
            DateTime quiet = DateTime.UtcNow.AddMilliseconds(-1000), late = DateTime.UtcNow.AddSeconds(-5);
            due = pending.Where(x => x.Value < DateTime.UtcNow.AddMilliseconds(-600)).Select(x => x.Key).ToList();
            foreach (var d in due)
                pending.Remove(d);
            // File yang ditulis terus-menerus, misalnya log, tetap diambil tiap 5 detik.
            var vmDue = fromVm.Where(x => x.Value.Last < quiet || x.Value.First < late).Select(x => x.Key).ToList();
            foreach (var d in vmDue)
                fromVm.Remove(d);
            due = due.Where(d => !Echo(d)).Union(vmDue).ToList();
        }
        try
        {
            if (needFull || due.Count > MaxScope)
                await Both(null, false);
            else if (due.Count > 0)
                await Both(due, false);
        }
        catch
        {
            state = () => T.SyncRetry;
            throw;
        }
    }

    /// <summary>Kejadian Windows karena file yang baru saja kita tulis sendiri.</summary>
    bool Echo(string rel) => record.Files.TryGetValue(rel, out FileEntry was) && VmReader.EntryOf(Local(rel)) is FileEntry now && SyncPlan.SameLocal(was, now);

    string Local(string rel) => Path.Combine(Src, rel.Replace('/', '\\'));

    List<string> Prune(List<string> skip) => skip.Concat(git == null ? new List<string>() : git.LiteralFolders).ToList();

    /// <summary>
    /// Path di dalam folder yang mungkin folder paket diganti folder itu. Dari dalamnya, find di VM tidak melihat composer.json di sebelahnya,
    /// sehingga file yang dilewati saat dibandingkan seluruhnya akan ikut tersalin.
    /// </summary>
    string Widen(string rel)
    {
        var part = rel.Split('/');
        int i = Array.FindIndex(part, x => rules.Any(r => r.Name == x));
        return i < 0 ? rel : string.Join("/", part.Take(i + 1));
    }

    static bool InGit(string rel) => rel.Split('/').Any(x => x.Equals(".git", StringComparison.OrdinalIgnoreCase));

    /// <param name="scope">null untuk seluruh proyek, atau path yang berubah beserta isinya.</param>
    async Task<SyncResult> Both(IReadOnlyCollection<string> scope, bool force)
    {
        await gate.WaitAsync();
        try
        {
            if (scope == null)
            {
                needFull = false;
                state = () => T.Comparing;
            }
            await Claim(force);
            if (scope == null || git == null)
                LoadRules(); // perubahan .gitignore selalu memicu perbandingan penuh
            var res = await Round(scope, force);
            Report(res);
            return res;
        }
        catch
        {
            // Yang sudah terlanjur dikerjakan akan terlihat sebagai perubahan di dua sisi dengan isi sama.
            record.Reload();
            needFull = true;
            state = () => T.SyncFail;
            throw;
        }
        finally { gate.Release(); }
    }

    async Task<SyncResult> Round(IReadOnlyCollection<string> scope, bool force)
    {
        var res = new SyncResult();
        var skip = exclude.Concat(firstOnly).ToList();
        if (scope != null)
        {
            scope = scope.Where(s => !Skipped(s, skip) && !InGit(s)).ToList();
            if (scope.Count == 0)
                return res;
            scope = scope.Select(Widen).Distinct().ToList();
        }
        var list = await vm.List(scope, Prune(skip));
        foreach (var f in list.Packages)
            packages[f] = true;
        bool valid = list.Exists && record.IsFrom(Src) && record.Token.Length > 0 && record.Token == list.Token && record.Folder == list.Folder;
        if (!valid && scope != null)
        {
            needFull = true;
            return res;
        }
        bool dirty = false;
        if (!valid)
        {
            if (record.Token.Length > 0)
                log(T.VmReplaced(P.Name));
            record.Reset(Src);
            dirty = true;
        }
        if (!record.Open)
        {
            await vm.OpenAccess(Prune(skip));
            record.Open = dirty = true;
            if (!list.Exists)
                list = await vm.List(scope, Prune(skip));
        }
        if (scope == null && list.Files.Count == 0 && record.Files.Count == 0)
            skip = exclude; // salinan pertama

        // ---------- keadaan kedua sisi ----------
        Func<string, bool> ignored = f => InGit(f) || Skipped(f, skip);
        Func<string, bool> inScope = f => scope == null || scope.Any(s => f == s || f.StartsWith(s + "/", StringComparison.Ordinal));
        var remote = list.Files.Where(f => !ignored(f.Key)).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        var local = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        var folders = new HashSet<string>(StringComparer.Ordinal);
        await Task.Run(() => ListLocal(scope, skip, local, folders));
        foreach (var f in local.Keys.Where(InGit).ToList())
            local.Remove(f);
        foreach (var f in list.Links.Where(f => !ignored(f)))
            res.Skipped[f] = T.LinkInVm;
        dirty |= Forget(record.Files.Keys.Where(ignored).ToList());
        var known = new SyncRecord();
        foreach (var f in record.Files.Where(f => inScope(f.Key)))
            known.Files[f.Key] = f.Value;
        int total = record.Files.Count;

        // ---------- keputusan ----------
        var plan = SyncPlan.Decide(local, remote, known);
        var blocked = WindowsNames.Collisions(local.Keys.Concat(folders), remote.Keys.Where(f => !local.ContainsKey(f) && plan[f] == SyncAction.Pull));
        foreach (var f in plan.Where(x => x.Value == SyncAction.Pull).Select(x => x.Key).ToList())
        {
            var problem = WindowsNames.Problem(f) ?? (blocked.Contains(f) || scope != null && !OnDiskAs(f) ? T.CaseClashInWindows : null);
            if (problem == null)
                continue;
            res.Skipped[f] = problem;
            plan[f] = SyncAction.None;
        }
        await Compare(plan, local, remote, known, res);
        if (force)
            foreach (var f in plan.Keys.ToList())
                if (local.ContainsKey(f))
                    plan[f] = plan[f] == SyncAction.RecoverLocal ? SyncAction.Send : plan[f] == SyncAction.Pull || plan[f] == SyncAction.PullKeepLocal ? SyncAction.SendKeepVm : plan[f];
        Func<SyncAction, List<string>> of = a => plan.Where(x => x.Value == a).Select(x => x.Key).ToList();
        foreach (var f in of(SyncAction.None).Where(f => !res.Skipped.ContainsKey(f) && !res.Missed.Contains(f)))
            if (local.TryGetValue(f, out FileEntry l) && remote.TryGetValue(f, out FileEntry r))
            {
                if (record.Files.TryGetValue(f, out FileEntry was) && SyncPlan.SameLocal(was, l) && SyncPlan.SameInVm(was, r))
                    continue;
                record.Files[f] = new FileEntry { Size = l.Size, Mtime = l.Mtime, VmMtime = r.Mtime };
                dirty = true;
            }
            else if (!local.ContainsKey(f) && !remote.ContainsKey(f))
                dirty |= record.Files.Remove(f);

        // ---------- pelaksanaan: tiap langkah mencatat hanya yang pasti berhasil ----------
        var expected = of(SyncAction.Send).ToDictionary(f => f, f => remote.GetValueOrDefault(f), StringComparer.Ordinal);
        foreach (var f in await RecoverLocal(of(SyncAction.RecoverLocal), scope == null, local, total, res))
            expected[f] = null;
        dirty |= Forget(res.Recovered);
        if (res.Recovered.Count > 0 && blocked.Count > 0)
            needFull = true; // nama yang tadinya bentrok mungkin sudah bebas

        var gone = of(SyncAction.DeleteInVm).Where(f => local.Keys.Any(l => l.Equals(f, StringComparison.OrdinalIgnoreCase)) || !File.Exists(Local(f))).ToList();
        if (gone.Count > 0 && Directory.Exists(Src))
        {
            var emptied = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in gone)
                for (var d = Parent(f); d.Length > 0 && !Directory.Exists(Local(d)); d = Parent(d))
                    emptied.Add(d);
            var r = await vm.Delete(gone.ToDictionary(f => f, f => remote[f], StringComparer.Ordinal), emptied.OrderByDescending(d => d.Count(x => x == '/')).ToList());
            res.Deleted = r.Done.Count;
            dirty |= Forget(r.Done.Keys.ToList());
            Refused(r, res);
        }

        var two = of(SyncAction.SendKeepVm);
        if (two.Count > 0)
        {
            var saved = await KeepVmVersions(two);
            foreach (var f in two)
                if (saved.TryGetValue(f, out FileEntry was))
                    expected[f] = was;
                else
                    res.Skipped[f] = T.BothChangedUnreadable;
        }
        if (expected.Count > 0)
        {
            state = () => T.SendingFiles(expected.Count);
            var sent = new Dictionary<string, FileEntry>();
            var r = await vm.Send(expected, tar =>
            {
                res.CrlfScripts.Clear();
                res.Missed.RemoveAll(expected.ContainsKey);
                tar.Open = true;
                foreach (var f in expected.Keys)
                    if (!tar.Add(f, Local(f)) && File.Exists(Local(f)))
                        res.Missed.Add(f);
                res.CrlfScripts.AddRange(tar.CrlfScripts);
                sent = tar.Sent;
            });
            foreach (var f in r.Done)
            {
                record.Files[f.Key] = new FileEntry { Size = sent[f.Key].Size, Mtime = sent[f.Key].Mtime, VmMtime = f.Value };
                if (two.Contains(f.Key))
                    res.TwoVersions.Add(f.Key);
            }
            res.Sent = r.Done.Count;
            dirty |= r.Done.Count > 0;
            Refused(r, res);
        }

        var keep = of(SyncAction.PullKeepLocal).ToHashSet();
        var pull = of(SyncAction.Pull).Concat(keep).ToDictionary(f => f, f => local.GetValueOrDefault(f), StringComparer.Ordinal);
        if (pull.Count > 0)
        {
            state = () => T.FetchingFiles(pull.Count);
            ReadResult r = null;
            await vm.Pull(pull.Keys.ToList(), async tar => r = await new VmReader(Src, () => GitLock(Src) != null).Read(tar, pull, (name, path, now) =>
            {
                if (keep.Contains(name))
                    store.Save(P, name, path, T.KeptWindowsOld);
                else if (now.Size == 0 && new FileInfo(path).Length > 0) // bisa akibat VM mati mendadak
                    store.Save(P, name, path, T.KeptWindowsEmpty);
            }));
            foreach (var f in r.Done)
                record.Files[f.Key] = f.Value;
            res.Pulled = r.Done.Keys.ToList();
            res.TwoVersions.AddRange(r.Done.Keys.Where(keep.Contains));
            dirty |= r.Done.Count > 0;
            foreach (var s in r.Skipped)
                res.Skipped[s.Key] = s.Value;
            foreach (var f in pull.Keys.Where(f => !r.Done.ContainsKey(f) && !r.Skipped.ContainsKey(f) && !r.Later.Contains(f)))
                res.Skipped[f] = T.UnreadableInVm;
            Later(r.Later);
        }
        if (res.Missed.Count > 0)
            lock (pending)
                foreach (var m in res.Missed)
                    pending[m] = DateTime.UtcNow.AddSeconds(5);

        if (dirty)
        {
            // Tanda baru di VM lebih dulu: jika terputus di sini, catatan lama tidak berlaku dan file hanya digabungkan.
            var token = Guid.NewGuid().ToString("N");
            await vm.SetToken(token);
            record.Token = token;
            record.Folder = list.Folder;
            record.Save();
        }
        return res;
    }

    /// <summary>File di folder ini tidak pernah disamakan, jadi hasil perintah docker di sana tidak akan muncul di Windows.</summary>
    public static bool NotSynced(ProjectConfig p, string rel)
    {
        var skip = ProjectConfig.Split(p.Exclude).Concat(ProjectConfig.Split(p.FirstCopyOnly)).ToList();
        var rules = skip.Select(PackageRule.Of).Where(r => r != null).ToList();
        var part = rel.Split('/');
        if (rules.Count > 0 && Enumerable.Range(1, part.Length).Any(n => IsPackage(p.WindowsDir, string.Join("/", part.Take(n)), rules)))
            return true;
        return InGit(rel) || Matches(rel, skip) || p.UseGitIgnore && GitIgnore.Load(p.WindowsDir) is GitIgnore g && (g.SkipsFolder(Parent(rel)) || Directory.Exists(Path.Combine(p.WindowsDir, rel.Replace('/', '\\'))) && g.SkipsFolder(rel));
    }

    // ---------- folder dependensi ----------

    /// <summary>Folder yang tidak disamakan dan ada di VM, dengan ukurannya dalam KB.</summary>
    public async Task<List<(string Folder, long Kb)>> Dependencies()
    {
        Guard();
        LoadRules();
        var found = (await vm.Folders(Prune(exclude))).Where(f => !InGit(f.Folder)).OrderBy(f => f.Folder, StringComparer.Ordinal).ToList();
        foreach (var f in found.Where(f => rules.Any(r => f.Folder.Substring(f.Folder.LastIndexOf('/') + 1) == r.Name)))
            packages[f.Folder] = true;
        return found;
    }

    /// <summary>Menyalin folder itu sekali ke Windows, untuk dibaca IDE. Tidak ada yang dihapus, dan foldernya tetap tidak disamakan.</summary>
    public async Task<(int Copied, int Same, Dictionary<string, string> Skipped)> CopyDependencies(IReadOnlyList<string> folders, System.Threading.CancellationToken ct)
    {
        Guard();
        await gate.WaitAsync(ct);
        try
        {
            LoadRules();
            var allowed = folders.Where(f => Skipped(f, exclude) || git != null && git.SkipsFolder(f)).ToList();
            if (allowed.Count == 0)
                return (0, 0, new Dictionary<string, string>());
            state = () => T.FetchingDependencies;
            var list = await vm.List(allowed, new[] { ".git" });
            var skipped = list.Links.ToDictionary(f => f, f => T.LinkInVm, StringComparer.Ordinal);
            foreach (var f in WindowsNames.Collisions(new string[0], list.Files.Keys))
                skipped[f] = T.CaseClash;
            var want = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
            int same = 0;
            await Task.Run(() =>
            {
                foreach (var f in list.Files.Where(f => !skipped.ContainsKey(f.Key)))
                {
                    var now = WindowsNames.Problem(f.Key) == null ? VmReader.EntryOf(Local(f.Key)) : null;
                    if (now != null && now.Size == f.Value.Size && Math.Abs(now.Mtime - f.Value.Mtime) < 0.001)
                        same++;
                    else
                        want[f.Key] = now;
                }
            });
            int copied = 0;
            if (want.Count > 0)
                await vm.Pull(want.Keys.ToList(), async tar =>
                {
                    var r = await new VmReader(Src, () => false).Read(tar, want, (name, path, now) => { }, ct);
                    copied = r.Done.Count;
                    foreach (var s in r.Skipped)
                        skipped[s.Key] = s.Value;
                    foreach (var f in want.Keys.Where(f => !r.Done.ContainsKey(f) && !skipped.ContainsKey(f)))
                        skipped[f] = r.Later.Contains(f) ? T.LockedByOther : T.UnreadableInVm;
                });
            Done();
            return (copied, same, skipped);
        }
        finally { gate.Release(); }
    }

    void ListLocal(IReadOnlyCollection<string> scope, List<string> skip, Dictionary<string, FileEntry> into, HashSet<string> folders)
    {
        if (scope == null)
        {
            ListDir("", skip, into, folders);
            return;
        }
        foreach (var rel in scope)
        {
            var full = Local(rel);
            if (WindowsNames.Problem(rel) != null || WindowsNames.ThroughLink(Src, rel) || !OnDiskAs(rel) || VmReader.IsTemp(Path.GetFileName(full)))
                continue;
            if (File.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0)
                into[rel] = VmReader.EntryOf(full);
            else if (Directory.Exists(full) && (File.GetAttributes(full) & FileAttributes.ReparsePoint) == 0)
                ListDir(rel, skip, into, folders);
        }
    }

    /// <summary>false jika di disk namanya memakai huruf besar-kecil yang berbeda.</summary>
    bool OnDiskAs(string rel) => ProjectFinder.RealPath(Local(rel)).EndsWith("\\" + rel.Replace('/', '\\'), StringComparison.Ordinal);

    bool Forget(List<string> files) => files.Count(f => record.Files.Remove(f)) > 0;

    void Later(IEnumerable<string> files)
    {
        lock (pending)
            foreach (var f in files)
                fromVm[f] = (DateTime.UtcNow.AddSeconds(2), DateTime.UtcNow.AddSeconds(2));
    }

    /// <summary>Yang berubah di VM setelah diputuskan akan diputuskan ulang.</summary>
    void Refused(VmWriteResult r, SyncResult res)
    {
        if (r.Changed.Count > 0)
            needFull = true;
        foreach (var f in r.Failed)
            res.Skipped[f.Key] = f.Value;
    }

    async Task Compare(Dictionary<string, SyncAction> plan, Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, SyncRecord known, SyncResult res)
    {
        var files = plan.Where(x => x.Value == SyncAction.NeedHash).Select(x => x.Key).ToList();
        if (files.Count == 0)
            return;
        var hashes = await vm.Hashes(files.Where(f => local[f].Size == remote[f].Size).ToList());
        await Task.Run(() =>
        {
            foreach (var f in files)
                try
                {
                    plan[f] = hashes.TryGetValue(f, out string h) && h == Sha(Local(f)) ? SyncAction.None
                        : SyncPlan.Differs(local[f], remote[f], known.Files.ContainsKey(f));
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    plan[f] = SyncAction.None;
                    res.Missed.Add(f); // terkunci: diputuskan lagi nanti
                }
        });
    }

    async Task<Dictionary<string, FileEntry>> KeepVmVersions(List<string> files)
    {
        var saved = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        var wanted = files.ToHashSet(StringComparer.Ordinal);
        await vm.Pull(files, tar => VmReader.Each(tar, wanted, (name, e) =>
        {
            store.Save(P, name, e.DataStream ?? Stream.Null, e.ModificationTime.UtcDateTime, T.KeptVm);
            saved[name] = new FileEntry { Size = e.Length, Mtime = (e.ModificationTime - DateTimeOffset.UnixEpoch).TotalSeconds };
        }));
        return saved;
    }

    /// <summary>Memindahkan ke cadangan file yang dihapus di VM. Mengembalikan file yang menurut pengguna harus dikirim lagi.</summary>
    async Task<List<string>> RecoverLocal(List<string> files, bool full, Dictionary<string, FileEntry> local, int total, SyncResult res)
    {
        var back = new List<string>();
        Dictionary<string, bool> decided;
        lock (pending)
            decided = new Dictionary<string, bool>(answers);
        // Folder yang tidak lagi bisa dibaca juga membuat file tidak terdaftar, jadi pastikan benar-benar hilang.
        var missing = files.Count == 0 ? new HashSet<string>() : await vm.Missing(files);
        files = files.Where(missing.Contains).ToList();
        recentlyRecovered.RemoveAll(x => x.Time < DateTime.UtcNow.AddMinutes(-1));
        var open = files.Where(f => !decided.ContainsKey(f)).ToList();
        // Satu penghapusan besar bisa datang bertahap, jadi yang baru saja dipindahkan ikut dihitung.
        int recent = recentlyRecovered.Sum(x => x.Count), count = open.Union(waiting).Count() + recent;
        bool ask = open.Count > 0 && (waiting.Count > 0 || count > MassDelete || count * 2 > total + recent);
        waiting = ask ? open.Union(full ? new List<string>() : waiting).ToList() : full ? new List<string>() : waiting;
        res.Waiting = waiting;
        foreach (var f in files)
        {
            if (decided.TryGetValue(f, out bool remove) ? !remove : ask)
            {
                if (decided.ContainsKey(f))
                    back.Add(f);
                continue;
            }
            try
            {
                if (GitLock(Src) != null || !(VmReader.EntryOf(Local(f)) is FileEntry now) || !SyncPlan.SameLocal(local[f], now))
                {
                    Later(new[] { f });
                    continue;
                }
                store.Save(P, f, Local(f), T.KeptDeleted);
                File.Delete(Local(f));
                res.Recovered.Add(f);
                for (var d = Parent(f); d.Length > 0 && !Directory.EnumerateFileSystemEntries(Local(d)).Any(); d = Parent(d))
                    Directory.Delete(Local(d));
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Later(new[] { f }); }
        }
        lock (pending)
            foreach (var f in files.Where(decided.ContainsKey))
                answers.Remove(f);
        if (res.Recovered.Count > 0)
            recentlyRecovered.Add((DateTime.UtcNow, res.Recovered.Count));
        return back;
    }

    void Report(SyncResult res)
    {
        var parts = new List<string>();
        Action<int, Func<int, string>> add = (n, text) => { if (n > 0) parts.Add(text(n)); };
        add(res.Sent, T.SentToVm);
        add(res.Deleted, T.DeletedInVm);
        add(res.Pulled.Count, T.FetchedFromVm);
        add(res.Recovered.Count, T.DeletedAndKept);
        var few = res.Pulled.Concat(res.Recovered).ToList();
        if (parts.Count > 0)
            log(P.Name + ": " + string.Join(", ", parts) + (few.Count > 0 && few.Count <= 3 ? " (" + string.Join(", ", few) + ")" : "") + ".");
        if (res.TwoVersions.Count > 0)
        {
            string first = DateTime.Now.ToString("HH:mm:ss") + "  " + string.Join(", ", res.TwoVersions.Take(3));
            int more = res.TwoVersions.Count - 3;
            lastConflict = () => more > 0 ? T.AndMore(first, more) : first;
            log(P.Name + ": " + T.Differed(res.TwoVersions.Count, string.Join(", ", res.TwoVersions.Take(5))) + ".");
        }
        var fresh = res.Skipped.Where(s => told.Add(s.Key + "\0" + s.Value)).ToList();
        if (fresh.Count > 0)
            log(P.Name + ": " + T.NotSynced(fresh.Count, string.Join("; ", fresh.Take(5).Select(s => s.Key + " (" + s.Value + ")"))) + ".");
        int asked = waiting.Count;
        if (asked > 0)
            state = () => T.WaitingAnswer(asked);
        else
            Done();
    }
}
