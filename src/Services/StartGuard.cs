using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace VmControl;

/// <summary>
/// Melewati perintah yang dijalankan skrip start container tanpa diminta: "php artisan migrate" dan "db:seed", serta "composer install" dan "npm ci" yang daftar paketnya tidak berubah.
/// PHP dan Node membaca file kecil ini lebih dulu, jadi file proyek dan image-nya tidak berubah.
/// Perintah lewat "docker compose exec" tidak berasal dari proses pertama container, jadi tetap berjalan. "docker compose run" juga, lihat Off.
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

    /// <summary>Ditambahkan ke "docker compose run", yang selalu diminta pengguna: container itu menjalankan semuanya.</summary>
    public const string Off = Name + "=";
    const string Name = "VMCONTROL_LEWATI";

    /// <summary>Menambahkan pelewatnya ke file tambahan milik PortKeeper, yang boleh kosong.</summary>
    /// <param name="read">Isi Dockerfile dari letaknya di VM, atau "" jika tidak terbaca.</param>
    public static string AddTo(string text, IEnumerable<GuardedService> services, string user, bool migrate, bool install, Func<string, string> read)
    {
        var skip = string.Join(",", new[] { migrate ? "migrasi" : null, install ? "paket" : null }.Where(x => x != null));
        foreach (var s in services)
        {
            var image = s.Dockerfile == null ? "" : read(s.Dockerfile);
            // Nilai dari Dockerfile akan hilang jika ditimpa di sini, jadi layanan itu tidak dijaga lewat jalan tersebut.
            var php = s.Php == null && image.Contains("PHP_INI_SCAN_DIR") ? null : s.Php + ":" + Inside; // titik dua di depan mempertahankan folder bawaan image
            var node = !install || s.Node == null && image.Contains("NODE_OPTIONS") ? null : (s.Node + " --require " + Inside + "/mulai.cjs").Trim();
            if (php == null && node == null)
                continue;
            text = ComposePorts.Add(text, [s.Name], "    environment:\n      " + Name + ": \"" + skip + "\"\n" +
                (php == null ? "" : "      PHP_INI_SCAN_DIR: " + Quote(php) + "\n") +
                (node == null ? "" : "      NODE_OPTIONS: " + Quote(node) + "\n") +
                "    volumes:\n      - \"" + Folder(user) + ":" + Inside + ":ro\"\n");
        }
        return text;
    }

    static string Quote(string text) => JsonSerializer.Serialize(text).Replace("$", "$$");
}
