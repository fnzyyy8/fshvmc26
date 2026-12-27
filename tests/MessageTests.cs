using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using VmControl;
using Words = VmControl.T;

static partial class Tests
{
    static string SourceFolder([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(here)), "src");

    /// <summary>Pesan kesalahan menyebut apa yang terjadi dan apa yang harus dilakukan, tanpa istilah di balik layar.</summary>
    static async Task MessageSuite()
    {
        Dictionary<string, string> id = TextFile("id.json"), en = TextFile("en.json");
        // OpenSSH Client adalah nama fiturnya di Setelan Windows, jadi harus tertulis persis.
        foreach (var (name, texts) in new[] { ("id", id), ("en", en), ("cli.id", TextFile("cli.id.json")), ("cli.en", TextFile("cli.en.json")) })
        {
            var hidden = texts.Where(t => t.Key != "SshMissing" && Regex.IsMatch(t.Value, @"\b(QEMU|SSH|kex\w*)\b|\btunnel", RegexOptions.IgnoreCase)).Select(t => t.Key).ToList();
            Ok(hidden.Count == 0, name + ": tidak ada istilah QEMU, SSH, atau tunnel: " + string.Join(", ", hidden));
        }

        var used = new HashSet<string>();
        foreach (var file in Directory.GetFiles(SourceFolder(), "*.cs", SearchOption.AllDirectories))
            foreach (var line in File.ReadAllLines(file))
                // Interrupted hanya alasan di dalam pesan DownloadCut.
                if (Regex.IsMatch(line, @"throw new (?!Interrupted)|\bNotify\(|\bm\.Add\(|\bFailure\(|\bStop\(name"))
                    foreach (Match m in Regex.Matches(line, @"\bT\.(\w+)"))
                        used.Add(m.Groups[1].Value);
        Ok(used.Count > 50, "pesan kesalahan yang diperiksa: " + used.Count);
        // Bukan kesalahan, atau alasan yang ditempel ke pesan lain yang sudah menyebut tindakannya.
        used.ExceptWith(new[] { "CopyDeclined", "DockerIsReady", "ErrorCode", "Both", "ExitedWith", "DataDeleted" });
        // Bagian depan dari FailedBecause, yang menutup dengan tindakannya.
        used.RemoveWhere(k => id.TryGetValue(k, out var t) && t.StartsWith("Gagal ") && !t.Contains('{') && !t.EndsWith("."));
        const string act = @"\b(tekan|coba|tunggu|tutup|buka|pakai|pilih|pindahkan|kembalikan|nyalakan|periksa|lihat|jalankan|ganti|hapus|matikan|pasang|bangun|awali)\b";
        const string actEn = @"\b(press|try|wait|close|open|reopen|use|choose|pick|move|restore|put|turn|restart|check|see|run|change|rename|delete|remove|install|rebuild|start)\b";
        foreach (var (name, texts, verbs) in new[] { ("id", id, act), ("en", en, actEn) })
        {
            var mute = used.Where(k => !Regex.IsMatch(texts[k], verbs, RegexOptions.IgnoreCase)).OrderBy(k => k).ToList();
            Ok(mute.Count == 0, name + ": semua pesan kesalahan menyebut tindakannya: " + string.Join(", ", mute));
        }

        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "data", "config.json");
            var c = AppConfig.Load(path);
            c.QemuDir = dir;
            c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            using (var ssh = new SshClient(c))
            {
                var details = new List<string>();
                ssh.Trouble += details.Add;
                var r = await ssh.Run("true", 10);
                await ssh.Run("true", 10);
                Ok(r.Code == 255 && r.Message == Words.ConnectionLost && !string.IsNullOrEmpty(r.Detail), "koneksi gagal dijelaskan dengan kata sendiri: " + r.Message);
                Ok(details.Count == 1 && details[0] == r.Detail, "rincian koneksi diteruskan sekali untuk alasan yang sama: " + string.Join(" | ", details));

                var e = ssh.Failure("Gagal menyalin ke VM", 255, "kex_exchange_identification: Connection closed\r\n");
                Ok(e.Message == "Gagal menyalin ke VM: " + Words.ConnectionLost && details.Last().StartsWith("kex_"), "ssh.exe yang putus: rinciannya hanya di log: " + e.Message);
                e = ssh.Failure("Gagal menyalin ke VM", 2, "tar: No space left on device.\n");
                Ok(e.Message == "Gagal menyalin ke VM: tar: No space left on device. Coba lagi.", "perintah yang gagal di VM: alasannya tetap ada: " + e.Message);
                e = ssh.Failure("Gagal menyalin ke VM", 137, "");
                Ok(e.Message.Contains("137") && e.Message.EndsWith("Coba lagi."), "gagal tanpa alasan: kodenya ditulis: " + e.Message);
                e = ssh.Failure("Gagal menyalin ke VM", new CmdResult { Code = -1, TimedOut = true });
                Ok(e.Message == "Gagal menyalin ke VM: " + Words.TimedOut, "habis waktu: " + e.Message);
            }

            var again = new List<string>();
            using (var link = new SshConnection(() => null, again.Add))
            {
                link.Tell("a");
                link.Tell("a");
                link.Tell("b");
                link.RepeatAfter = TimeSpan.Zero;
                link.Tell("a");
                Ok(string.Join("", again) == "aba", "alasan yang sama dicatat lagi setelah jedanya lewat: " + string.Join("", again));
            }

            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            await app.Run("Uji", _ => throw new ExplainedException("Snapshot gagal. Coba lagi.", "qemu-img: rusak"));
            Ok(app.Failure == "Uji: gagal. Snapshot gagal. Coba lagi." && app.Activity.Text.Contains("Rincian: qemu-img: rusak"), "rincian teknis hanya masuk Aktivitas: " + app.Failure);
            await app.Ssh.Run("true", 10);
            Ok(await Eventually(() => app.Activity.Text.Split("Rincian: ").Length == 3), "rincian koneksi masuk Aktivitas");
            app.Shutdown();

            File.WriteAllText(path, "{ rusak");
            var text = "";
            try
            {
                AppConfig.Load(path);
            }
            catch (InvalidDataException e) { text = e.Message; }
            Ok(text.Contains(path) && text.Contains("ganti namanya") && File.ReadAllText(path) == "{ rusak", "file pengaturan rusak dijelaskan dan tidak disentuh: " + text);
        }
        finally { Directory.Delete(dir, true); }
    }
}
