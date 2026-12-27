using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace VmControl;

public record ReportFile(string Name, string Text);

/// <summary>
/// Isi laporan diagnosa. Rahasia disamarkan di sini, di satu tempat, untuk semua file.
/// Keluaran perintah tidak ikut, karena bisa memuat kode proyek dan isi .env.
/// </summary>
public class DiagnosticReport
{
    const string Hidden = "******", Name = "[\\w-]*(?:pass|pwd|secret|token|key|credential|dsn|auth|salt)[\\w-]*";
    const int MaxLog = 2_000_000, MaxEnv = 1_000_000;

    static readonly (Regex Find, string Put)[] Patterns =
    {
        (new Regex("-----BEGIN [A-Z ]*PRIVATE KEY-----.*?(?:-----END [A-Z ]*PRIVATE KEY-----|\\z)", RegexOptions.Singleline), Hidden),
        (new Regex(@"(\bdocker login\b)[^\n]*"), "$1 " + Hidden),
        (new Regex(@"\b(?:Bearer|Basic)\s+[^\s""',]+", RegexOptions.IgnoreCase), Hidden),
        (new Regex(@"\b(?:gh[a-z]_[A-Za-z0-9]{20,}|github_pat_\w+|glpat-[\w-]+|AKIA[0-9A-Z]{16}|eyJ[\w-]+\.[\w.-]+)"), Hidden),
        (new Regex("(" + Name + "\"?\\s*[=:]\\s*)(?:\"[^\"\\n]*\"|'[^'\\n]*'|[^\\s,;]+)", RegexOptions.IgnoreCase), "$1" + Hidden),
        (new Regex("(--" + Name + "\\s+)[^\\s-][^\\s]*", RegexOptions.IgnoreCase), "$1" + Hidden)
    };

    readonly List<string> secrets;
    readonly List<(Regex Find, string Put)> places = new List<(Regex, string)>();

    public DiagnosticReport(AppConfig config)
    {
        secrets = config.Projects.SelectMany(p => EnvValues(p.WindowsDir)).Distinct().OrderByDescending(v => v.Length).ToList();
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        places.Add((new Regex(Regex.Escape(profile).Replace(@"\\", @"[\\/]+"), RegexOptions.IgnoreCase), "%USERPROFILE%"));
        foreach (var (name, put) in new[] { (Environment.UserName, "%USERNAME%"), (Environment.MachineName, "%COMPUTERNAME%") })
            if (name.Length > 3)
                places.Add((new Regex(@"(?<!\w)" + Regex.Escape(name) + @"(?!\w)", RegexOptions.IgnoreCase), put));
    }

    /// <summary>Isi .env proyek, termasuk baris yang dimatikan. Kata dan angka biasa tidak ikut, supaya lognya tetap terbaca.</summary>
    static IEnumerable<string> EnvValues(string dir)
    {
        var values = new List<string>();
        try
        {
            foreach (var file in new DirectoryInfo(dir).EnumerateFiles(".env*").Where(f => f.Length < MaxEnv))
                foreach (Match m in Regex.Matches(File.ReadAllText(file.FullName), @"^[ \t#]*(?:export\s+)?([\w.-]+)[ \t]*=[ \t]*(?:""([^""\n]*)""|'([^'\n]*)'|([^\n#]*))", RegexOptions.Multiline))
                {
                    var value = (m.Groups[2].Value + m.Groups[3].Value + m.Groups[4].Value).Trim();
                    bool secret = Regex.IsMatch(m.Groups[1].Value, Name, RegexOptions.IgnoreCase);
                    if (secret ? value.Length > 3 : value.Length > 5 && !Regex.IsMatch(value, @"^(?:[a-z]+|[\d.:]+)\z"))
                        values.Add(value);
                }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException) { }
        return values;
    }

    public string Mask(string text)
    {
        foreach (var secret in secrets)
            text = text.Replace(secret, Hidden, StringComparison.OrdinalIgnoreCase);
        text = DockerInfo.MaskText(text);
        foreach (var (find, put) in Patterns.Concat(places))
            text = find.Replace(text, put);
        return text;
    }

    /// <summary>Hanya kalimat aplikasi sendiri: baris menjorok adalah keluaran perintah, dan baris tanpa jam adalah sambungannya.</summary>
    static string OwnLines(string log) => string.Join("\n", log.Split('\n').Select(l => l.TrimEnd('\r')).Where(l => Regex.IsMatch(l, @"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d  \S")));

    static string Tail(string path)
    {
        if (!File.Exists(path))
            return "";
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (f.Length > MaxLog)
            f.Seek(-MaxLog, SeekOrigin.End);
        using var r = new StreamReader(f, Encoding.UTF8);
        return r.ReadToEnd();
    }

    public List<ReportFile> Files(AppState app, string state, IEnumerable<CheckResult> checks)
    {
        var c = app.Config;
        var summary = T.ReportSummary(AppRelease.Version, RuntimeInformation.OSDescription, Environment.ProcessorCount, Desktop.MemoryMb, c.Cpus, c.MemoryMb, c.Projects.Count, state)
            + "\n\n" + string.Join("\n", app.Status.Containers.Select(x => x.Name + "  " + x.Image + "  " + x.Status)
            .Concat(app.Ports.Where(p => p.Problem != null).Select(p => p.Problem)));
        var files = new List<ReportFile>
        {
            new ReportFile("ringkasan.txt", summary),
            new ReportFile("pemeriksaan-laptop.txt", string.Join("\n", checks.Select(x => (x.Ok ? "[ok] " : "[!!] ") + x.Name + ": " + x.Message))),
            new ReportFile("aplikasi.log", OwnLines(Tail(app.LogFile))),
            new ReportFile("booting.log", app.Qemu.ReadConsole(MaxLog))
        };
        return files.Where(f => f.Text.Length > 0).Select(f => f with { Text = Mask(f.Text) }).ToList();
    }

    public static void Save(string path, IEnumerable<ReportFile> files)
    {
        using var stream = File.Create(path);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Create);
        foreach (var f in files)
            using (var w = new StreamWriter(zip.CreateEntry(f.Name).Open(), new UTF8Encoding(false)))
                w.Write(f.Text);
    }
}
