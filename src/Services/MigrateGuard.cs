using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace VmControl;

/// <summary>
/// Melewati "php artisan migrate" yang dijalankan skrip start container. PHP membaca file kecil ini sebelum menjalankan artisan,
/// jadi file proyek dan image-nya tidak berubah. Perintah lewat "docker compose exec" tidak berasal dari proses pertama container, jadi tetap berjalan.
/// </summary>
public static class MigrateGuard
{
    const string Inside = "/opt/vmcontrol";

    static string Folder(string user) => "/home/" + user + "/.vmcontrol/migrasi";

    /// <summary>Menulis file PHP-nya di VM. Boleh dijalankan berulang.</summary>
    public static string Script(string user)
    {
        var dir = Folder(user);
        using var php = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("cegah-migrasi.php"));
        return new PortFile(dir + "/cegah.php", php.ReadToEnd().Replace("\r", "")).Script + " && " +
            new PortFile(dir + "/cegah.ini", "auto_prepend_file=" + Inside + "/cegah.php\n").Script + " && chmod -R a+rX " + Shell.Quote(dir);
    }

    /// <summary>Menambahkan pencegahnya ke file tambahan milik PortKeeper, yang boleh kosong.</summary>
    /// <param name="services">Layanan yang dibangun dari Dockerfile proyek.</param>
    public static string AddTo(string text, IEnumerable<string> services, string user)
    {
        if (text.Length == 0)
            text = "# Dibuat VM Control.\nservices:\n";
        foreach (var name in services)
        {
            var head = "  " + JsonSerializer.Serialize(name).Replace("$", "$$") + ":\n";
            // Titik dua di depan mempertahankan folder setelan PHP bawaan image.
            var body = "    environment:\n      PHP_INI_SCAN_DIR: \":" + Inside + "\"\n    volumes:\n      - \"" + Folder(user) + ":" + Inside + ":ro\"\n";
            int at = text.IndexOf("\n" + head, StringComparison.Ordinal);
            text = at < 0 ? text + head + body : text.Insert(at + 1 + head.Length, body);
        }
        return text;
    }
}
