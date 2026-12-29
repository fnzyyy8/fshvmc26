using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Sekumpulan file compose yang dijalankan bersama.</summary>
/// <param name="Dir">Folder di VM tempat perintahnya berjalan.</param>
/// <param name="Files">File compose di VM, berurutan.</param>
/// <param name="Key">Berganti jika isinya berganti. Kosong jika perubahannya tidak bisa dikenali.</param>
/// <param name="Command">Bagian perintah sebelum "up", misalnya "compose -f x.yml".</param>
public record ComposeSet(string Dir, IReadOnlyList<string> Files, string Key, IReadOnlyList<string> Command, IReadOnlyDictionary<string, string> Env);

/// <summary>File tambahan yang mengganti port, melewati perintah skrip start, atau menambah alamat laptop ini, di luar folder proyek.</summary>
/// <param name="Before">Skrip yang menyiapkan file lain yang dipakainya, atau kosong.</param>
public record PortFile(string Path, string Text, string Before = "")
{
    /// <summary>Selalu ditulis lagi, karena VM bisa dikembalikan ke snapshot lama.</summary>
    public string Script => (Before.Length > 0 ? Before + " && " : "") + "mkdir -p " + Shell.Quote(Path.Substring(0, Path.LastIndexOf('/'))) + " && printf %s " + Shell.Quote(Text) + " > " + Shell.Quote(Path) + ".$$ && mv -f " +
        Shell.Quote(Path) + ".$$ " + Shell.Quote(Path);
}

/// <summary>
/// Mengalihkan port yang diminta lebih dari satu proyek. Docker menolak port yang sama, jadi penggantinya dipilih sebelum container dibuat.
/// Memilih dan mencatat terjadi sekaligus di thread tampilan, sehingga dua terminal tidak bisa memilih port yang sama.
/// </summary>
public class PortKeeper
{
    const int MaxSets = 8;
    readonly AppConfig config;
    readonly Func<VmStatus> status;

    public PortKeeper(AppConfig config, SshClient ssh, Func<VmStatus> status)
    {
        this.config = config;
        this.status = status;
        Read = async (script, ct) =>
        {
            var r = await ssh.Run(script, 60);
            return r.Ok ? r.Out : null;
        };
    }

    // Diganti saat diuji.
    internal Func<string, CancellationToken, Task<string>> Read;
    internal Func<HashSet<int>> Listening = TunnelService.Listening;

    /// <summary>Dipanggil sebelum container dibuat.</summary>
    public async Task Prepare(ProjectConfig project, ComposeSet set, Action<string> info, CancellationToken ct)
    {
        if (set == null)
            return;
        var id = string.Join(":", set.Files);
        List<ComposePort> ports = null;
        List<GuardedService> guarded = null;
        List<string> hosts = null;
        while (true)
        {
            var p = config.Projects.FirstOrDefault(x => x.Name == project.Name) ?? project; // setelannya bisa disimpan selama menunggu
            var known = p.PortSets.FirstOrDefault(s => s.Files == id);
            if (ports != null || known != null && known.Key == set.Key && set.Key.Length > 0 && known.Hosts != null && known.Guarded != null)
            {
                var asked = ports != null ? ComposePorts.Asked(ports) : known.Asked;
                var moved = Choose(p, asked);
                if (ports != null || Same(moved, known.Moved))
                {
                    if (ports != null)
                        Record(p, new PortSet { Files = id, Key = set.Key, Asked = asked, Moved = moved, Override = ComposePorts.Override(ports, moved), Guarded = guarded, Hosts = hosts });
                    foreach (var m in moved)
                        if (User(p, m.Key) is string user)
                            info(T.PortMoved(m.Key, user, p.Name, m.Value));
                    if (p.SkipMigrate && (guarded ?? known.Guarded).Count == 0 && File.Exists(Path.Combine(p.WindowsDir, "artisan")))
                        info(T.StartNoService(p.Name));
                    return;
                }
            }
            var text = await Read(ReadScript(set), ct);
            ct.ThrowIfCancellationRequested();
            if (text == null)
                return; // file compose-nya salah; docker sendiri yang menjelaskan
            try
            {
                ports = ComposePorts.Parse(text);
                guarded = ComposePorts.Guarded(text);
                hosts = ComposePorts.Hosts(text);
            }
            catch (JsonException) { return; }
        }
    }

    internal static string ReadScript(ComposeSet set) => "cd " + Shell.Quote(set.Dir) + " && env " + string.Concat(set.Env.Select(e => Shell.Quote(e.Key + "=" + e.Value) + " ")) +
        "docker " + string.Join(" ", set.Command.Select(Shell.Quote)) + " --profile '*' config --format json";

    /// <summary>File tambahan untuk kumpulan file compose ini, atau null jika tidak ada yang perlu diganti.</summary>
    /// <param name="creating">Perintahnya membuat container. Hanya itu yang perlu alamat laptop ini dan penjaga perintah start, dan daftar layanannya baru saja dibaca Prepare.
    /// Untuk perintah lain daftarnya bisa sudah lama, dan docker menolak file tambahan yang menyebut layanan yang sudah dihapus.</param>
    public PortFile FileFor(ProjectConfig p, ComposeSet set, bool creating = false)
    {
        if (p == null || set == null)
            return null;
        var id = string.Join(":", set.Files);
        var known = p.PortSets.FirstOrDefault(s => s.Files == id);
        var text = known == null || p.FixedPorts ? "" : known.Override;
        bool guard = false;
        if (creating && known != null && known.Key == set.Key)
        {
            if (p.SkipMigrate || p.SkipInstall)
            {
                var plain = text;
                text = StartGuard.AddTo(text, known.Guarded ?? new(), config.User, p.SkipMigrate, p.SkipInstall, path => ReadProjectFile(p, path));
                guard = text != plain;
            }
            if (known.Hosts?.Count > 0)
                text = ComposePorts.AddHosts(text, known.Hosts);
        }
        return text.Length == 0 ? null : new PortFile("/home/" + config.User + "/.vmcontrol/port/" + Hash(p.VmDir + "\n" + id).Substring(0, 16) + ".yaml", text, guard ? StartGuard.Script(config.User) : "");
    }

    /// <summary>File di VM, dibaca dari pasangannya di Windows. "" jika di luar proyek atau tidak terbaca.</summary>
    static string ReadProjectFile(ProjectConfig p, string vmPath)
    {
        if (!vmPath.StartsWith(p.VmDir + "/", StringComparison.Ordinal))
            return "";
        try
        {
            return File.ReadAllText(Path.Combine(p.WindowsDir, vmPath.Substring(p.VmDir.Length + 1)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { return ""; }
    }

    /// <summary>Port milik proyek yang belum pernah dibaca diambil dari container-nya, supaya proyek lain tidak merebutnya saat proyek itu dimatikan.</summary>
    /// <returns>true jika ada yang dicatat.</returns>
    public bool Observe(VmStatus s)
    {
        bool changed = false;
        foreach (var p in config.Projects.Where(p => p.PortSets.All(x => x.Files.Length == 0)))
        {
            // Port tinggi dipilih Docker sendiri dan berganti setiap kali.
            var seen = DockerPorts.Of(s.Containers.Where(c => p.Owns(c.WorkingDir))).Select(x => x.Port).Where(x => x < 32768).ToList();
            var old = p.PortSets.FirstOrDefault()?.Asked ?? new List<int>();
            if (seen.All(old.Contains))
                continue;
            p.PortSets = new List<PortSet> { new PortSet { Asked = old.Union(seen).Order().ToList() } };
            changed = true;
        }
        return changed;
    }

    /// <summary>Perkiraan port sebelum proyeknya dihubungkan. Yang sebenarnya dipilih saat container dibuat.</summary>
    public List<(int Asked, int Now, string User)> Preview(ProjectConfig p, List<int> asked)
    {
        var taken = Taken(p);
        var listening = Listening();
        var all = new List<(int Asked, int Now, string User)>();
        foreach (var port in asked)
        {
            int now = PortPlan.Pick(port, null, n => !taken.Contains(n) && !listening.Contains(n) && (n == port || !asked.Contains(n) && all.All(x => x.Now != n) && !TunnelService.Reserved.Contains(n)));
            all.Add((port, now == 0 ? port : now, now == port || now == 0 ? null : User(p, port) ?? PortOwner.Find(port)));
        }
        return all;
    }

    Dictionary<int, int> Choose(ProjectConfig p, List<int> asked)
    {
        var moved = new Dictionary<int, int>();
        if (p.FixedPorts)
            return moved;
        var taken = Taken(p);
        var listening = Listening();
        // Docker hanya memberikan satu port ke satu container, jadi yang sedang dipegang sendiri pasti bukan bentrok.
        taken.ExceptWith(DockerPorts.Of(status().Containers.Where(c => p.Owns(c.WorkingDir))).Select(x => x.Port));
        foreach (var port in asked)
        {
            int? before = p.VmPortMap.TryGetValue(port, out int x) ? x : null;
            int now = PortPlan.Pick(port, before, n => !taken.Contains(n) && !moved.ContainsValue(n) &&
                // Port aslinya boleh dipakai program Windows: itu diatasi saat portnya dibuka di laptop ini, tanpa membuat ulang container.
                (n == port || !asked.Contains(n) && (n == before || !listening.Contains(n) && n != config.SshPort && !TunnelService.Reserved.Contains(n))));
            if (now != 0 && now != port)
                moved[port] = now;
        }
        return moved;
    }

    /// <summary>Port yang dipakai container lain, atau milik proyek lain walaupun sedang mati.</summary>
    HashSet<int> Taken(ProjectConfig p) =>
        DockerPorts.Of(status().Containers.Where(c => !p.Owns(c.WorkingDir))).Select(x => x.Port).Concat(config.Projects.Where(o => o.Name != p.Name).SelectMany(o => o.Claims())).ToHashSet();

    string User(ProjectConfig p, int port) => config.Projects.FirstOrDefault(o => o.Name != p.Name && o.Claims().Contains(port))?.Name ??
        status().Containers.FirstOrDefault(c => c.Running && !p.Owns(c.WorkingDir) && DockerPorts.Parse(c.Ports).Any(x => x.Port == port))?.Name;

    void Record(ProjectConfig p, PortSet set)
    {
        var sets = p.PortSets.Where(s => s.Files.Length > 0 && s.Files != set.Files).TakeLast(MaxSets - 1).Append(set).ToList();
        var map = set.Asked.Where(set.Moved.ContainsKey).ToDictionary(a => a, a => set.Moved[a]);
        // Yang tidak diminta file compose mana pun lagi dilupakan.
        foreach (var old in p.VmPortMap.Where(m => !set.Asked.Contains(m.Key) && sets.Any(s => s.Asked.Contains(m.Key))))
            map[old.Key] = old.Value;
        bool same = JsonSerializer.Serialize(sets) == JsonSerializer.Serialize(p.PortSets) && Same(map, p.VmPortMap);
        p.PortSets = sets;
        p.VmPortMap = map;
        var used = p.Claims(false);
        p.PortMap = p.PortMap.Where(m => used.Contains(m.Key)).ToDictionary(m => m.Key, m => m.Value);
        if (!same)
            config.Save();
    }

    static bool Same(Dictionary<int, int> a, Dictionary<int, int> b) => a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out int v) && v == x.Value);

    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}
