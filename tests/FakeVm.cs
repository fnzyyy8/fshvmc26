using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using VmControl;

/// <summary>Folder proyek di VM, di memori.</summary>
class FakeVm : IVmFiles
{
    public Dictionary<string, (byte[] Data, double Mtime)> Files = new Dictionary<string, (byte[], double)>(StringComparer.Ordinal);
    public readonly HashSet<string> Unreadable = new HashSet<string>(), Hidden = new HashSet<string>(), Links = new HashSet<string>();
    public string Token = "", Folder = "1:1";
    public bool Exists = true, Opened;
    public int Lists, Sends;
    /// <summary>Dipanggil sebelum tiap operasi, dengan namanya. Boleh mengubah file atau melempar.</summary>
    public Action<string> Before = _ => { };
    double clock = 1_800_000_000.25;

    public double Tick() => clock = Math.Round(clock + 0.013, 6);
    public void Put(string path, string text) { Files[path] = (Encoding.UTF8.GetBytes(text), Tick()); Exists = true; }
    public string Get(string path) => Files.TryGetValue(path, out var f) ? Encoding.UTF8.GetString(f.Data) : null;

    Task<T> Do<T>(string name, Func<T> work)
    {
        Before(name);
        return Task.FromResult(work());
    }

    public Task<bool> HasFiles() => Task.FromResult(Files.Count > 0);

    static bool Skips(string path, IReadOnlyList<string> prune) => ProjectSync.Matches(path, prune.ToList());

    /// <summary>Folder paket yang memuat path ini, atau null.</summary>
    string Package(string path, IReadOnlyList<string> prune)
    {
        var part = path.Split('/');
        for (int i = 0; i < part.Length - 1; i++)
        {
            var parent = string.Concat(part.Take(i).Select(x => x + "/"));
            if (prune.Select(PackageRule.Of).Any(r => r != null && r.Name == part[i] && Files.ContainsKey(parent + r.File)))
                return parent + part[i];
        }
        return null;
    }

    public Task<VmListing> List(IReadOnlyCollection<string> scope, IReadOnlyList<string> prune) => Do("list", () =>
    {
        Lists++;
        Func<string, bool> listed = f => !Hidden.Contains(f) && !Skips(f, prune) && Package(f, prune) == null && (scope == null || scope.Any(s => f == s || f.StartsWith(s + "/")));
        return !Exists ? new VmListing() : new VmListing
        {
            Exists = true,
            Folder = Folder,
            Token = Token,
            Packages = Files.Keys.Select(f => Package(f, prune)).Where(f => f != null).Distinct().ToList(),
            Links = Links.Where(listed).ToList(),
            Files = Files.Where(f => listed(f.Key)).ToDictionary(f => f.Key, f => new FileEntry { Size = f.Value.Data.Length, Mtime = f.Value.Mtime }, StringComparer.Ordinal)
        };
    });

    public Task<List<(string Folder, long Kb)>> Folders(IReadOnlyList<string> prune) => Do("folders", () =>
        Files.Keys.Concat(Links).Where(f => f.Contains('/')).Select(f => f.Substring(0, f.LastIndexOf('/'))).Where(d => Skips(d, prune)).Select(d => d.Split('/')[0]).Distinct().Select(d => (d, 4L)).ToList());

    /// <summary>Folder paket, misalnya "vendor/x/a.php", dari mana pun asalnya di VM.</summary>
    public readonly Dictionary<string, (byte[] Data, double Mtime)> Packed = new Dictionary<string, (byte[], double)>(StringComparer.Ordinal);
    public readonly Dictionary<string, string> PackedLinks = new Dictionary<string, string>(StringComparer.Ordinal);
    public string[] Roots = ["vendor", "node_modules", ".venv"];
    public void Pack(string path, string text) => Packed[path] = (Encoding.UTF8.GetBytes(text), Tick());

    public Task<PackageListing> Packages(string known) => Do("paket", () =>
    {
        var key = string.Join("|", Packed.Select(f => f.Key + f.Value.Mtime).Concat(PackedLinks.Select(l => l.Key + ">" + l.Value)).Order(StringComparer.Ordinal));
        if (key == known)
            return new PackageListing { Key = key, Same = true };
        return new PackageListing
        {
            Key = key,
            Roots = Roots.Where(r => Packed.Keys.Any(f => f.StartsWith(r + "/"))).ToHashSet(),
            Files = Packed.ToDictionary(f => f.Key, f => new FileEntry { Size = f.Value.Data.Length, Mtime = f.Value.Mtime }, StringComparer.Ordinal),
            Links = new Dictionary<string, string>(PackedLinks, StringComparer.Ordinal)
        };
    });

    public Task PullPackages(IReadOnlyList<string> files, Func<Stream, Task> read) => Pull(files, Packed, read);

    public Task<Dictionary<string, string>> Hashes(IReadOnlyList<string> files) => Do("hash", () =>
        files.Where(f => Files.ContainsKey(f) && !Unreadable.Contains(f)).ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(Files[f].Data)).ToLowerInvariant()));

    public Task<HashSet<string>> Missing(IReadOnlyList<string> files) => Do("missing", () => files.Where(f => !Files.ContainsKey(f)).ToHashSet());

    public Task Pull(IReadOnlyList<string> files, Func<Stream, Task> read) => Pull(files, Files, read);

    async Task Pull(IReadOnlyList<string> files, Dictionary<string, (byte[] Data, double Mtime)> from, Func<Stream, Task> read)
    {
        Before("pull");
        var m = new MemoryStream();
        using (var w = new System.Formats.Tar.TarWriter(m, TarEntryFormat.Pax, true))
            foreach (var f in files)
                if (from.TryGetValue(f, out var x) && !Unreadable.Contains(f))
                    w.WriteEntry(new PaxTarEntry(TarEntryType.RegularFile, "./" + f) { DataStream = new MemoryStream(x.Data), ModificationTime = DateTimeOffset.UnixEpoch.AddTicks((long)Math.Round(x.Mtime * 1e6) * 10) });
        Before("pull-baca");
        await read(new MemoryStream(m.ToArray()));
        Before("pull-selesai");
    }

    bool AsExpected(string f, FileEntry e) => Files.TryGetValue(f, out var x) ? e != null && x.Data.Length == e.Size && Math.Abs(x.Mtime - e.Mtime) <= SyncPlan.Rounding : e == null;

    public Task<VmWriteResult> Send(IReadOnlyDictionary<string, FileEntry> expected, Action<VmControl.TarWriter> write)
    {
        Before("send");
        Sends++;
        var m = new MemoryStream();
        var tar = new VmControl.TarWriter(m) { Prefix = "f/" };
        write(tar);
        tar.Finish();
        m.Position = 0;
        Before("send-tulis");
        var r = new VmWriteResult();
        using (var reader = new TarReader(m))
            for (TarEntry e; (e = reader.GetNextEntry(true)) != null;)
            {
                var f = e.Name.Substring(2);
                Before("send-satu");
                if (Links.Any(l => f.StartsWith(l + "/")))
                    r.Failed[f] = "foldernya adalah tautan di VM";
                else if (Files.Keys.Any(k => f.StartsWith(k + "/") || k.StartsWith(f + "/")))
                    r.Failed[f] = "di VM bukan file biasa";
                else if (!AsExpected(f, expected[f]))
                    r.Changed.Add(f);
                else
                {
                    var data = new MemoryStream();
                    e.DataStream?.CopyTo(data);
                    Files[f] = (data.ToArray(), r.Done[f] = Math.Round((e.ModificationTime - DateTimeOffset.UnixEpoch).TotalSeconds, 6));
                    Exists = true;
                }
            }
        Before("send-selesai");
        return Task.FromResult(r);
    }

    public Task<VmWriteResult> Delete(IReadOnlyDictionary<string, FileEntry> expected, IReadOnlyList<string> folders) => Do("delete", () =>
    {
        var r = new VmWriteResult();
        foreach (var e in expected)
            if (Files.ContainsKey(e.Key) && !AsExpected(e.Key, e.Value))
                r.Changed.Add(e.Key);
            else
            {
                Files.Remove(e.Key);
                r.Done[e.Key] = 0;
            }
        return r;
    });

    public Task OpenAccess(IReadOnlyList<string> prune) => Do("akses", () => Exists = Opened = true);

    public Task SetToken(string token)
    {
        Before("token");
        Token = token;
        Before("token-selesai");
        return Task.CompletedTask;
    }
}
