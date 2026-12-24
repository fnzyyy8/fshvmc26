using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>Memilih variabel lingkungan Windows yang perlu diketahui docker di VM.</summary>
public static class ComposeEnvironment
{
    static readonly HashSet<string> Never = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "PATH", "HOME", "SHELL", "USER", "PWD", "DOCKER_HOST", "DOCKER_CONTEXT" };

    // $$ adalah tanda dolar biasa di file compose, jadi hanya dolar berjumlah ganjil yang merujuk variabel.
    static readonly Regex Reference = new Regex(@"(?<!\$)(?:\$\$)*\$\{?([A-Za-z_][A-Za-z0-9_]*)");
    static readonly Regex ListItem = new Regex(@"^[ \t]*-[ \t]+[""']?([A-Za-z_][A-Za-z0-9_]*)[""']?[ \t]*(#.*)?\r?$", RegexOptions.Multiline);

    /// <param name="composeTexts">Isi file compose.</param>
    /// <param name="names">Nama tambahan, misalnya dari -e NAMA.</param>
    public static Dictionary<string, string> Select(IEnumerable<string> composeTexts, IEnumerable<string> names, IReadOnlyDictionary<string, string> windowsEnv)
    {
        // Windows tidak membedakan huruf besar-kecil, sedangkan Linux memakai nama persis seperti di file compose.
        var windows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in windowsEnv)
            windows[v.Key] = v.Value;

        var wanted = composeTexts.SelectMany(t => Reference.Matches(t).Concat(ListItem.Matches(t))).Select(m => m.Groups[1].Value)
            .Concat(names)
            .Concat(windows.Keys.Where(k => k.StartsWith("COMPOSE_", StringComparison.OrdinalIgnoreCase)).Select(k => k.ToUpperInvariant()));
        var result = new Dictionary<string, string>();
        foreach (var name in wanted)
            if (!Never.Contains(name) && windows.TryGetValue(name, out var value))
                result[name] = value;
        if (result.TryGetValue("COMPOSE_FILE", out var files) && files.Contains(';'))
            result.TryAdd("COMPOSE_PATH_SEPARATOR", ";");
        return result;
    }
}
