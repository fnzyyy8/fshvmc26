using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Lepo.i18n;

namespace VmControl;

public enum Language { Indonesian, English }

/// <summary>
/// Penghubung ke Lepo.i18n; hanya file ini yang mengenal paketnya. Teksnya di file JSON sebelah, satu file tiap bahasa.
/// Paketnya tidak memberi tahu saat bahasa berganti dan diam saja jika kunci tidak ada. Keduanya diurus di sini.
/// Dipakai juga oleh docker.exe, jadi tidak boleh bergantung pada file lain.
/// </summary>
public static class Lang
{
    sealed record Pack(Language Language, CultureInfo Culture, LocalizationSet Texts, HashSet<string> Keys, Filler Filler);

    static readonly Pack[] packs = Load();
    static volatile Pack current = packs[0];

    public static Language Current => current.Language;
    /// <summary>Untuk angka dan tanggal yang dibaca pengguna. Budaya Windows tidak diubah, supaya data untuk VM tetap.</summary>
    public static CultureInfo Culture => current.Culture;
    /// <summary>Dipanggil di thread yang memanggil Use.</summary>
    public static event Action Changed;

    public static void Use(Language language)
    {
        if (current.Language == language)
            return;
        current = packs[(int)language];
        Changed?.Invoke();
    }

    public static Language Parse(string code) => string.Equals(code, "en", StringComparison.OrdinalIgnoreCase) ? Language.English : Language.Indonesian;
    public static string Code(Language language) => language == Language.English ? "en" : "id";

    /// <summary>
    /// Kalimat bernama key, diisi dengan args. Isiannya {0}, {1:N0}, dan {1:?file|files} untuk bentuk tunggal dan jamak.
    /// </summary>
    public static string Text(object[] args = null, [CallerMemberName] string key = null)
    {
        var p = current;
        if (!p.Keys.Contains(key))
            throw new KeyNotFoundException("Teks tidak ada: " + key);
        var text = Fill(p, key, args);
        if (p.Language != Language.English && text.Length > 0)
            origins.AddOrUpdate(text, new Origin(key, args));
        return text;
    }

    static string Fill(Pack p, string key, object[] args)
    {
        string text = p.Texts[key];
        return args == null ? text : string.Format(p.Filler, text, args);
    }

    sealed record Origin(string Key, object[] Args);
    /// <summary>Asal tiap kalimat, selama kalimatnya masih dipakai.</summary>
    static readonly ConditionalWeakTable<string, Origin> origins = new();

    /// <summary>
    /// Kalimat dari Text dalam bahasa Inggris, untuk terminal. Bahasa aplikasinya tidak berubah.
    /// Dikenali dari objeknya, jadi kalimat yang sudah digabung atau dipotong dikembalikan apa adanya.
    /// </summary>
    public static string English(string text) => text != null && origins.TryGetValue(text, out var o)
        ? Fill(packs[(int)Language.English], o.Key, o.Args?.Select(a => a is string s ? English(s) : a).ToArray()) : text;

    static Pack[] Load()
    {
        var builder = new LocalizationBuilder();
        var texts = Enum.GetValues<Language>().Select(l => (Language: l, Culture: CultureInfo.GetCultureInfo(l == Language.English ? "en-US" : "id-ID"), All: Read("." + Code(l) + ".json"))).ToList();
        builder.SetCulture(texts[0].Culture);
        foreach (var t in texts)
            builder.AddLocalization(t.Culture, t.All);
        var provider = builder.Build();
        return texts.Select(t => new Pack(t.Language, t.Culture, provider.GetLocalizationSet(t.Culture, null), t.All.Keys.ToHashSet(), new Filler(t.Culture))).ToArray();
    }

    static Dictionary<string, string> Read(string ending)
    {
        var all = new Dictionary<string, string>();
        var me = Assembly.GetExecutingAssembly();
        foreach (var name in me.GetManifestResourceNames().Where(n => n.StartsWith("texts.", StringComparison.Ordinal) && n.EndsWith(ending, StringComparison.Ordinal)))
        {
            using Stream s = me.GetManifestResourceStream(name);
            using var json = JsonDocument.Parse(s);
            foreach (var p in json.RootElement.EnumerateObject())
                all.Add(p.Name, p.Value.GetString());
        }
        return all;
    }

    sealed class Filler(CultureInfo culture) : IFormatProvider, ICustomFormatter
    {
        public object GetFormat(Type type) => type == typeof(ICustomFormatter) ? this : culture.GetFormat(type);

        public string Format(string format, object arg, IFormatProvider provider)
        {
            if (format != null && format.StartsWith('?'))
                return format[1..].Split('|')[Convert.ToInt64(arg, culture) == 1 ? 0 : 1];
            return arg is IFormattable f ? f.ToString(format, culture) : arg?.ToString() ?? "";
        }
    }
}
