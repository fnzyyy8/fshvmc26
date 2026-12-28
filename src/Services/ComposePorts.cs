using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VmControl;

/// <param name="Published">0 jika tidak bisa dialihkan: dipilih Docker sendiri, berupa rentang, atau bukan TCP.</param>
/// <param name="Json">Isian aslinya, supaya alamat, mode, dan rinciannya tidak berubah.</param>
public record ComposePort(string Service, int Published, string Json);

/// <summary>Port di file compose, dan file tambahan yang menggantinya tanpa menyentuh file milik pengguna.</summary>
public static class ComposePorts
{
    /// <param name="json">Hasil "docker compose config --format json".</param>
    public static List<ComposePort> Parse(string json)
    {
        var all = new List<ComposePort>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Object)
            return all;
        foreach (var s in services.EnumerateObject())
            if (s.Value.TryGetProperty("ports", out var ports) && ports.ValueKind == JsonValueKind.Array)
                foreach (var p in ports.EnumerateArray())
                {
                    bool tcp = !p.TryGetProperty("protocol", out var protocol) || protocol.GetString() == "tcp";
                    var published = p.TryGetProperty("published", out var value) ? value.ToString() : "";
                    all.Add(new ComposePort(s.Name, tcp && int.TryParse(published, out int n) && n > 0 ? n : 0, p.GetRawText()));
                }
        return all;
    }

    /// <summary>Layanan yang menjalankan kode proyek: dibangun dari Dockerfile, atau perintahnya menyebut artisan, composer, atau npm. Image jadi seperti database dibiarkan.</summary>
    public static List<GuardedService> Guarded(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var all = new List<GuardedService>();
        if (!doc.RootElement.TryGetProperty("services", out var services) || services.ValueKind != JsonValueKind.Object)
            return all;
        foreach (var s in services.EnumerateObject())
        {
            bool built = s.Value.TryGetProperty("build", out var build) && build.ValueKind == JsonValueKind.Object;
            if (!built && !new[] { "command", "entrypoint" }.Any(k => s.Value.TryGetProperty(k, out var c) && Regex.IsMatch(c.ToString(), @"\b(artisan|composer|npm)\b")))
                continue;
            bool hasEnv = s.Value.TryGetProperty("environment", out var env) && env.ValueKind == JsonValueKind.Object;
            string value(string name) => hasEnv && env.TryGetProperty(name, out var v) && v.ValueKind != JsonValueKind.Null ? v.ToString() : null;
            string field(string name) => built && build.TryGetProperty(name, out var v) ? v.ToString() : null;
            var file = field("dockerfile") ?? "Dockerfile";
            all.Add(new GuardedService
            {
                Name = s.Name,
                Node = value("NODE_OPTIONS"),
                Php = value("PHP_INI_SCAN_DIR"),
                Dockerfile = !built ? null : file.StartsWith('/') ? file : (field("context") ?? "").TrimEnd('/') + "/" + file
            });
        }
        return all;
    }

    /// <summary>Nama laptop Windows dilihat dari container, seperti di Docker Desktop.</summary>
    public const string WindowsHost = "host.docker.internal";

    /// <summary>Layanan yang bisa diberi alamat WindowsHost. Yang sudah menetapkannya sendiri, atau memakai jaringan milik container lain, dibiarkan.</summary>
    public static List<string> Hosts(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("services", out var services) && services.ValueKind == JsonValueKind.Object
            ? services.EnumerateObject().Where(s => !(s.Value.TryGetProperty("network_mode", out var mode) && mode.ValueKind == JsonValueKind.String) &&
                !(s.Value.TryGetProperty("extra_hosts", out var hosts) && Names(hosts).Contains(WindowsHost))).Select(s => s.Name).ToList() : new List<string>();
    }

    // Tergantung versi compose: ["nama=alamat"], ["nama:alamat"], atau {"nama": "alamat"}.
    static IEnumerable<string> Names(JsonElement hosts) => hosts.ValueKind switch
    {
        JsonValueKind.Array => hosts.EnumerateArray().Select(h => h.ToString().Split('=', ':')[0].Trim()).ToList(),
        JsonValueKind.Object => hosts.EnumerateObject().Select(h => h.Name).ToList(),
        _ => new List<string>()
    };

    /// <summary>Menambahkan alamat WindowsHost ke file tambahan, yang boleh kosong.</summary>
    public static string AddHosts(string text, IEnumerable<string> services) => Add(text, services, "    extra_hosts:\n      - \"" + WindowsHost + ":" + SeedIso.Host + "\"\n");

    /// <summary>Menambahkan isian yang sama ke beberapa layanan di file tambahan, yang boleh kosong.</summary>
    public static string Add(string text, IEnumerable<string> services, string body)
    {
        if (text.Length == 0)
            text = "# Dibuat VM Control.\nservices:\n";
        foreach (var name in services)
        {
            var head = "  " + JsonSerializer.Serialize(name).Replace("$", "$$") + ":\n";
            int at = text.IndexOf("\n" + head, StringComparison.Ordinal);
            text = at < 0 ? text + head + body : text.Insert(at + 1 + head.Length, body);
        }
        return text;
    }

    /// <summary>Port yang diminta, tanpa duplikat.</summary>
    public static List<int> Asked(IEnumerable<ComposePort> ports) => ports.Select(p => p.Published).Where(p => p > 0).Distinct().Order().ToList();

    /// <param name="map">Port yang diminta dan penggantinya.</param>
    /// <returns>Isi file tambahan, atau "" jika tidak ada yang dialihkan.</returns>
    public static string Override(IEnumerable<ComposePort> ports, IReadOnlyDictionary<int, int> map)
    {
        var text = new StringBuilder();
        // "!override" mengganti seluruh daftar, jadi port lain di layanan yang sama harus ikut ditulis.
        foreach (var service in ports.GroupBy(p => p.Service).Where(g => g.Any(p => map.ContainsKey(p.Published))))
        {
            text.Append("  " + JsonSerializer.Serialize(service.Key) + ":\n    ports: !override\n");
            foreach (var p in service)
                text.Append("      - " + (map.TryGetValue(p.Published, out int now) ? With(p.Json, now) : Flat(p.Json)) + "\n");
        }
        // Dolar yang tersisa sudah berupa teks biasa, jadi tidak boleh dibaca sebagai variabel lagi.
        return text.Length == 0 ? "" : "# Dibuat VM Control. Isinya diganti setiap kali port berubah.\nservices:\n" + text.ToString().Replace("$", "$$");
    }

    static string With(string json, int published)
    {
        var fields = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        fields["published"] = JsonSerializer.SerializeToElement(published.ToString());
        return JsonSerializer.Serialize(fields);
    }

    static string Flat(string json) => JsonSerializer.Serialize(JsonSerializer.Deserialize<JsonElement>(json));
}
