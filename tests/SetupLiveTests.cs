using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using VmControl;

/// <summary>
/// Penyiapan sungguhan dari unduhan sampai docker compose up -d, dengan gangguan di tengah jalan.
/// Folder, disk, port, dan kunci registry sendiri; VM dan PATH pengguna tidak disentuh.
/// </summary>
static partial class Tests
{
    /// <param name="cache">Folder berisi image Ubuntu yang sudah diunduh. null: diunduh dari internet.</param>
    /// <param name="qemuFolder">Folder QEMU sumber, misalnya dari isi installer. null: yang dipakai aplikasi terpasang.</param>
    static async Task SetupLive(string dir, string cache, string qemuFolder)
    {
        const string name = @"Software\VMControl-tes-siap-vm";
        var source = qemuFolder ?? Path.Combine(AppConfig.Load(AppConfig.DefaultPath()).QemuDir, "qemu");
        if (Directory.Exists(dir))
            throw new Exception("Folder uji sudah ada: " + dir);
        var path = Path.Combine(dir, "data", "config.json");
        var first = AppConfig.Load(path);
        first.QemuDir = Path.Combine(dir, "vm uji");
        first.SshPort = 2299;
        first.Save();
        if (cache != null)
        {
            Directory.CreateDirectory(Path.Combine(dir, "data", "cache"));
            foreach (var f in Directory.GetFiles(cache, "*.img"))
                File.Copy(f, Path.Combine(dir, "data", "cache", Path.GetFileName(f)));
        }
        using var registry = Registry.CurrentUser.CreateSubKey(name);
        var all = Stopwatch.StartNew();
        AppConfig c = null;
        SshClient ssh = null;
        QemuService qemu = null;
        CliInstaller cli = null;
        AppState app = null;
        SetupViewModel page = null;
        // Tiap percobaan membuka "aplikasi" baru, seperti setelah ditutup.
        Func<string, Func<SetupStep, string, bool>, bool, Task<Exception>> attempt = async (what, at, kill) =>
        {
            app?.Shutdown();
            c = AppConfig.Load(path);
            app = new AppState(c, new FakeDialogs());
            ssh = app.Ssh;
            qemu = app.Qemu;
            cli = new CliInstaller(Path.Combine(dir, "bin"), registry, () => new MemoryStream(new byte[] { 1 }));
            int hit = 0;
            SetupStep? step = null;
            var live = new OnStep((s, text) =>
            {
                if (s != step)
                    Console.WriteLine("      " + (int)all.Elapsed.TotalSeconds + " dtk  " + s);
                step = s;
                File.AppendAllText(Path.Combine(dir, "langkah.log"), s + " " + text + "\n");
                if (!at(s, text) || Interlocked.Exchange(ref hit, 1) != 0)
                    return;
                Console.WriteLine("      " + (int)all.Elapsed.TotalSeconds + " dtk  gangguan: " + text);
                if (kill)
                    _ = qemu.ForceStop();
                else
                    app.CancelCommand.Execute(null);
            });
            // Lewat halaman Siapkan yang asli, seperti saat tombolnya ditekan.
            var service = new SetupService(c, ssh, qemu, cli, source);
            page = new SetupViewModel(app, (p, ct) => Task.Run(() => service.Run(new OnStep((s, text) => { p.Report((s, text)); live.Report((s, text)); }), ct)));
            var expected = File.Exists(qemu.SetupMarker) ? SetupState.Unfinished : page.State;
            Ok(page.State == expected && page.RunCommand.CanExecute(null), "halaman dibuka lagi: " + page.State + ", tombol " + page.RunText);
            await page.RunCommand.ExecuteAsync(null);
            Exception error = page.State switch { SetupState.Done => null, SetupState.Failed => new Exception(page.Problem), _ => new OperationCanceledException(app.StatusText) };
            Console.WriteLine("      " + string.Join(", ", page.Rows.Select(r => r.Title + " " + r.State)));
            Ok(error is not OperationCanceledException == kill || error == null, "halamannya membedakan gagal dan dibatalkan: " + page.State);
            string refused = null;
            try
            { await app.EnsureVm(_ => { }, default); }
            catch (InvalidOperationException e) { refused = e.Message; }
            Ok(error == null ? refused == null : refused == VmControl.T.SetupFirst, "perintah docker dari terminal: " + (refused ?? "diterima"));
            if (what != null)
                Ok(hit == 1 && error != null && SetupService.Needed(c) && !cli.Enabled, what + ": " + error?.Message);
            return error;
        };
        try
        {
            if (cache == null)
            {
                await attempt("dihentikan di tengah unduhan", (s, t) => s == SetupStep.Download && t.Contains(": 2"), false);
                Ok(Directory.GetFiles(Path.Combine(dir, "data", "cache"), "*.sebagian").Length == 1, "bagian yang sudah diunduh disimpan");
            }
            await attempt("VM mati paksa saat booting pertama", (s, t) => s == SetupStep.Boot && t.Contains("cloud-init"), true);
            await attempt("VM mati paksa saat memasang Docker", (s, t) => s == SetupStep.Install && t.StartsWith("Unpacking docker-ce "), true);
            await attempt("dibatalkan saat pemasangan dilanjutkan", (s, t) => s == SetupStep.Install && t.StartsWith("VM Control: memasang"), false);
            Ok(qemu.IsRunning, "dibatalkan: VM tetap menyala");
            var error = await attempt(null, (_, _) => false, false);
            Ok(error == null && !SetupService.Needed(c) && cli.Enabled, "penyiapan selesai setelah " + (int)all.Elapsed.TotalSeconds + " detik: " + error?.Message);
            if (error != null)
                return;
            Func<string, Task<string>> run = async s => { var r = await ssh.Run(s, 600); return (r.Out + r.Err).Trim(); };
            Ok(await run("docker ps -aq; docker images -q") == "", "Docker kosong setelah penyiapan");
            Console.WriteLine("      " + (await run("docker version -f '{{.Server.Version}}'; docker compose version --short; nproc; free -m | awk 'NR==2{print $2}'; df -h / | tail -1; sudo -n systemctl --failed --no-legend")).Replace("\n", " | "));
            var up = await run("mkdir -p ~/uji && cd ~/uji && printf 'services:\\n  web:\\n    image: busybox\\n    restart: always\\n    command: sh -c \"echo HALO > /index.html; httpd -f -p 80 -h /\"\\n    ports: [\"8088:80\"]\\n' > compose.yaml && docker compose up -d 2>&1 && for i in $(seq 30); do curl -sf localhost:8088/index.html && break; sleep 2; done");
            Ok(up.EndsWith("HALO"), "docker compose up -d berjalan: " + up.Replace("\n", " | "));

            Ok(await qemu.Stop(_ => { }), "VM dimatikan dengan rapi");
            c.StartAtLogin = true;
            await app.Refresh(false);
            var main = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
            var login = main.StartAtLogin();
            var boot = Stopwatch.StartNew();
            var said = new System.Collections.Generic.List<string>();
            await app.EnsureVm(said.Add, default);
            Ok(app.Status.DockerOk && said[0] == VmControl.T.WaitingVmReady, "masuk Windows: perintah docker yang diketik saat booting menunggu " + (int)boot.Elapsed.TotalSeconds + " detik, lalu berjalan: " + string.Join(" ", said));
            await login;
            Ok((await run("sudo touch /tetap-ada; sync; docker ps -q | wc -l")) == "1", "container yang berjalan sebelum VM dimatikan ikut kembali");
            await qemu.ForceStop();
            await qemu.Start(_ => { });
            Ok((await run("ls /tetap-ada")) == "/tetap-ada", "VM dimatikan paksa saat container berjalan: menyala lagi dan datanya masih ada");
            Ok(!File.Exists(qemu.SeedIso) && !qemu.QemuArgs().Contains("cdrom"), "booting berikutnya tanpa ISO, dan ISO-nya sudah dihapus");
            string again = "";
            for (int i = 0; i < 30 && !again.EndsWith("HALO"); i++)
            {
                again = await run("curl -s localhost:8088/index.html");
                await Task.Delay(2000);
            }
            Ok(again.EndsWith("HALO"), "container kembali berjalan setelah VM dinyalakan ulang");
        }
        finally
        {
            if (!await qemu.Stop(_ => { }))
                await qemu.ForceStop(); // disk ini hanya untuk uji
            app.Shutdown();
            Registry.CurrentUser.DeleteSubKeyTree(name, false);
        }
        // Disimpan jika ada yang gagal, supaya lognya bisa dibaca.
        Console.WriteLine("      selesai setelah " + (int)all.Elapsed.TotalSeconds + " detik");
    }

    sealed class OnStep(Action<SetupStep, string> on) : IProgress<(SetupStep Step, string Text)>
    {
        public void Report((SetupStep Step, string Text) x) => on(x.Step, x.Text);
    }
}
