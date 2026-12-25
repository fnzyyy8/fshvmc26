using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using VmControl;
using Words = VmControl.T;

static partial class Tests
{
    static string Repo([CallerFilePath] string here = null) => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), ".."));

    static void Languages()
    {
        try
        {
            LanguageBasics();
            TextsComplete();
            XamlKeys();
            NoLooseText("Views", "ViewModels", "Models");
        }
        finally { Lang.Use(Language.Indonesian); }
    }

    static void LanguageBasics()
    {
        Ok(Lang.Parse(null) == Language.Indonesian && Lang.Parse("fr") == Language.Indonesian && Lang.Parse("EN") == Language.English, "kode bahasa yang tidak dikenal berarti Indonesia");
        Ok(Enum.GetValues<Language>().All(l => Lang.Parse(Lang.Code(l)) == l), "kode bahasa bolak-balik sama");
        var old = Path.Combine(Path.GetTempPath(), "vmcontrol-bahasa-" + Guid.NewGuid().ToString("N"), "config.json");
        Directory.CreateDirectory(Path.GetDirectoryName(old));
        try
        {
            File.WriteAllText(old, "{\"Cpus\": 3}");
            Ok(AppConfig.Load(old).Language == "id", "setelan lama tanpa bahasa memakai Indonesia");
        }
        finally { Directory.Delete(Path.GetDirectoryName(old), true); }

        int changes = 0;
        Action count = () => changes++;
        Lang.Changed += count;
        var culture = CultureInfo.CurrentCulture;
        Lang.Use(Language.English);
        Lang.Use(Language.English);
        Ok(changes == 1 && Lang.Current == Language.English, "hanya bahasa yang benar-benar berganti yang diberitahukan");
        Ok(CultureInfo.CurrentCulture.Equals(culture), "budaya Windows tidak ikut berganti, jadi angka untuk VM tetap");
        Ok(Words.Ready == "Ready" && Words.FilesSent("BUKU", 1234) == "BUKU: 1,234 files sent to the VM.", "Inggris: kalimat dan angka");
        Ok(Words.FilesSent("BUKU", 1) == "BUKU: 1 file sent to the VM.", "Inggris: bentuk tunggal");
        Lang.Use(Language.Indonesian);
        Ok(Words.Ready == "Siap" && Words.FilesSent("BUKU", 1234) == "BUKU: 1.234 file dikirim ke VM.", "Indonesia: kalimat dan angka");
        Ok(Words.FilesSent("{0} {x}", 2) == "{0} {x}: 2 file dikirim ke VM.", "kurung kurawal di dalam data tidak dianggap isian");
        Ok(Throws(() => Lang.Text(key: "TidakAda")), "kunci yang tidak ada melempar, bukan menampilkan nama kuncinya");
        Lang.Changed -= count;

        int wrong = 0;
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    if (Words.Ready is not ("Siap" or "Ready"))
                        wrong++;
                }
                catch (Exception) { wrong++; }
            }
        })).ToArray();
        for (int i = 0; i < 2000; i++)
            Lang.Use(i % 2 == 0 ? Language.English : Language.Indonesian);
        stop.Cancel();
        Task.WaitAll(readers);
        Ok(wrong == 0, "teks bisa dibaca dari thread lain selama bahasa berganti");
    }

    static Dictionary<string, string> TextFile(string name)
    {
        var all = new Dictionary<string, string>();
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repo(), "src", "Texts", name)));
        foreach (var p in json.RootElement.EnumerateObject())
            if (!all.TryAdd(p.Name, p.Value.GetString()))
                Ok(false, name + ": kunci ganda " + p.Name);
        return all;
    }

    /// <summary>Nomor isian yang dipakai sebuah kalimat, misalnya "0,1".</summary>
    static string Slots(string text) => string.Join(",", Regex.Matches(text, @"(?<!\{)\{(\d+)").Select(m => m.Groups[1].Value).Distinct().Order());

    static readonly string[] SameEverywhere = { "VM Control", "CPU", "RAM", "RAM %" };
    static readonly Regex Sentence = new Regex(@"\b(yang|tidak|belum|sudah|untuk|dari|dengan|gagal|sedang|selesai|proyek|tekan|buka|pilih|hapus|jalankan|memeriksa|menunggu|periksa|lalu|akan|bisa)\b", RegexOptions.IgnoreCase);

    /// <summary>Teks yang memang bukan kalimat untuk pengguna aplikasi, beserta alasannya.</summary>
    static readonly (string File, string Part, string Why)[] NotForUsers =
    {
        ("CliHost.cs", "BELUM", "jawaban skrip di VM, dibaca kode"),
    };

    static IEnumerable<string> Xaml() => Directory.GetFiles(Path.Combine(Repo(), "src", "Views"), "*.xaml");

    static void XamlKeys()
    {
        var keys = typeof(Words).GetProperties().Select(p => p.Name).ToHashSet();
        var bad = Xaml().SelectMany(f => Regex.Matches(File.ReadAllText(f), @"\{v:Text (\w+)\}").Select(m => m.Groups[1].Value)).Where(k => !keys.Contains(k)).Distinct().ToList();
        Ok(bad.Count == 0, "semua teks di XAML punya kunci " + string.Join(", ", bad));
    }

    /// <summary>Teks yang masih ditulis langsung di kode. Komentar dan skrip di dalam komentar shell tidak dihitung.</summary>
    static void NoLooseText(params string[] folders)
    {
        var found = new List<string>();
        foreach (var folder in folders)
        {
            foreach (var f in Directory.GetFiles(Path.Combine(Repo(), folder == "cli" ? "" : "src", folder), "*.cs"))
                foreach (Match m in Regex.Matches(File.ReadAllText(f), "//[^\n]*|/\\*.*?\\*/|(\"\"\".*?\"\"\"|@\"(?:[^\"]|\"\")*\"|\"(?:[^\"\\\\\n]|\\\\.)*\"|'(?:[^'\\\\]|\\\\.)')", RegexOptions.Singleline))
                {
                    var text = Regex.Replace(m.Groups[1].Value, @"#[^\n]*", "");
                    if (Sentence.IsMatch(text) && !NotForUsers.Any(x => x.File == Path.GetFileName(f) && text.Contains(x.Part)))
                        found.Add(Path.GetFileName(f) + ": " + text);
                }
            if (folder != "Views")
                continue;
            foreach (var f in Xaml())
                foreach (var e in XDocument.Load(f).Descendants().Where(x => x.Name.LocalName != "Boolean"))
                {
                    var texts = e.Attributes().Where(a => a.Name.LocalName is "Text" or "Header" or "ToolTip" or "Content" or "PlaceholderText" or "Title" or "Description").Select(a => a.Value)
                        .Concat(e.Nodes().OfType<XText>().Select(t => t.Value.Trim()));
                    found.AddRange(texts.Where(t => !t.StartsWith('{') && t.Any(char.IsLetter) && !SameEverywhere.Contains(t)).Select(t => Path.GetFileName(f) + ": " + t));
                }
        }
        Ok(found.Count == 0, "tidak ada teks yang tertinggal di " + string.Join(", ", folders) + " (" + found.Count + ")" + string.Concat(found.Select(x => "\n        " + x.Replace("\n", " "))));
    }

    static void TextsComplete()
    {
        var used = new HashSet<string>();
        void check(Type names, string prefix)
        {
            Dictionary<string, string> id = TextFile(prefix + "id.json"), en = TextFile(prefix + "en.json");
            var members = names.GetProperties(BindingFlags.Public | BindingFlags.Static).Where(p => p.PropertyType == typeof(string)).Select(p => (p.Name, Count: 0))
                .Concat(names.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => !m.IsSpecialName && m.ReturnType == typeof(string)).Select(m => (m.Name, Count: m.GetParameters().Length))).ToList();
            foreach (var (file, keys) in new[] { ("id.json", id), ("en.json", en) })
            {
                var missing = members.Select(m => m.Name).Except(keys.Keys).ToList();
                var extra = keys.Keys.Except(members.Select(m => m.Name)).ToList();
                Ok(missing.Count + extra.Count == 0, prefix + file + " sama dengan " + names.Name + ": kurang [" + string.Join(", ", missing) + "], berlebih [" + string.Join(", ", extra) + "]");
                var empty = keys.Where(k => string.IsNullOrWhiteSpace(k.Value)).Select(k => k.Key).ToList();
                Ok(empty.Count == 0, prefix + file + " tidak punya teks kosong " + string.Join(", ", empty));
            }
            var slots = members.Where(m => id.ContainsKey(m.Name) && en.ContainsKey(m.Name))
                .Where(m => Slots(id[m.Name]) != string.Join(",", Enumerable.Range(0, m.Count)) || Slots(en[m.Name]) != Slots(id[m.Name])).Select(m => m.Name).ToList();
            Ok(slots.Count == 0, names.Name + ": isian sama di kedua bahasa " + string.Join(", ", slots));
            var twice = members.Select(m => m.Name).Where(n => !used.Add(n)).ToList();
            Ok(twice.Count == 0, names.Name + ": kunci dipakai sekali " + string.Join(", ", twice));
        }
        check(typeof(Words), "");
    }
}
