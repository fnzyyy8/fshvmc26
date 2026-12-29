using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace VmControl;

/// <param name="Folders">Folder VM yang dipasang ke container, dan letaknya di dalam container.</param>
public record ServiceContainer(string Name, string Service, string State, string WorkingDir, IReadOnlyList<(string Source, string Inside)> Folders)
{
    public bool Running => State == "running";

    /// <summary>Folder VM ini di dalam container, atau null jika tidak terlihat dari sana.</summary>
    public string Inside(string vmPath)
    {
        var f = Folders.Where(f => Contains(f.Source, vmPath)).OrderByDescending(f => f.Source.Length).FirstOrDefault();
        return f.Source == null ? null : f.Inside.TrimEnd('/') + vmPath.Substring(f.Source.Length) is { Length: > 0 } path ? path : "/";
    }

    internal static bool Contains(string folder, string path) => (path + "/").StartsWith(folder.TrimEnd('/') + "/", StringComparison.Ordinal);
}

/// <summary>Memilih container untuk "vmc php artisan migrate" dan sejenisnya. Tidak pernah menyalakan apa pun. Yang mati diganti TemporaryRun.</summary>
public static class ServicePicker
{
    /// <summary>Satu container compose per baris. Container yang hilang di antara kedua perintahnya dilewati.</summary>
    public const string Script = "ids=$(docker ps -aq --filter label=com.docker.compose.project) || exit 1\n" +
        "test -z \"$ids\" || docker inspect --format '{\"Name\":{{json .Name}},\"State\":{{json .State.Status}},\"Labels\":{{json .Config.Labels}},\"Mounts\":{{json .Mounts}}}' $ids 2>/dev/null\n" +
        "exit 0";

    public static List<ServiceContainer> Parse(string text)
    {
        var all = new List<ServiceContainer>();
        foreach (var line in text.Split('\n').Where(l => l.StartsWith('{')))
        {
            using var doc = JsonDocument.Parse(line);
            var c = doc.RootElement;
            string label(string name) => c.GetProperty("Labels").TryGetProperty("com.docker.compose." + name, out var v) ? v.GetString() : "";
            if (label("oneoff") == "True")
                continue; // milik "docker compose run"
            var mounts = c.GetProperty("Mounts").ValueKind != JsonValueKind.Array ? new() : c.GetProperty("Mounts").EnumerateArray()
                .Where(m => m.GetProperty("Type").GetString() == "bind").Select(m => (m.GetProperty("Source").GetString(), m.GetProperty("Destination").GetString())).ToList();
            all.Add(new ServiceContainer(c.GetProperty("Name").GetString().TrimStart('/'), label("service"), c.GetProperty("State").GetString(), label("project.working_dir"), mounts));
        }
        return all.OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Container dari file compose yang paling dekat dengan folder ini. Satu proyek bisa punya beberapa file compose di subfoldernya.
    /// File compose di folder lain hanya dihitung jika memasang folder ini, atau ditulis di setelan proyek.</summary>
    /// <param name="any">Layanannya disebut sendiri oleh pengguna, jadi semua container proyek ini boleh.</param>
    public static List<ServiceContainer> Near(IEnumerable<ServiceContainer> all, ProjectConfig p, string vmPath, bool any = false)
    {
        var mine = all.Where(c => p.Owns(c.WorkingDir)).ToList();
        var nearest = mine.Where(c => ServiceContainer.Contains(c.WorkingDir, vmPath)).Select(c => c.WorkingDir).OrderByDescending(d => d.Length).FirstOrDefault();
        if (nearest == null && !any && ProjectConfig.Split(p.ComposeFiles).Count == 0)
        {
            var mounting = mine.Where(c => c.Inside(vmPath) != null).Select(c => c.WorkingDir).ToHashSet();
            return mine.Where(c => mounting.Contains(c.WorkingDir)).ToList();
        }
        return nearest == null ? mine : mine.Where(c => c.WorkingDir == nearest).ToList();
    }

    /// <summary>Layanan yang berisi kode proyek: yang memasang folder ini, lalu yang dibangun dari Dockerfile, lalu semuanya.</summary>
    public static List<string> Services(IReadOnlyList<ServiceContainer> near, ProjectConfig p, string vmPath)
    {
        var built = p.PortSets.SelectMany(s => s.Guarded ?? new()).Where(g => g.Dockerfile != null).Select(g => g.Name).ToHashSet();
        var code = near.Where(c => c.Inside(vmPath) != null).ToList();
        if (code.Count == 0)
            code = near.Where(c => built.Contains(c.Service)).ToList();
        return (code.Count > 0 ? code : near).Select(c => c.Service).Distinct().ToList();
    }

    /// <summary>Menulis nama container yang punya program ini.</summary>
    public static string WhoHas(IEnumerable<string> containers, string program) =>
        "for c in " + string.Join(" ", containers.Select(Shell.Quote)) + "; do timeout 10 docker exec $c sh -c 'command -v \"$1\"' sh " + Shell.Quote(program) + " >/dev/null 2>&1 </dev/null && echo $c; done; exit 0";

    /// <summary>Menyempitkan pilihan ke layanan yang punya programnya.</summary>
    /// <param name="code">Layanan yang berisi kode proyek.</param>
    /// <param name="having">Container berjalan yang punya programnya.</param>
    public static List<string> Route(List<string> code, IReadOnlyList<ServiceContainer> near, HashSet<string> having)
    {
        var have = near.Where(c => having.Contains(c.Name)).Select(c => c.Service).Distinct().ToList();
        var both = code.Where(have.Contains).ToList();
        if (both.Count > 0)
            return both;
        // Layanan yang mati bisa saja punya programnya. Perintahnya tidak boleh diam-diam pindah ke database.
        bool allRunning = code.All(s => near.Any(c => c.Service == s && c.Running));
        return allRunning && have.Count > 0 ? have : code;
    }

    /// <summary>".\artisan" dari terminal Windows menjadi "./artisan". Argumen lain dibiarkan, karena "App\Models" adalah nama kelas PHP.</summary>
    public static string Argument(string typed) => typed.StartsWith(@".\") || typed.StartsWith(@"..\") ? typed.Replace('\\', '/') : typed;
}
