using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>
/// Isi file compose secara ringkas, dibaca di Windows sebelum proyeknya ada di VM. Hanya untuk ditampilkan:
/// yang tidak pasti dilewati, dan port yang sebenarnya tetap dibaca docker sebelum container dibuat.
/// </summary>
/// <param name="Services">Container yang akan berjalan, tanpa yang memakai profil.</param>
/// <param name="Broken">Tidak ada yang bisa dijalankan.</param>
public record ComposeLook(List<string> Files, int Services, List<int> Ports, bool Broken)
{
    public static readonly string[] Names = { "compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml" };
    public static readonly string[] OverrideNames = { "compose.override.yaml", "compose.override.yml", "docker-compose.override.yaml", "docker-compose.override.yml" };

    /// <summary>File compose di folder ini, yang utama dulu. Kosong jika tidak ada.</summary>
    public static List<string> FilesIn(string dir)
    {
        var main = Names.Select(n => Path.Combine(dir, n)).FirstOrDefault(File.Exists);
        return main == null ? new List<string>() : OverrideNames.Select(n => Path.Combine(dir, n)).Where(File.Exists).Prepend(main).ToList();
    }

    /// <returns>null jika tidak ada file compose di folder ini.</returns>
    public static ComposeLook At(string dir)
    {
        var files = FilesIn(dir);
        if (files.Count == 0)
            return null;
        var env = Env(Path.Combine(dir, ".env"));
        var services = new Dictionary<string, Service>();
        bool includes = false;
        foreach (var f in files)
            includes |= Read(File.ReadAllLines(f), env, services);
        var running = services.Values.Where(s => !s.HasProfile).ToList();
        return new ComposeLook(files, running.Count, running.SelectMany(s => s.Ports).Distinct().Order().ToList(), services.Count == 0 && !includes);
    }

    class Service
    {
        public bool HasProfile;
        public readonly List<int> Ports = new List<int>();
    }

    /// <returns>true jika ada file lain yang disertakan.</returns>
    static bool Read(string[] lines, Dictionary<string, string> env, Dictionary<string, Service> services)
    {
        bool includes = false, inServices = false;
        int nameAt = -1, keyAt = -1, portsAt = -1; // indentasi nama layanan, isinya, dan "ports:" yang sedang dibaca
        Service now = null;
        string published = null;
        bool udp = false;
        void flush()
        {
            if (published != null && !udp)
                Add(now, published, env);
            published = null;
            udp = false;
        }
        foreach (var raw in lines)
        {
            var line = Regex.Replace(raw, @"(^|\s)#.*$", "").TrimEnd();
            var text = line.TrimStart();
            if (text.Length == 0)
                continue;
            int at = line.Length - text.Length;
            if (at == 0 && !text.StartsWith('-'))
            {
                flush();
                inServices = Regex.IsMatch(text, @"^[""']?services[""']?\s*:");
                includes |= Regex.IsMatch(text, @"^include\s*:");
                now = null;
                nameAt = portsAt = -1;
                continue;
            }
            if (!inServices)
                continue;
            if (portsAt >= 0 && (at > portsAt || at == portsAt && text.StartsWith('-')))
            {
                if (text.StartsWith('-'))
                {
                    flush();
                    text = text.Substring(1).Trim();
                    if (!Regex.IsMatch(text, @"^[a-z_]+\s*:\s"))
                    {
                        Short(now, text, env);
                        continue;
                    }
                }
                if (Regex.Match(text, @"^published\s*:\s*(.+)$") is { Success: true } p)
                    published = p.Groups[1].Value;
                udp |= Regex.IsMatch(text, @"^protocol\s*:\s*[""']?udp");
                continue;
            }
            flush();
            portsAt = -1;
            if (nameAt < 0)
                nameAt = at;
            if (at == nameAt)
            {
                var name = text.Split(':')[0].Trim().Trim('"', '\'');
                if (!services.TryGetValue(name, out now))
                    services[name] = now = new Service();
                keyAt = -1;
                continue;
            }
            if (keyAt < 0)
                keyAt = at;
            if (at != keyAt || now == null)
                continue;
            now.HasProfile |= text.StartsWith("profiles:");
            if (Regex.Match(text, @"^ports\s*:\s*(.*)$") is { Success: true } ports)
            {
                portsAt = at;
                if (ports.Groups[1].Value.StartsWith('[') && !ports.Groups[1].Value.Contains('{', System.StringComparison.Ordinal) || ports.Groups[1].Value.Contains("${"))
                    foreach (var item in ports.Groups[1].Value.Trim('[', ']').Split(','))
                        Short(now, item.Trim(), env);
            }
        }
        flush();
        return includes;
    }

    /// <summary>Bentuk "127.0.0.1:8000:80/tcp".</summary>
    static void Short(Service s, string item, Dictionary<string, string> env)
    {
        var text = Fill(item.Trim('"', '\''), env);
        if (text == null || text.EndsWith("/udp") || text.Contains('['))
            return;
        var parts = text.Split(':');
        if (parts.Length > 1)
            Add(s, parts[^2], env);
    }

    static void Add(Service s, string published, Dictionary<string, string> env)
    {
        if (int.TryParse(Fill(published.Trim('"', '\''), env), out int n) && n is > 0 and < 65536)
            s.Ports.Add(n);
    }

    /// <summary>Mengisi variabel dari .env. null jika ada yang tidak diketahui.</summary>
    static string Fill(string text, Dictionary<string, string> env)
    {
        bool unknown = false;
        var filled = Regex.Replace(text, @"\$(?:\{(\w+)(?::?-([^}]*))?\}|(\w+))", m =>
        {
            if (env.TryGetValue(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value, out var value) && value.Length > 0)
                return value;
            unknown |= !m.Groups[2].Success;
            return m.Groups[2].Value;
        });
        return unknown ? null : filled;
    }

    static Dictionary<string, string> Env(string path)
    {
        var all = new Dictionary<string, string>();
        if (File.Exists(path))
            foreach (Match m in Regex.Matches(File.ReadAllText(path), @"^[ \t]*(?:export[ \t]+)?(\w+)[ \t]*=[ \t]*[""']?([^""'#\r\n]*)", RegexOptions.Multiline))
                all[m.Groups[1].Value] = m.Groups[2].Value.Trim();
        return all;
    }
}
