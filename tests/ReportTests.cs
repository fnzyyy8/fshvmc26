using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VmControl;

/// <summary>Laporan diagnosa: berguna untuk mencari penyebab, tanpa rahasia dan tanpa kode proyek.</summary>
static partial class Tests
{
    static async Task ReportSuite()
    {
        var dir = TempDir();
        try
        {
            var project = Directory.CreateDirectory(Path.Combine(dir, "Toko")).FullName;
            File.WriteAllText(Path.Combine(project, ".env"), "APP_ENV=production\nDB_PASSWORD='kucing-oren'\nexport API_TOKEN=tkn123 # catatan\nCATATAN=Gudang-Nomor-7\nMODE=docker\n#LAMA_SECRET=rahasialama\n");
            File.WriteAllText(Path.Combine(project, "index.php"), "<?php kode_proyek();");
            var c = AppConfig.Load(Path.Combine(dir, "data", "config.json"));
            c.SshPort = 1;
            c.QemuDir = dir;
            FakeDisk(dir);
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = project, VmDir = "/home/dev/toko", AutoSync = false });
            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var lines = new[]
            {
                "Docker siap dipakai.",
                "Gagal: kucing-oren ditolak",
                "Token tkn123 dan catatan Gudang-Nomor-7",
                "nilai lama rahasialama",
                "mysql://root:sandiurl@db/toko",
                "docker login -u saya -p sandilogin registry.contoh",
                "run --password sandispasi -e APP_KEY=base64kunci x",
                "{\"auth\": \"c2FuZGlhdXRo\", \"password\":\"sandijson\"}",
                "Authorization: Bearer pembawa.token.panjang",
                "ghp_abcdefghijklmnopqrstuvwxyz0123456789 github_pat_11ABCDEFG0abcdefghijkl",
                "Folder " + profile + @"\Proyek\Toko dan " + profile.Replace('\\', '/') + "/lain",
                "  <?php kode_proyek();"
            };
            File.WriteAllText(Path.Combine(c.DataDir, "app.log"), string.Concat(lines.Select(l => "2026-12-27 10:00:00  " + l + "\r\n")) + "sambungan ISI_DARI_ENV\r\n2026-12-27 10:00:01  Baris terakhir\r\n");
            File.WriteAllText(Path.Combine(dir, "vm", "console.log"), "[ 1.0] Linux version 6.8\n-----BEGIN OPENSSH PRIVATE KEY-----\nISIKUNCIPRIBADI\n-----END OPENSSH PRIVATE KEY-----\ncloud-init selesai kucing-oren\n");
            File.WriteAllText(Path.Combine(dir, "vm", "id_ed25519"), "ISIKUNCIPRIBADI");

            var ui = new FakeDialogs { Answer = true, SaveTo = Path.Combine(dir, "laporan.zip") };
            var app = new AppState(c, ui);
            var guide = new GuideViewModel(app) { Check = _ => Task.FromResult(new List<CheckResult> { new CheckResult("RAM", true, false, "16 GB"), new CheckResult("Internet", false, true, "Ditolak di " + profile) }) };
            var web = In("toko", "toko-web", "running");
            web.Image = "nginx:1.27";
            app.ShowStatus(S(web));
            await guide.MakeReportCommand.ExecuteAsync(null);

            Ok(ui.Asked.Count == 1 && new[] { "ringkasan.txt", "pemeriksaan-laptop.txt", "aplikasi.log", "booting.log" }.All(ui.Asked[0].Contains), "daftar isi ditunjukkan sebelum disimpan: " + ui.Asked.FirstOrDefault()?.Replace("\n", " / "));
            var files = new Dictionary<string, string>();
            using (var zip = ZipFile.OpenRead(ui.SaveTo))
                foreach (var e in zip.Entries)
                    using (var r = new StreamReader(e.Open(), Encoding.UTF8))
                        files[e.FullName] = r.ReadToEnd();
            var all = string.Join("\n", files.Values);
            Ok(files.Keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(new[] { "aplikasi.log", "booting.log", "pemeriksaan-laptop.txt", "ringkasan.txt" }), "isi zip: " + string.Join(", ", files.Keys));
            var secrets = new[] { "kucing-oren", "tkn123", "Gudang-Nomor-7", "rahasialama", "sandiurl", "sandilogin", "sandispasi", "base64kunci", "c2FuZGlhdXRo", "sandijson", "pembawa.token", "ghp_", "github_pat_", "ISIKUNCIPRIBADI", "kode_proyek", "ISI_DARI_ENV", Environment.UserName };
            var leaked = secrets.Where(x => all.Contains(x, StringComparison.OrdinalIgnoreCase)).ToList();
            Ok(leaked.Count == 0, "tidak ada rahasia, kode, atau nama akun di dalam zip: " + string.Join(", ", leaked));
            Ok(files["aplikasi.log"].Contains("Docker siap dipakai.") && files["aplikasi.log"].Contains("Baris terakhir") && files["aplikasi.log"].Contains(@"%USERPROFILE%\Proyek\Toko"), "log aplikasi tetap bisa dibaca");
            Ok(files["booting.log"].Contains("Linux version 6.8") && files["booting.log"].Contains("cloud-init selesai"), "log booting tetap bisa dibaca");
            Ok(files["ringkasan.txt"].Contains(AppRelease.Version) && files["ringkasan.txt"].Contains("toko-web") && files["ringkasan.txt"].Contains("nginx:1.27") && files["ringkasan.txt"].Contains("Docker siap"), "ringkasan memuat versi, status, dan container: " + files["ringkasan.txt"].Replace("\n", " / "));
            Ok(files["pemeriksaan-laptop.txt"].Contains("16 GB") && files["pemeriksaan-laptop.txt"].Contains("Ditolak di %USERPROFILE%"), "hasil pemeriksaan laptop ikut");
            Ok(app.StatusText.Contains(ui.SaveTo), "letak laporan disebutkan: " + app.StatusText);

            ui.Answer = false;
            ui.SaveTo = Path.Combine(dir, "batal.zip");
            await guide.MakeReportCommand.ExecuteAsync(null);
            Ok(!File.Exists(ui.SaveTo), "ditolak setelah melihat daftarnya: tidak ada yang disimpan");
            ui.Answer = true;
            ui.SaveTo = null;
            await guide.MakeReportCommand.ExecuteAsync(null);
            ui.SaveTo = Path.Combine(dir, "tidak-ada", "x.zip");
            await guide.MakeReportCommand.ExecuteAsync(null);
            Ok(app.StatusText.StartsWith("Laporan gagal disimpan."), "gagal disimpan dijelaskan: " + app.StatusText);

            // Laptop yang belum pernah disiapkan justru paling membutuhkan laporan.
            File.Delete(Path.Combine(dir, "vm", "console.log"));
            guide.Check = _ => throw new IOException("jaringan rusak");
            ui.SaveTo = Path.Combine(dir, "kosong.zip");
            await guide.MakeReportCommand.ExecuteAsync(null);
            using (var zip = ZipFile.OpenRead(ui.SaveTo))
                Ok(zip.Entries.Count == 3 && zip.GetEntry("booting.log") == null, "tanpa log booting dan dengan pemeriksaan yang gagal, laporan tetap jadi");
            app.Shutdown();
        }
        finally { await DeleteSoon(dir); }
    }
}
