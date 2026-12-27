using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Pengingat versi besar. Server dan jamnya tiruan.</summary>
static partial class Tests
{
    sealed class FakeSite(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => answer(r, ct);
    }

    static async Task ReleaseSuite()
    {
        foreach (var (mine, latest, big) in new[] { ("3.0.0", "3.0.1", false), ("3.0.0", "3.4.0", false), ("3.4.0", "4.0.0", true), ("3.0.0", "5.1.0", true), ("4.0.0", "4.0.0", false), ("4.0.0", "3.9.9", false), ("9.0.0", "10.0.0", true) })
            Ok(ReleaseCheck.IsBig(Version.Parse(mine), Version.Parse(latest)) == big, mine + " ke " + latest + (big ? ": diingatkan" : ": tidak diingatkan"));
        Ok(ReleaseCheck.Parse("{\"versi\":\"4.0.0\"}") == new Version(4, 0, 0) && ReleaseCheck.Parse("{\"versi\":\"4.0.0\",\"lain\":1}\n") == new Version(4, 0, 0), "versi.json terbaca");
        var bad = new[] { "", "null", "[]", "4.0.0", "{}", "{\"versi\":4}", "{\"versi\":\"4.0\"}", "{\"versi\":\"v4.0.0\"}", "{\"versi\":\"4.0.0-beta\"}", "{\"versi\":\"99999999999.0.0\"}", "<html>Masuk ke jaringan kantor</html>" };
        Ok(bad.All(b => ReleaseCheck.Parse(b) == null), "isi lain bukan versi");

        Uri asked = null;
        async Task<string> read(string body, HttpStatusCode code = HttpStatusCode.OK, bool silent = false)
        {
            var site = new FakeSite(async (r, ct) =>
            {
                asked = r.RequestUri;
                if (silent)
                    await Task.Delay(-1, ct);
                return new HttpResponseMessage(code) { Content = new StringContent(body) };
            });
            try
            {
                return (await new ReleaseCheck("https://contoh.id/rilis/", site) { Limit = TimeSpan.FromSeconds(1) }.Latest(default)).ToString();
            }
            catch (Exception e) when (e is IOException or InvalidDataException) { return e.GetType().Name + ": " + e.Message; }
        }
        var good = await read("{\"versi\":\"4.0.0\"}");
        Ok(good == "4.0.0" && asked.AbsoluteUri == "https://contoh.id/rilis/latest/download/versi.json", "dibaca dari halaman rilis: " + asked);
        var answers = new[] { await read("<html>login</html>"), await read("{\"versi\":\"4.0.0\"}" + new string(' ', 5000)), await read("", HttpStatusCode.NotFound), await read("", silent: true) };
        Ok(answers.All(a => a.Contains("Exception: ")), "halaman login, isi terlalu besar, 404, dan server yang diam dianggap gagal: " + string.Join(" | ", answers));

        var dir = TempDir();
        try
        {
            await Reminders(dir);
        }
        finally { await DeleteSoon(dir); }
    }

    static async Task Reminders(string dir)
    {
        var c = QuietConfig(dir);
        c.Notify = true;
        var ui = new FakeDialogs();
        var app = new AppState(c, ui);
        var now = new DateTime(2027, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        var latest = new Version(3, 4, 0);
        Exception broken = null;
        int asked = 0;
        UpdateNotice open(string mine) => new UpdateNotice(app)
        {
            Mine = Version.Parse(mine),
            Read = _ =>
            {
                asked++;
                return broken == null ? Task.FromResult(latest) : Task.FromException<Version>(broken);
            }
        }.At(() => now);

        var n = open("3.0.0");
        await n.Tick();
        Ok(asked == 0 && n.Text == "", "tidak langsung memeriksa saat dibuka");
        now = now.AddMinutes(1);
        await n.Tick();
        Ok(asked == 1 && n.Text == "" && ui.Notified.Count == 0 && n.Summary.StartsWith("Versi 3.4.0 tersedia."), "pembaruan kecil hanya tertulis di Setelan: " + n.Summary);
        now = now.AddHours(23);
        await n.Tick();
        Ok(asked == 1, "diperiksa sekali sehari");
        latest = new Version(4, 0, 0);
        now = now.AddDays(3); // laptop tidur
        await n.Tick();
        Ok(asked == 2 && n.Text == "VM Control 4.0.0 sudah tersedia. Versi Anda 3.0.0." && ui.Notified.Single() == n.Text, "versi besar diingatkan setelah laptop bangun: " + n.Text);
        now = now.AddDays(1);
        await n.Tick();
        n = open("3.0.0");
        await n.CheckNow();
        Ok(n.Text != "" && ui.Notified.Count == 1, "pemberitahuan Windows hanya sekali per versi, juga setelah aplikasi dibuka lagi");

        n.LaterCommand.Execute(null);
        Ok(n.Text == "", "Nanti menyembunyikan pengingat");
        n = open("3.0.0");
        latest = new Version(4, 1, 0);
        await n.CheckNow();
        Ok(n.Text == "", "tetap tersembunyi setelah dibuka lagi, juga saat ada pembaruan kecil dari versi itu");
        now = now.AddDays(6);
        await n.Tick();
        Ok(n.Text == "", "hari keenam masih tersembunyi");
        now = now.AddDays(1).AddMinutes(1);
        await n.Tick();
        Ok(n.Text != "", "muncul lagi setelah tujuh hari");
        n.LaterCommand.Execute(null);
        latest = new Version(5, 0, 0);
        await n.CheckNow();
        Ok(n.Text.Contains("5.0.0") && ui.Notified.Count == 2, "versi besar berikutnya muncul walaupun yang sebelumnya ditunda");

        now = now.AddYears(1);
        n.LaterCommand.Execute(null);
        now = now.AddYears(-1);
        int before = asked;
        await n.Tick();
        Ok(asked == before + 1 || n.Text != "", "jam yang sempat maju tidak menahan pengecekan");
        await n.CheckNow();
        Ok(n.Text != "", "jam yang sempat maju tidak menahan pengingat");

        n = open("5.0.0");
        await n.CheckNow();
        Ok(n.Text == "" && n.Summary.StartsWith("Ini versi terbaru."), "setelah diperbarui pengingatnya hilang: " + n.Summary);

        broken = new HttpRequestException("tidak ada internet");
        n = open("4.0.0");
        now = now.AddMinutes(1);
        await n.Tick();
        now = now.AddMinutes(61);
        await n.Tick();
        Ok(asked >= 2 && n.Text == "" && app.Failure == "" && ui.Notified.Count == 2 && app.Activity.Text.Split("tidak ada internet").Length == 2 && n.Summary.Contains("tidak ada internet"), "gagal memeriksa: dicoba lagi tiap jam, dicatat sekali, tanpa pesan kesalahan: " + n.Summary);
        broken = null;
        before = asked;
        now = now.AddMinutes(61);
        await n.Tick();
        Ok(asked == before + 1 && n.Text.Contains("5.0.0"), "setelah internet kembali pengingatnya muncul");
        Lang.Use(Language.English);
        app.RaiseRefreshed();
        Ok(n.Text == "VM Control 5.0.0 is available. You have 4.0.0.", "mengikuti bahasa: " + n.Text);
        Lang.Use(Language.Indonesian);

        File.WriteAllText(Path.Combine(c.DataDir, "pembaruan.json"), "rusak");
        c.Notify = false;
        n = open("4.0.0");
        await n.CheckNow();
        Ok(n.Text != "" && ui.Notified.Count == 2, "catatan yang rusak diabaikan, dan pemberitahuan mengikuti setelan");
        n.Read = null;
        before = asked;
        await n.CheckNow();
        Ok(asked == before, "tanpa halaman rilis tidak ada permintaan yang dikirim");
        app.Shutdown();
    }

    static UpdateNotice At(this UpdateNotice n, Func<DateTime> now)
    {
        n.Now = now;
        n.Restart();
        return n;
    }
}
