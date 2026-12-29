using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>"vmc langs": bahasa pemrograman yang ada di VM dan di container proyek. Programnya sungguh dijalankan, jadi yang rusak ketahuan.</summary>
public static class LanguageCheck
{
    /// <summary>Nama, lalu perintah yang menulis versinya. Yang pertama ada dan berhasil dipakai.</summary>
    static readonly (string Name, string[] Commands)[] Languages =
    [
        ("PHP", ["php --version"]), ("Node.js", ["node --version"]), ("TypeScript", ["tsc --version"]), ("Deno", ["deno --version"]), ("Bun", ["bun --version"]),
        ("Python", ["python3 --version", "python --version"]), ("Java", ["javac -version", "java -version"]), ("Kotlin", ["kotlinc -version"]), ("Scala", ["scala -version"]),
        ("Go", ["go version"]), ("Rust", ["rustc --version"]), ("C", ["gcc --version", "clang --version"]), ("C++", ["g++ --version", "clang++ --version"]),
        // Image yang hanya berisi runtime .NET tidak bisa menjawab --version.
        (".NET", ["dotnet --version", "dotnet --list-runtimes"]),
        ("Ruby", ["ruby --version"]), ("Perl", ["perl -v"]), ("Lua", ["lua -v"]), ("R", ["R --version"]), ("Julia", ["julia --version"]), ("Dart", ["dart --version"]),
        ("Swift", ["swift --version"]), ("Elixir", ["elixir --short-version"]), ("Haskell", ["ghc --numeric-version"])
    ];

    /// <summary>Untuk sh apa pun, juga di image tanpa coreutils. Satu baris tiap bahasa: nama, OK atau RUSAK, dan keluarannya.</summary>
    public static string Script { get; } = new StringBuilder("set -f\nt=; command -v timeout >/dev/null 2>&1 && t='timeout 20'\n" +
        "look() { n=$1; shift; s=; for c in \"$@\"; do command -v \"${c%% *}\" >/dev/null 2>&1 || continue; if v=$($t $c 2>&1 </dev/null); then s=OK; break; else s=RUSAK; fi; done\n" +
        "test -z \"$s\" || { set -- $v; printf '%s\\t%s\\t%s\\n' \"$n\" \"$s\" \"$*\"; }; }\n")
        .AppendJoin("\n", Languages.Select(l => "look " + string.Join(" ", l.Commands.Prepend(l.Name).Select(Shell.Quote)))).Append("\nexit 0").ToString();

    /// <summary>Versi tiap bahasa, atau "broken" jika programnya ada tetapi tidak bisa berjalan.</summary>
    public static Dictionary<string, string> Read(string text) => text.Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(f => f.Length == 3)
        .GroupBy(f => f[0]).ToDictionary(g => g.Key, g => g.First()[1] != "OK" ? "broken" : Regex.Match(g.First()[2], @"\d+(\.\d+)+") is { Success: true } m ? m.Value : "yes");

    /// <summary>Satu baris tiap bahasa yang ada, satu kolom tiap tempat.</summary>
    public static string Table(IReadOnlyList<(string Place, Dictionary<string, string> Found)> all)
    {
        var rows = Languages.Where(l => all.Any(a => a.Found.ContainsKey(l.Name))).Select(l => all.Select(a => a.Found.GetValueOrDefault(l.Name, "-")).Prepend(l.Name).ToArray())
            .Prepend(all.Select(a => a.Place).Prepend("LANGUAGE").ToArray()).ToList();
        var width = rows[0].Select((_, i) => rows.Max(r => r[i].Length) + 3).ToList();
        return string.Concat(rows.Select(r => "\n  " + string.Concat(r.Select((x, i) => x.PadRight(width[i]))).TrimEnd()));
    }

    public static List<string> Missing(IReadOnlyList<(string Place, Dictionary<string, string> Found)> all) =>
        Languages.Select(l => l.Name).Where(n => !all.Any(a => a.Found.ContainsKey(n))).ToList();
}
