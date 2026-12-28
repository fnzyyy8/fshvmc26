using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Salinan vendor, node_modules, dan sejenisnya di Windows, hanya untuk dibaca IDE. Arahnya selalu dari VM ke Windows:
/// foldernya dilewati sinkronisasi kode, dan yang tidak dilewati tidak disentuh di sini.
/// </summary>
public partial class ProjectSync
{
    /// <summary>Ukuran di catatan untuk tautan folder.</summary>
    const long LinkSize = -1;

    /// <summary>Isi VM harus tetap sama selama ini. Jika tidak, composer atau npm masih bekerja.</summary>
    internal TimeSpan PackagePause = TimeSpan.FromSeconds(3);
    readonly SemaphoreSlim packing = new SemaphoreSlim(1, 1);
    readonly CancellationTokenSource packingStop = new CancellationTokenSource();
    string packagesKey = "";
    SyncRecord copied;

    /// <returns>Settled false jika perlu diulang, karena pemasangannya masih berjalan atau ada file yang terkunci.</returns>
    public async Task<(int Copied, int Removed, bool Settled)> MirrorPackages(CancellationToken ct)
    {
        Guard();
        using var both = CancellationTokenSource.CreateLinkedTokenSource(ct, packingStop.Token);
        ct = both.Token;
        await packing.WaitAsync(ct);
        try
        {
            copied ??= SyncRecord.Load(Path.Combine(client.DataDir, "paket", Path.GetFileName(SyncRecord.PathFor("", P.VmDir))));
            bool whole = copied.IsFrom(Src) && copied.Files.Keys.Select(f => f.Split('/')[0]).Distinct().All(d => Directory.Exists(Local(d)));
            var list = await vm.Packages(whole ? packagesKey : "");
            if (list.Same)
                return (0, 0, true);
            await Task.Delay(PackagePause, ct);
            if (!(await vm.Packages(list.Key)).Same)
                return (0, 0, false);
            var r = await Task.Run(() => MirrorPackages(list, ct), ct);
            packagesKey = r.Settled ? list.Key : "";
            return r;
        }
        finally { packing.Release(); }
    }

    async Task<(int Copied, int Removed, bool Settled)> MirrorPackages(PackageListing list, CancellationToken ct)
    {
        if (!copied.IsFrom(Src))
            copied.Reset(Src);
        var ignore = P.UseGitIgnore ? GitIgnore.Load(Src) : null;
        var roots = list.Roots.Where(r => (Matches(r, exclude) || IsPackage(Src, r, rules) || ignore != null && ignore.SkipsFolder(r))
            && !(r.EndsWith("venv", StringComparison.Ordinal) && Directory.Exists(Path.Combine(Local(r), "Scripts")))).ToList();
        if (roots.Count == 0)
            return (0, 0, true);
        Func<string, bool> mine = f => roots.Any(r => f.StartsWith(r + "/", StringComparison.Ordinal));
        var files = list.Files.Where(f => mine(f.Key) && WindowsNames.Problem(f.Key) == null).ToDictionary(f => f.Key, f => f.Value, StringComparer.Ordinal);
        foreach (var f in WindowsNames.Collisions(new string[0], files.Keys))
            files.Remove(f);
        var links = list.Links.Where(l => mine(l.Key) && WindowsNames.Problem(l.Key) == null && WindowsNames.Problem(l.Value) == null).ToDictionary(l => l.Key, l => l.Value, StringComparer.Ordinal);
        bool settled = true;

        int removed = 0;
        // Tautan lebih dulu, supaya tidak ada yang dihapus lewat tautan.
        foreach (var f in copied.Files.Where(f => mine(f.Key) && (f.Value.Size == LinkSize ? !links.ContainsKey(f.Key) : !files.ContainsKey(f.Key))).OrderBy(f => f.Value.Size == LinkSize ? 0 : 1).ToList())
        {
            ct.ThrowIfCancellationRequested();
            if (!Remove(f.Key, f.Value))
            {
                settled = false;
                continue;
            }
            copied.Files.Remove(f.Key);
            removed++;
        }

        var want = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
        foreach (var f in files)
        {
            var now = VmReader.EntryOf(Local(f.Key));
            if (now != null && now.Size == f.Value.Size && Math.Abs(now.Mtime - f.Value.Mtime) < 0.001)
                copied.Files[f.Key] = now;
            else
                want[f.Key] = now;
        }
        int done = 0;
        if (want.Count > 0)
        {
            if (want.Count > 1000)
                log(T.CopyingPackages(P.Name, want.Count));
            await vm.PullPackages(want.Keys.ToList(), async tar =>
            {
                var r = await new VmReader(Src, () => false).Read(tar, want, (name, path, now) => { }, ct, 4);
                foreach (var f in r.Done)
                    copied.Files[f.Key] = f.Value;
                done = r.Done.Count;
                settled &= want.Keys.All(f => r.Done.ContainsKey(f) || r.Skipped.ContainsKey(f));
            });
        }
        foreach (var l in links)
        {
            ct.ThrowIfCancellationRequested();
            string path = Local(l.Key), target = Local(l.Value);
            try
            {
                var now = Junction.TargetOf(path);
                if (now != null && !now.Equals(target, StringComparison.OrdinalIgnoreCase) && copied.Files.ContainsKey(l.Key))
                {
                    Directory.Delete(path);
                    now = null;
                }
                // Folder atau tautan buatan pengguna dibiarkan.
                if (now == null && !Directory.Exists(path) && !File.Exists(path) && Directory.Exists(target) && !WindowsNames.ThroughLink(Src, l.Key))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    Junction.Create(path, target);
                    now = target;
                }
                if (now != null && now.Equals(target, StringComparison.OrdinalIgnoreCase))
                    copied.Files[l.Key] = new FileEntry { Size = LinkSize };
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { settled = false; }
        }
        if (done + removed > 0)
            log(T.PackagesCopied(P.Name, done, removed));
        copied.Save();
        return (done, removed, settled);
    }

    /// <summary>Hanya yang disalin aplikasi ini dan belum diubah pengguna. false jika terkunci.</summary>
    bool Remove(string rel, FileEntry was)
    {
        var path = Local(rel);
        try
        {
            if (WindowsNames.ThroughLink(Src, rel))
                return true;
            if (was.Size == LinkSize)
            {
                if (Junction.TargetOf(path) != null)
                    Directory.Delete(path);
            }
            else if (VmReader.EntryOf(path) is FileEntry now && SyncPlan.SameLocal(was, now))
                File.Delete(path);
            for (var d = Parent(rel); d.Length > 0 && Directory.Exists(Local(d)) && !Directory.EnumerateFileSystemEntries(Local(d)).Any(); d = Parent(d))
                Directory.Delete(Local(d));
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }
}
