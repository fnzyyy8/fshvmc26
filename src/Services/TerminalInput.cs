using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>Argumen dan variabel dari terminal Windows untuk perintah vmc: path Windows menjadi path di tempat perintahnya berjalan, dan variabel yang dikenal proyek ikut dibawa.</summary>
public static class TerminalInput
{
    /// <summary>Diisi skrip "vmc" untuk Git Bash: argumennya apa adanya, jadi path Windows bisa berbentuk /c/folder.</summary>
    public const string GitBash = "VMC_GIT_BASH";

    /// <summary>
    /// Git Bash mengubah "/etc/hosts" menjadi "C:/Program Files/Git/etc/hosts" sebelum vmc.exe menerimanya. Git Bash menemukan file tanpa .exe ini lebih dulu,
    /// sedangkan cmd dan PowerShell tetap menjalankan vmc.exe.
    /// </summary>
    public const string GitBashScript = "#!/bin/sh\nMSYS_NO_PATHCONV=1 MSYS2_ARG_CONV_EXCL='*' " + GitBash + "=1 exec \"${0%/*}/vmc.exe\" \"$@\"\n";

    public static bool FromGitBash(IReadOnlyDictionary<string, string> windowsEnv) => windowsEnv != null && windowsEnv.ContainsKey(GitBash);

    /// <summary>"/c/folder" dari Git Bash menjadi "C:/folder". Path lain dibiarkan.</summary>
    public static string Drive(string typed) => Regex.IsMatch(typed, "^/[A-Za-z](/|$)") ? char.ToUpperInvariant(typed[1]) + ":/" + (typed.Length > 3 ? typed.Substring(3) : "") : typed;

    /// <summary>
    /// ".\artisan" menjadi "./artisan". Path absolut di folder proyek, juga di "--opsi=C:\..." dan "NAMA=C:\...", menjadi path di tempat perintahnya berjalan.
    /// Argumen lain dibiarkan, karena "App\Models" adalah nama kelas PHP.
    /// </summary>
    /// <param name="place">Path VM menjadi path di container, atau null jika tidak terlihat dari sana.</param>
    public static string Argument(string typed, ProjectConfig p, Func<string, string> place, bool gitBash)
    {
        // Ekornya bukan bagian dari path: "tes.py::nama_tes" dan "a.php:12".
        var m = Regex.Match(typed, @"^(?<awal>-{0,2}[A-Za-z_][\w.-]*=)?(?<path>(?:[A-Za-z]:[\\/]|/[A-Za-z](?=/|$)).*?)(?<ekor>::.*|(?::\d+){1,2})?$", RegexOptions.Singleline);
        if (!m.Success || !gitBash && m.Groups["path"].Value[0] == '/')
            return ServicePicker.Argument(typed);
        var path = Drive(m.Groups["path"].Value);
        if (ProjectFinder.ToVm(p, path) is not string vm || place(vm) is not string there)
            return typed;
        return m.Groups["awal"].Value + there + (path[^1] is '/' or '\\' && !there.EndsWith('/') ? "/" : "") + m.Groups["ekor"].Value;
    }

    /// <summary>Nama atau path programnya, dengan garis miring Linux, supaya path tidak dicari sebagai nama program.</summary>
    public static string Program(string typed) => typed.Replace('\\', '/');

    /// <summary>Nilai "-e NAMA=nilai" atau "-e NAMA", sebagai NAMA=nilai.</summary>
    public static string Variable(string typed, IReadOnlyDictionary<string, string> windowsEnv)
    {
        int eq = typed.IndexOf('=');
        var name = eq < 0 ? typed : typed.Substring(0, eq);
        if (!Regex.IsMatch(name, @"^[A-Za-z_][A-Za-z0-9_]*\z"))
            throw new InvalidOperationException(T.VmcOption("-e " + name));
        if (eq >= 0)
            return typed;
        return name + "=" + (windowsEnv?.FirstOrDefault(e => e.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value ?? throw new InvalidOperationException(T.VmcNoVariable(name)));
    }

    /// <summary>Selalu dikenal, walaupun tidak ditulis di file .env.</summary>
    static readonly string[] Common = ["APP_ENV", "NODE_ENV", "CI", "XDEBUG_MODE"];

    /// <summary>Selalu ada di terminal Windows atau Git Bash, atau berisi path Windows. Hanya dikirim jika diminta lewat -e.</summary>
    static readonly HashSet<string> Terminal = new(StringComparer.OrdinalIgnoreCase)
    {
        "PATH", "HOME", "SHELL", "USER", "USERNAME", "LOGNAME", "HOSTNAME", "PWD", "OLDPWD", "TMP", "TEMP", "TMPDIR", "LANG", "TERM", "OS", "EDITOR",
        "DOCKER_HOST", "DOCKER_CONTEXT", "NODE_OPTIONS", "PHP_INI_SCAN_DIR"
    };

    static readonly Regex Line = new(@"^[ \t]*(?:export[ \t]+)?([A-Za-z_][A-Za-z0-9_]*)[ \t]*=[ \t]*(.*?)[ \t]*\r?$", RegexOptions.Multiline);

    /// <summary>
    /// Variabel terminal yang namanya ada di file .env* proyek, sebagai NAMA=nilai. Yang nilainya sama dengan di .env dilewati:
    /// sebagian IDE mengisi terminal dari file itu, dan nilainya tidak boleh mengalahkan yang ditetapkan container.
    /// </summary>
    /// <param name="typed">Yang sudah ditulis lewat -e.</param>
    public static List<string> Variables(ProjectConfig p, string cwd, IReadOnlyDictionary<string, string> windowsEnv, IEnumerable<string> typed)
    {
        var windows = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in windowsEnv ?? new Dictionary<string, string>())
            windows[v.Key] = v.Value;
        var names = Common.ToHashSet(StringComparer.Ordinal);
        var same = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in new[] { p.WindowsDir, cwd }.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).SelectMany(d => Directory.EnumerateFiles(d, ".env*")))
        {
            string text;
            try
            {
                text = File.ReadAllText(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; } // sedang dikunci program lain
            foreach (Match m in Line.Matches(text))
            {
                names.Add(m.Groups[1].Value);
                if (Path.GetFileName(file) == ".env" && windows.TryGetValue(m.Groups[1].Value, out var now) && now == m.Groups[2].Value.Trim('"', '\''))
                    same.Add(m.Groups[1].Value);
            }
        }
        var given = typed.Select(t => t.Substring(0, t.IndexOf('='))).ToHashSet(StringComparer.Ordinal);
        return names.Where(n => !Terminal.Contains(n) && !same.Contains(n) && !given.Contains(n) && windows.ContainsKey(n)).Order(StringComparer.Ordinal).Select(n => n + "=" + windows[n]).ToList();
    }
}
