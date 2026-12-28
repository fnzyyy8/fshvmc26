using System;
using System.IO;
using System.Text.Json;

namespace VmControl;

/// <summary>Teks docker.exe. Terpisah dari T, supaya docker.exe tidak membawa teks seluruh aplikasi.</summary>
public static partial class CliText
{
    /// <summary>Bahasa yang dipilih di VM Control. Setelan yang tidak ada, rusak, atau terkunci berarti Indonesia: perintahnya harus tetap jalan.</summary>
    public static Language FromConfig(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var json = JsonDocument.Parse(file);
            foreach (var p in json.RootElement.EnumerateObject())
                if (p.Name.Equals("Language", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
                    return Lang.Parse(p.Value.GetString());
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is InvalidOperationException || e is ArgumentException || e is NotSupportedException) { }
        return Language.Indonesian;
    }

    public static string CliCannotRun(string message) => Lang.Text([message]);
    public static string CliUnreachable(string message) => Lang.Text([message]);
    public static string CliNotRunning => Lang.Text();
    public static string CliOpening => Lang.Text();
    public static string CliNotReady => Lang.Text();
    public static string CliYesNo => Lang.Text();
    public static string CliConnectionLost => Lang.Text();
    public static string CliNumber(int last) => Lang.Text([last]);
    public static string VmcUsage => Lang.Text();
}
