using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace VmControl;

/// <summary>
/// Melewati perintah yang diulang skrip start container: "php artisan migrate", serta "composer install" dan "npm ci" yang daftar paketnya tidak berubah.
/// PHP dan Node membaca file kecil ini lebih dulu, jadi file proyek dan image-nya tidak berubah.
/// Perintah lewat "docker compose exec" tidak berasal dari proses pertama container, jadi tetap berjalan.
/// </summary>
public static class StartGuard
{
    const string Inside = "/opt/vmcontrol";

    static string Folder(string user) => "/home/" + user + "/.vmcontrol/mulai";

    static string Asset(string name)
    {
        using var r = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name));
        return r.ReadToEnd().Replace("\r", "");
    }

    /// <summary>Menulis file pelewatnya di VM. Boleh dijalankan berulang.</summary>
    public static string Script(string user)
    {
        var dir = Folder(user);
        var files = new[] { ("mulai.php", Asset("mulai.php")), ("mulai.cjs", Asset("mulai.cjs")), ("mulai.ini", "auto_prepend_file=" + Inside + "/mulai.php\n") };
        return string.Join(" && ", files.Select(f => new PortFile(dir + "/" + f.Item1, f.Item2).Script)) + " && chmod -R a+rX " + Shell.Quote(dir);
    }

    /// <summary>Menambahkan pelewatnya ke file tambahan milik PortKeeper, yang boleh kosong.</summary>
    /// <param name="services">Layanan yang dibangun dari Dockerfile proyek, dan NODE_OPTIONS di file compose-nya.</param>
    public static string AddTo(string text, IReadOnlyDictionary<string, string> services, string user, bool migrate, bool install)
    {
        if (text.Length == 0)
            text = "# Dibuat VM Control.\nservices:\n";
        var skip = string.Join(",", new[] { migrate ? "migrasi" : null, install ? "paket" : null }.Where(x => x != null));
        foreach (var (name, node) in services)
        {
            var head = "  " + Quote(name) + ":\n";
            // Titik dua di depan mempertahankan folder setelan PHP bawaan image.
            var body = "    environment:\n      VMCONTROL_LEWATI: \"" + skip + "\"\n      PHP_INI_SCAN_DIR: \":" + Inside + "\"\n" +
                (install ? "      NODE_OPTIONS: " + Quote((node + " --require " + Inside + "/mulai.cjs").Trim()) + "\n" : "") +
                "    volumes:\n      - \"" + Folder(user) + ":" + Inside + ":ro\"\n";
            int at = text.IndexOf("\n" + head, StringComparison.Ordinal);
            text = at < 0 ? text + head + body : text.Insert(at + 1 + head.Length, body);
        }
        return text;
    }

    static string Quote(string text) => JsonSerializer.Serialize(text).Replace("$", "$$");
}
