using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace VmControl;

/// <summary>Layanan di file compose. Namanya adalah nama image, karena container-nya belum tentu ada.</summary>
public record ComposeService(string Image, string Service, bool Built, IReadOnlyList<(string Source, string Inside)> Folders) : ServiceContainer(Image, Service, "", "", Folders);

/// <summary>
/// Container proyek mati atau belum ada: perintahnya berjalan di container sementara dari image yang sama, lalu container itu dihapus.
/// Skrip start, layanan lain, dan port proyek tidak ikut dijalankan.
/// </summary>
public static class TemporaryRun
{
    /// <summary>Penanda container sementara, supaya tidak dikira bagian aplikasi yang sedang berjalan.</summary>
    public const string Label = "vmcontrol.sementara";

    /// <param name="json">Hasil "docker compose config --format json".</param>
    public static List<ComposeService> Read(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (!root.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Object)
            return new();
        var project = root.TryGetProperty("name", out var n) ? n.GetString() : "";
        return services.EnumerateObject().Select(s => new ComposeService(
            s.Value.TryGetProperty("image", out var image) ? image.GetString() : project + "-" + s.Name, s.Name, s.Value.TryGetProperty("build", out _),
            !s.Value.TryGetProperty("volumes", out var volumes) || volumes.ValueKind != JsonValueKind.Array ? [] : volumes.EnumerateArray()
                .Where(v => v.GetProperty("type").GetString() == "bind").Select(v => (v.GetProperty("source").GetString(), v.GetProperty("target").GetString())).ToList())).ToList();
    }

    /// <summary>Layanan yang berisi kode proyek: yang memasang folder ini, lalu yang dibangun dari Dockerfile, lalu semuanya.</summary>
    public static List<string> Candidates(IReadOnlyList<ComposeService> all, string vmPath)
    {
        var code = all.Where(s => s.Inside(vmPath) != null).ToList();
        if (code.Count == 0)
            code = all.Where(s => s.Built).ToList();
        return (code.Count > 0 ? code : all).Select(s => s.Service).ToList();
    }

    /// <summary>Menulis "ADA image" untuk image yang sudah dibuat, dan "PUNYA image" jika program ini ada di dalamnya.</summary>
    /// <param name="program">null jika tidak perlu dicari.</param>
    public static string Look(IEnumerable<string> images, string program) =>
        "for i in " + string.Join(" ", images.Distinct().Select(Shell.Quote)) + "; do docker image inspect \"$i\" >/dev/null 2>&1 || continue; echo \"ADA $i\"\n" +
        (program == null ? "" : "timeout 20 docker run --rm --pull never --network none --label " + Label + "=1 --entrypoint sh \"$i\" -c 'command -v \"$1\"' sh " + Shell.Quote(program) + " >/dev/null 2>&1 </dev/null && echo \"PUNYA $i\"\n") +
        "done; exit 0";

    /// <param name="inside">Folder kerja di container, atau null untuk bawaan image.</param>
    /// <param name="env">Variabel sebagai NAMA=nilai.</param>
    public static List<string> Arguments(string service, string inside, string name, bool tty, IEnumerable<string> command, IEnumerable<string> env = null) =>
        // "env" menggantikan skrip start milik image, dan menjalankan programnya apa adanya.
        new[] { "compose", "--progress", "quiet", "run", "--rm", "--no-deps", "--pull", "never", "--name", name, "--label", Label + "=1", "--entrypoint", "env" }
            .Concat(tty ? [] : ["-T"]).Concat(inside == null ? [] : ["-w", inside]).Concat((env ?? []).SelectMany(v => new[] { "-e", v })).Append(service).Concat(command).ToList();

    /// <summary>File compose tambahan: tanpa init, Ctrl+C tidak menghentikan program yang menjadi proses pertama container.</summary>
    public static string Override(string json, string service) =>
        ComposePorts.AddHosts(ComposePorts.Add("", [service], "    init: true\n"), ComposePorts.Hosts(json).Where(s => s == service));

    /// <summary>Menghapus container-nya setelah perintah ini berakhir dengan cara apa pun, juga saat terminal atau VM Control ditutup.</summary>
    public static string Cleanup(string name) =>
        "(setsid sh -c 'while kill -0 \"$1\" 2>/dev/null; do sleep 2; done; docker rm -f -v \"$2\"' sh $$ " + Shell.Quote(name) + " >/dev/null 2>&1 </dev/null &)";
}
