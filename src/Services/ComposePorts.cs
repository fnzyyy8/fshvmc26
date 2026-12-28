using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;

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

    /// <summary>Layanan yang dibangun dari Dockerfile proyek, bukan image jadi seperti database.</summary>
    public static List<string> Built(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.TryGetProperty("services", out var services) && services.ValueKind == JsonValueKind.Object
            ? services.EnumerateObject().Where(s => s.Value.TryGetProperty("build", out _)).Select(s => s.Name).ToList() : new List<string>();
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
