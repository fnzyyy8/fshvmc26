using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Pelayan perintah docker, lewat pipe sungguhan dan tanpa VM.</summary>
static partial class Tests
{
    /// <summary>Berperan sebagai docker.exe: mengirim satu permintaan, lalu mengumpulkan balasan sampai fail, done, atau run.</summary>
    static Task<CliMessage> Ask(string pipe, string cwd, int version, params string[] args) => Ask(pipe, cwd, version, "request", args);

    static async Task<CliMessage> Ask(string pipe, string cwd, int version, string type, string[] args, bool vmc = false)
    {
        using var stop = new CancellationTokenSource(20000);
        using var c = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await c.ConnectAsync(stop.Token);
        await CliProtocol.Write(c, new CliMessage { Type = type, Vmc = vmc, Version = version, Args = args, Cwd = cwd, Env = new Dictionary<string, string>() }, stop.Token);
        using var r = new StreamReader(c);
        for (CliMessage m; (m = await CliProtocol.Read(r, stop.Token)) != null;)
            if (m.Type != "info")
                return m;
        return null;
    }

    static async Task Host()
    {
        Ok(CliHost.Script("/home/dev/a b", new[] { "compose", "up", "it's" }, new Dictionary<string, string> { ["TAG"] = "v 2" }, "x1").EndsWith(
            "mkdir -p '/home/dev/a b' && cd '/home/dev/a b' && exec env 'TAG=v 2' docker 'compose' 'up' 'it'\\''s'"), "skrip VM dikutip aman");
        Ok(!SshClient.TerminalCommand("x").Contains("setsid"), "perintah terminal tetap terhubung ke Ctrl+C");

        var root = TempDir();
        try
        {
            foreach (var d in new[] { @"toko\.git", @"toko\api", "kosong", @"lama" })
                Directory.CreateDirectory(Path.Combine(root, d));
            var c = AppConfig.Load(Path.Combine(root, "data", "config.json"));
            c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            c.QemuDir = root;
            FakeDisk(root);
            c.Projects.Add(new ProjectConfig { Name = "Lama", WindowsDir = Path.Combine(root, "lama"), VmDir = "/home/dev/lama", ComposeFiles = "a.yml, b.yml" });
            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            var pipe = CliProtocol.InstanceId(c.FilePath);
            Ok(pipe == CliProtocol.InstanceId(c.FilePath.ToUpperInvariant()) && pipe != CliProtocol.InstanceId(c.FilePath + "x"), "nama pipe tetap untuk setelan yang sama");
            var toko = Path.Combine(root, "toko");
            using (var host = new CliHost(app, pipe))
            {
                host.Start();
                var m = await Ask(pipe, toko, 99, "ps");
                Ok(m.Type == "fail" && m.Text.Contains("reopen VM Control"), "versi berbeda ditolak: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "kosong"), 1, "compose", "up");
                Ok(m.Type == "fail" && m.Text.Contains("kosong"), "folder tanpa penanda ditolak: " + m.Text);
                m = await Ask(pipe, toko, 1, "run", "-v", @"D:\lain:/x", "y");
                Ok(m.Type == "fail" && m.Text.Contains(@"D:\lain"), "volume di luar proyek ditolak: " + m.Text);
                m = await Ask(pipe, toko, 1, "ps");
                Ok(m.Type == "fail" && m.Text.Contains("The VM program was not found") && app.Power == PowerPhase.None && app.IsIdle, "VM gagal menyala dijelaskan: " + m.Text);
                Ok(c.Projects.Count == 1, "perintah yang gagal sebelum VM siap tidak mendaftarkan proyek");
                foreach (var args in new[] { new[] { "ls" }, ["install"], ["install", "php"], ["-s", "app"], ["-x"], ["ping"] })
                {
                    m = await Ask(pipe, toko, 1, "exec", args);
                    Ok(m.Type == "fail" && m.Text.Contains(toko + " is not registered") && m.Text.Contains("Run vmc init"), "vmc " + string.Join(" ", args) + " di folder yang belum terdaftar ditolak: " + m.Text);
                }
                foreach (var args in new[] { new[] { "ps" }, ["compose", "up", "-d"] })
                {
                    m = await Ask(pipe, toko, 1, "request", args, true);
                    Ok(m.Type == "fail" && m.Text.Contains("is not registered"), "vmc docker " + string.Join(" ", args) + " di folder yang belum terdaftar ditolak: " + m.Text);
                }
                m = await Ask(pipe, toko, 1, "compose", "up", "-d");
                Ok(m.Type == "fail" && m.Text.Contains("is not registered"), "docker tanpa vmc juga tidak mendaftarkan folder: " + m.Text);
                m = await Ask(pipe, @"C:\", 1, "exec", ["install", "php"]);
                Ok(m.Type == "fail" && m.Text.Contains("is not registered") && app.Power == PowerPhase.None && c.Projects.Count == 1, "folder yang ditolak tidak didaftarkan, dan VM tidak dinyalakan: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "request", ["ps"], true);
                Ok(m.Type == "fail" && m.Text.Contains("The VM program was not found"), "proyek terdaftar diteruskan ke VM: " + m.Text);
                m = await Ask(pipe, root, 1, "exec", ["init"]);
                Ok(m.Type == "fail" && m.Text.Contains("contains another project, Lama"), "vmc init di folder induk proyek lain ditolak: " + m.Text);
                m = await Ask(pipe, toko, 1, "exec", ["init", "x"]);
                Ok(m.Type == "fail" && m.Text.Contains("no other arguments"), "vmc init dengan argumen ditolak: " + m.Text);
                m = await Ask(pipe, toko, 1, "exec", ["init"]);
                Ok(m is { Type: "done", Code: 0 } && c.Projects.Count == 2 && AppConfig.Load(c.FilePath).Projects.Any(p => p.WindowsDir == toko && p.TwoWay) && app.Power == PowerPhase.None, "vmc init langsung mendaftarkan, tanpa menyalakan VM");
                m = await Ask(pipe, Path.Combine(toko, "api"), 1, "exec", ["ping"]);
                Ok(m is { Type: "done", Code: 0 } && app.Power == PowerPhase.None, "vmc ping di proyek terdaftar berhasil, tanpa menyalakan VM");
                var was = c.Projects.Single(p => p.WindowsDir == toko);
                was.VmDir = "/home/dev/toko-lama";
                c.Remove(was);
                m = await Ask(pipe, toko, 1, "exec", ["init"]);
                Ok(m is { Type: "done", Code: 0 } && c.Projects.Single(p => p.WindowsDir == toko).VmDir == "/home/dev/toko-lama", "vmc init setelah dilepas: kembali ke folder VM lamanya");
                c.Projects.RemoveAll(p => p.WindowsDir == toko);
                c.Save();
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["init"]);
                Ok(m is { Type: "done", Code: 0 } && c.Projects.Count == 1, "vmc init di proyek terdaftar tidak mengubah apa pun");
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["install"]);
                Ok(m.Type == "fail" && m.Text.Contains("vmc install php node"), "vmc install tanpa nama: dijelaskan: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["install", "php;reboot"]);
                Ok(m.Type == "fail" && m.Text.Contains("not a valid package name"), "nama paket berbahaya ditolak: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["ls"]);
                Ok(m.Type == "fail" && m.Text.StartsWith("The VM is off") && app.Power == PowerPhase.None, "vmc saat VM mati: ditolak, VM tidak dinyalakan: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["langs"]);
                Ok(m.Type == "fail" && m.Text.Contains("languages cannot be checked") && app.Power == PowerPhase.None, "vmc langs saat VM mati: VM tidak dinyalakan: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["git", "status"]);
                Ok(m.Type == "fail" && m.Text.Contains("Use git in Windows"), "vmc git diarahkan ke git di Windows: " + m.Text);
                m = await Ask(pipe, Path.Combine(root, "lama"), 1, "exec", ["-x"]);
                Ok(m.Type == "fail" && m.Text.Contains("-x"), "opsi vmc yang salah dijelaskan: " + m.Text);
                app.Power = PowerPhase.Stopping;
                m = await Ask(pipe, toko, 1, "ps");
                Ok(m.Type == "fail" && m.Text.Contains("The VM is turning off"), "VM yang sedang dimatikan: " + m.Text);
                app.Power = PowerPhase.None;

                var both = await Task.WhenAll(Ask(pipe, Path.Combine(root, "kosong"), 1, "build", "."), Ask(pipe, Path.Combine(root, "kosong"), 1, "compose", "ps"));
                Ok(both.All(x => x != null && x.Type == "fail"), "dua terminal bersamaan sama-sama dijawab");

                app.Power = PowerPhase.Starting; // permintaan menunggu VM sampai kliennya pergi
                using (var gone = new NamedPipeClientStream(".", pipe, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
                {
                    await gone.ConnectAsync(5000);
                    await CliProtocol.Write(gone, new CliMessage { Type = "request", Version = 1, Args = new[] { "ps" }, Cwd = toko }, default);
                    Ok(await Eventually(() => app.ActiveCommands == 1), "perintah yang berjalan dihitung");
                }
                Ok(await Eventually(() => app.ActiveCommands == 0), "terminal yang ditutup tidak dihitung lagi");
                app.Power = PowerPhase.None;
                Ok((await Ask(pipe, toko, 99, "ps")).Type == "fail", "klien berikutnya tetap dilayani");
            }

            ui.Notified.Clear(); // berisi kegagalan menyalakan VM di atas
            app.Observe(S(In("toko", "toko-web", "running")), true);
            using (app.BeginCommand(true))
                app.Observe(S(), true);
            app.Observe(S(), true);
            Ok(ui.Notified.Count == 0, "compose down dari terminal tidak memunculkan peringatan");
            app.Observe(S(In("toko", "toko-web", "running")), true);
            app.Observe(S(), true);
            Ok(ui.Notified.Count == 1 && app.ActiveCommands == 0, "container yang hilang sendiri tetap dilaporkan");

            Resolve(c, root);
            app.Shutdown();
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>VM menyala, tetapi belum menjawab. Program QEMU-nya tiruan, dan port SSH-nya tidak dipakai siapa pun.</summary>
    static async Task SlowVm()
    {
        var root = TempDir();
        Directory.CreateDirectory(Path.Combine(root, "qemu"));
        Directory.CreateDirectory(Path.Combine(root, "vm"));
        var exe = Path.Combine(root, "qemu", "qemu-system-x86_64.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        using var fake = System.Diagnostics.Process.Start(ProcessRunner.Hidden(exe, "-n 60 127.0.0.1"));
        var c = AppConfig.Load(Path.Combine(root, "data", "config.json"));
        c.SshPort = 1;
        c.QemuDir = root;
        FakeDisk(root);
        c.Projects.Clear();
        var ui = new FakeDialogs();
        var app = new AppState(c, ui);
        try
        {
            Func<int> notes = () => app.Activity.Text.Split("Status VM belum terbaca").Length - 1;
            await app.Refresh(true);
            Ok(app.Status.VmRunning && !app.Status.SshOk && notes() == 1, "alasan status gagal dicatat: " + app.Activity.Text.Trim());
            Ok(app.PollDelay <= 1000, "status pertama yang gagal segera dicoba lagi: " + app.PollDelay + " ms");
            await app.Refresh(true);
            Ok(app.PollDelay >= 10000 && notes() == 1, "setelah itu jadwal biasa, dan alasan yang sama tidak dicatat lagi");
            await app.Refresh(true);
            Ok(ui.Notified.Count == 0, "percobaan tambahan tidak mempercepat peringatan");
            await app.Refresh(true);
            Ok(ui.Notified.Count == 1, "VM yang tetap diam tetap dilaporkan");

            var said = new List<string>();
            var wait = app.EnsureVm(said.Add, default);
            Ok(await Eventually(() => app.IsBusy) && said.Single() == "VM sudah menyala. Menunggu VM menjawab..." && app.StatusText.StartsWith("Menunggu VM"), "VM yang sudah menyala tidak dikatakan sedang dinyalakan: " + string.Join(" ", said));
            app.CancelCommand.Execute(null);
            bool failed = false;
            try
            {
                await wait;
            }
            catch (InvalidOperationException) { failed = true; }
            Ok(failed && fake.HasExited == false, "dibatalkan tanpa mematikan VM");

            // Masuk Windows: Docker dinyalakan di latar, dan perintah yang diketik saat itu menunggu.
            var main = new MainViewModel(app, new Autostart(Path.Combine(root, "uji.lnk")));
            c.StartAtLogin = false;
            await main.StartAtLogin();
            Ok(!app.IsBusy && app.Power == PowerPhase.None, "tidak dipilih: Docker tidak dinyalakan saat masuk Windows");
            c.StartAtLogin = true;
            said.Clear();
            var start = main.StartAtLogin();
            Ok(app.Power == PowerPhase.Starting, "masuk Windows: Docker langsung ditandai sedang dinyalakan");
            var typed = app.EnsureVm(said.Add, default);
            Ok(await Eventually(() => app.IsBusy && said.Count == 1) && !typed.IsCompleted && said[0] == VmControl.T.WaitingVmReady, "perintah docker yang diketik saat booting menunggu: " + string.Join(" ", said));
            app.CancelCommand.Execute(null);
            await start;
            app.ShowStatus(S());
            await typed.WaitAsync(TimeSpan.FromSeconds(5));
            Ok(typed.IsCompletedSuccessfully && said.Count == 1, "dan berjalan begitu Docker siap");
        }
        finally
        {
            app.Shutdown();
            fake.Kill();
            fake.WaitForExit();
            Directory.Delete(root, true);
        }
    }

    static async Task<bool> Eventually(Func<bool> done)
    {
        for (int i = 0; i < 100 && !done(); i++)
            await Task.Delay(50);
        return done();
    }

    static void Resolve(AppConfig c, string root)
    {
        var toko = Path.Combine(root, "toko");
        var none = new Dictionary<string, string>();
        Func<string, Dictionary<string, string>, string[], CliPlan> plan = (cwd, env, args) => CliPlan.Create(c, args, cwd, env);
        var p = plan(Path.Combine(toko, "API"), none, new[] { "compose", "-f", @"..\dev.yml", "up" });
        Ok(p.VmPath == "/home/dev/toko/api" && p.Match.IsNew && string.Join(" ", p.Args) == "compose -f /home/dev/toko/dev.yml up", "path relatif dihitung dari folder terminal: " + string.Join(" ", p.Args));
        p = plan(toko, none, new[] { "cp", @".\api\.", "app:/x" });
        Ok(p.Args[1] == "/home/dev/toko/api/.", "akhiran titik pada cp dipertahankan: " + p.Args[1]);
        var two = new ProjectConfig { Name = "Dua", WindowsDir = Path.Combine(root, "dua"), VmDir = "/home/dev/dua", Exclude = ".git", FirstCopyOnly = "", UseGitIgnore = true };
        foreach (var d in new[] { "vendor", "isi" })
            Directory.CreateDirectory(Path.Combine(two.WindowsDir, d));
        File.WriteAllText(Path.Combine(two.WindowsDir, ".gitignore"), "vendor/\n");
        c.Projects.Add(two);
        Ok(Throws(() => plan(two.WindowsDir, none, new[] { "cp", "app:/a", "." })), "hasil ke Windows ditolak selama perubahan VM tidak diambil");
        two.TwoWay = true;
        p = plan(two.WindowsDir, none, new[] { "cp", "app:/a", @".\isi" });
        Ok(p.Args[2] == "/home/dev/dua/isi" && p.Folders.Single() == "/home/dev/dua/isi", "folder tujuan yang kosong dibuat dulu di VM");
        p = plan(two.WindowsDir, none, new[] { "save", "-o", @"baru\a.tar", "x" });
        Ok(p.Args[2] == "/home/dev/dua/baru/a.tar" && p.Folders.Single() == "/home/dev/dua/baru", "folder induk file tujuan dibuat dulu di VM");
        Ok(Throws(() => plan(two.WindowsDir, none, new[] { "cp", "app:/a", "vendor" })) && Throws(() => plan(two.WindowsDir, none, new[] { "cp", "app:/a", @".git\x" })) && Throws(() => plan(two.WindowsDir, none, new[] { "cp", "app:/a", @"C:\lain" })), "tujuan yang tidak disamakan ditolak, bukan hilang diam-diam");
        c.Projects.Remove(two);
        p = plan(toko, none, new[] { "ps" });
        Ok(p.Match == null && p.VmPath == "/home/dev", "perintah tanpa folder tidak memakai proyek");

        File.WriteAllText(Path.Combine(root, "lama", "a.yml"), "x: ${TAG}");
        var lama = Path.Combine(root, "lama");
        p = plan(lama, new Dictionary<string, string> { ["TAG"] = "v2" }, new[] { "compose", "up" });
        Ok(p.Env["COMPOSE_FILE"] == "/home/dev/lama/a.yml:/home/dev/lama/b.yml" && p.Env["TAG"] == "v2", "file compose dari setelan proyek ikut dipakai: " + p.Env["COMPOSE_FILE"]);
        p = plan(lama, none, new[] { "compose", "-f", "c.yml", "up" });
        Ok(!p.Env.ContainsKey("COMPOSE_FILE"), "-f dari pengguna didahulukan");
        p = plan(toko, new Dictionary<string, string> { ["COMPOSE_FILE"] = @"api\a.yml;b.yml" }, new[] { "compose", "up" });
        Ok(p.Env["COMPOSE_FILE"] == "/home/dev/toko/api/a.yml:/home/dev/toko/b.yml" && p.Env["COMPOSE_PATH_SEPARATOR"] == ":", "COMPOSE_FILE Windows diterjemahkan: " + p.Env["COMPOSE_FILE"]);
        File.WriteAllText(Path.Combine(toko, "compose.yaml"), "image: ${VERSI}");
        p = plan(Path.Combine(toko, "api"), new Dictionary<string, string> { ["VERSI"] = "9", ["LAIN"] = "1" }, new[] { "compose", "up" });
        Ok(p.Env["VERSI"] == "9" && !p.Env.ContainsKey("LAIN"), "file compose di folder induk ikut dibaca");
    }
}
