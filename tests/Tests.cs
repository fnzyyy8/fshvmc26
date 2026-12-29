using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

static partial class Tests
{
    static int fail;
    static void Ok(bool c, string n)
    {
        Console.WriteLine((c ? "ok    " : "GAGAL ") + n);
        if (!c)
            fail++;
    }

    static bool Throws(Action a) { try { a(); return false; } catch (Exception) { return true; } }

    static async Task<int> Main(string[] a)
    {
        if (a.Length == 0)
        {
            Unit();
            Languages();
            await ViewModels();
            await ShellSuite();
            await ProjectPage();
            await SetupPageSuite();
            await DialogSuite();
            await SettingsSuite();
            await GuideSuite();
            await Cli();
            await EventGathering();
            await WebPorts();
            await OnOneThread(SharedPorts);
            await OnOneThread(Connecting);
            await OnOneThread(Scanning);
            await Setup();
            await ClockSuite();
            await AccelerationSuite();
            NewProjectRules();
            PackageMirror();
            await DiskSuite();
            FreshSuite();
            await MessageSuite();
            await ReportSuite();
            await ReleaseSuite();
        }
        else if (a[0] == "skrip-alat")
        {
            Console.WriteLine(ToolInstaller.Script(a.Skip(1)));
            return 0;
        }
        else if (a[0] == "terminal")
        {
            PickService();
            OffContainer();
            OwnComputer();
            await Cli();
            await SettingsSuite();
            Languages();
        }
        else if (a[0] == "paket")
        {
            NewProjectRules();
            PackageMirror();
            await DiskSuite();
        }
        else if (a[0] == "kosong")
            FreshSuite();
        else if (a[0] == "pesan")
            await MessageSuite();
        else if (a[0] == "versi")
            await ReleaseSuite();
        else if (a[0] == "laporan")
            await ReportSuite();
        else if (a[0] == "mesin")
            await AccelerationSuite();
        else if (a[0] == "jam")
            await ClockSuite();
        else if (a[0] == "kerangka")
        {
            await ShellSuite();
            await ProjectPage();
            await SetupPageSuite();
            await DialogSuite();
            await SettingsSuite();
            await GuideSuite();
        }
        else if (a[0] == "bahasa")
            Languages();
        else if (a[0] == "dua-arah")
            TwoWaySuite(a.Length > 1 ? int.Parse(a[1]) : 0, a.Length > 2 ? int.Parse(a[2]) : 500);
        else if (a[0] == "tunnel")
            await TunnelChild(a[1], int.Parse(a[2]));
        else if (a[0] == "ui")
            RunUi(a[1]);
        else if (a[0] == "penyiapan")
            await Setup();
        else if (a[0] == "siap")
            await SetupLive(a[1], a.Length > 2 && a[2] != "-" ? a[2] : null, a.Length > 3 ? a[3] : null);
        else if (a[0] == "vm-baru")
            await NewVm(a[1], a[2]);
        else if (a[0] == "jam-vm")
        {
            await NewVm(a[1], a[2], ClockLive);
            if (fail == 0)
                Directory.Delete(a[1], true);
        }
        else if (a[0] == "disk-vm")
        {
            await NewVm(a[1], a[2], GrowLive(a[1]));
            if (fail == 0)
                Directory.Delete(a[1], true);
        }
        else if (a[0] == "gambar")
            RunPictures(a[1]);
        else if (a[0] == "snapshot")
            RunSnapshot(a[1]);
        else if (a[0] == "links")
            RunLinks(a[1]);
        else if (a[0] == "power")
            RunPower(a[1]);
        else
            await Live(a[0]);
        Console.WriteLine(fail == 0 ? "SEMUA LULUS" : fail + " GAGAL");
        return fail;
    }

    static ContainerInfo C(string n, string st, string status) => new ContainerInfo { Name = n, State = st, Status = status };
    static VmStatus S(params ContainerInfo[] c) => new VmStatus { VmRunning = true, SshOk = true, DockerOk = true, Containers = c.ToList() };

    static void Unit()
    {
        foreach (var bad in new[] { null, "", "/", "/home/dev", "/home/dev/", "/home/dev/..", "/home/dev/a/../..", "/etc", "/home/dev/.ssh", "/home/dev/a b", "/home/dev/a\n", "/home/dev/$(x)" })
            Ok(!ProjectConfig.IsSafeVmDir(bad, "dev"), "folder ditolak: " + (bad ?? "null").Replace("\n", "\\n"));
        FolderGuard();
        TwoWayRules();
        TwoWaySync();
        Random(0, 60);
        Random(1484714646, 1); // file di Windows, folder di VM
        KnownHostsRules();
        PortParsing();
        PortConflicts();
        PortPicking();
        PortShift();
        PickService();
        OffContainer();
        OwnComputer();
        ComposePortFiles();
        MigrateFiles();
        HostNames();
        PortSetting();
        ComposeLooks();
        Ok(ProjectConfig.IsSafeVmDir("/home/dev/toko-1/api", "dev"), "folder diterima");

        var ex = ProjectConfig.Split(ProjectConfig.DefaultExclude);
        Ok(ProjectSync.Matches("vendor/a.php", ex), "vendor akar dilewati");
        Ok(!ProjectSync.Matches("resources/views/vendor/a.php", ex), "vendor di dalam views disalin");
        Ok(ProjectSync.Matches("x/node_modules/y", ex), "node_modules di mana pun dilewati");
        Ok(!ProjectSync.Matches(".gitignore", ex), ".gitignore disalin");

        var l = new Dictionary<string, FileEntry> { { "baru", E(1, 10) }, { "sama", E(1, 10) }, { "win", E(1, 99) }, { "vm", E(1, 10) } };
        var r = new Dictionary<string, FileEntry> { { "sama", E(1, 10.4) }, { "win", E(1, 10) }, { "vm", E(2, 99) } };
        Ok(string.Join(",", ProjectSync.Plan(l, r, false, out List<string> nw)) == "baru,win" && nw.Single() == "vm", "rencana sinkron tidak menimpa file VM yang lebih baru");
        Ok(ProjectSync.Plan(l, r, true, out nw).Count == 3, "rencana paksa menimpa");

        var w = new Watchdog();
        Ok(w.Check(S(C("db", "running", "Up"))).Count == 0, "status awal tanpa notifikasi");
        Ok(w.Check(S(C("db", "exited", "Exited (1)"))).Single().Contains("db"), "container mati dilaporkan");
        Ok(w.Check(S(C("db", "exited", "Exited (1)"))).Count == 0, "tidak dilaporkan dua kali");
        w.Reset(S(C("db", "running", "Up")));
        Ok(w.Check(S(C("db", "running", "Up (unhealthy)"))).Count == 1, "unhealthy dilaporkan");
        var hang = new VmStatus { VmRunning = true, Panic = true };
        Ok(w.Check(hang).Count + w.Check(hang).Count == 0 && w.Check(hang).Single().Contains("crash"), "panic dilaporkan pada kegagalan ketiga");
        Ok(w.Check(new VmStatus()).Single().Contains("VM mati"), "VM mati dilaporkan");
        w.Reset(new VmStatus());
        Ok(w.Check(new VmStatus()).Count == 0, "VM dimatikan sengaja tidak dilaporkan");
        Func<bool, VmStatus> u = ok => { var s = S(); s.Urls["web"] = ok; return s; };
        w.Check(u(true));
        w.Check(u(false));
        w.Check(u(false));
        Ok(w.Check(u(false)).Count == 1, "URL gagal 3 kali dilaporkan");
        Func<VmStatus> boot = () => { var s = u(false); s.Starting.Add("web"); return s; };
        w.Check(u(true));
        Ok(Enumerable.Range(0, 6).Sum(i => w.Check(boot()).Count) == 0, "proyek yang masih bersiap tidak dilaporkan");
        Ok(w.Check(u(false)).Count + w.Check(u(false)).Count == 0 && w.Check(u(false)).Count == 1, "tetap dilaporkan jika gagal setelah masa persiapan");
        Ok(new[] { "Up Less than a second", "Up 45 seconds", "Up About a minute", "Up 9 minutes (healthy)" }.All(x => C("a", "running", x).Young) &&
            !new[] { "Up 10 minutes", "Up About an hour", "Up 2 hours", "Exited (1) 5 seconds ago" }.Any(x => C("a", "running", x).Young), "umur container dibaca benar");

        Func<string, string, string> web = (url, ports) => string.Join(" ", new ProjectConfig { Url = url, Ports = ports }.WebLinks(x => x).Select(x => x.Value));
        Ok(web("http://127.0.0.1:8000", "8000, 5173, 8443") == "http://127.0.0.1:8000/ http://127.0.0.1:5173/ https://127.0.0.1:8443/", "tombol browser: alamat, port, tanpa duplikat");
        Ok(web("", "3000") == "http://127.0.0.1:3000/" && web("", "") == "" && web("file:///C:/x.exe", "") == "", "tombol browser: hanya port, kosong, dan alamat bukan web");
        foreach (var early in new[] { "Connection reset by 127.0.0.1 port 2222", "Connection timed out during banner exchange\r\nConnection to 127.0.0.1 port 2222 timed out", "banner exchange: Connection to 127.0.0.1 port 2222: Connection refused", "ssh: connect to host 127.0.0.1 port 2222: Connection timed out" })
            Ok(SshClient.Refused(255, early), "putus sebelum login diulang: " + early.Split('\r')[0]);
        foreach (var late in new[] { "client_loop: send disconnect: Connection reset", "Read from remote host 127.0.0.1: Connection reset by peer", "dev@127.0.0.1: Permission denied (publickey)." })
            Ok(!SshClient.Refused(255, late), "tidak diulang: " + late);
        Ok(SshClient.Refused(255, "Connection closed by 127.0.0.1 port 2222") && !SshClient.Refused(255, "Connection to 127.0.0.1 closed by remote host.") && !SshClient.Refused(1, "x"), "hanya koneksi yang belum login yang diulang");
        // File yang ditulis versi C# 5 (JavaScriptSerializer) harus tetap terbaca.
        var cfgDir = Path.Combine(Path.GetTempPath(), "vmc-cfg-" + Guid.NewGuid().ToString("N"));
        var cfgFile = Path.Combine(cfgDir, "config.json");
        Directory.CreateDirectory(cfgDir);
        File.WriteAllText(cfgFile, "{\"QemuDir\":\"C:\\\\q\",\"User\":\"dev\",\"SshPort\":2222,\"Cpus\":3,\"MemoryMb\":4096,\"DockerTunnel\":false,\"Notify\":true,\"Projects\":[{\"Name\":\"A\\u0026B é\",\"WindowsDir\":\"C:\\\\a b\",\"VmDir\":\"/home/dev/a\",\"ComposeFiles\":null,\"Ports\":\"\",\"AutoSync\":false,\"AutoStart\":true}]}");
        var c1 = AppConfig.Load(cfgFile);
        c1.Save();
        c1.Save();
        var c2 = AppConfig.Load(cfgFile);
        Ok(c2.QemuDir == "C:\\q" && c2.Cpus == 3 && !c2.DockerTunnel && c2.Projects.Single().Name == "A&B é" && c2.Projects[0].WindowsDir == "C:\\a b" && !c2.Projects[0].AutoSync && c2.Projects[0].AutoStart
            && c2.Projects[0].Exclude == ProjectConfig.DefaultExclude && !File.ReadAllText(cfgFile).Contains("FilePath") && File.Exists(cfgFile + ".bak"), "pengaturan versi lama terbaca dan tersimpan");
        Directory.Delete(cfgDir, true);
        Func<string, string, ContainerInfo> ci = (st, s) => C("a", st, s);
        Ok(DockerInfo.Of(ci("running", "Up 3 minutes (healthy)")) == Health.Ok && DockerInfo.Of(ci("running", "Up 3 seconds (health: starting)")) == Health.Warn
            && DockerInfo.Of(ci("exited", "Exited (1) 2 hours ago")) == Health.Bad && DockerInfo.Of(ci("exited", "Exited (137) 2 hours ago")) == Health.Off
            && DockerInfo.Of(ci("exited", "Exited (0) 1 hour ago")) == Health.Off && DockerInfo.Of(ci("restarting", "Restarting (1)")) == Health.Bad, "warna status container");
        var up = ci("running", "Up 1 hour");
        var off = ci("exited", "Exited (0) 1 hour ago");
        Ok(DockerInfo.Of(new List<ContainerInfo> { up }, true) == Health.Ok && DockerInfo.Of(new List<ContainerInfo> { up, off }, null) == Health.Warn
            && DockerInfo.Of(new List<ContainerInfo> { up }, false) == Health.Warn && DockerInfo.Of(new List<ContainerInfo> { off }, null) == Health.Off && DockerInfo.Of(new List<ContainerInfo>(), null) == Health.Off, "warna status proyek");
        Ok(DockerInfo.LevelOf("SQLSTATE error: x") == LogLevel.Error && DockerInfo.LevelOf("found 0 errors") == LogLevel.Normal && DockerInfo.LevelOf("npm warn deprecated x") == LogLevel.Warn
            && DockerInfo.LevelOf("resources/views/errors.blade.php") != LogLevel.Warn && DockerInfo.LevelOf("GET /login 200") == LogLevel.Normal, "tingkat baris log");
        Ok(DockerInfo.Clean("\x1b[32mhalo\x1b[0m\r") == "halo", "kode warna terminal dibuang");
        Ok(!DockerInfo.MaskEnv("DB_PASSWORD=rahasia1").Contains("rahasia1") && !DockerInfo.MaskEnv("APP_KEY=base64:abc").Contains("abc") && !DockerInfo.MaskEnv("X_URL=mysql://u:rahasia1@h/db").Contains("rahasia1")
            && !DockerInfo.MaskText("run --password=rahasia1 -x").Contains("rahasia1") && DockerInfo.MaskEnv("DB_HOST=buku-db") == "DB_HOST=buku-db", "rahasia disamarkan");
        var insp = DockerInfo.ParseInspect("[{\"Id\":\"0123456789abcdef\",\"Created\":\"2026-12-24T16:00:00.123456789Z\",\"RestartCount\":2,\"State\":{\"Status\":\"exited\",\"Running\":false,\"ExitCode\":137,\"OOMKilled\":true},\"Config\":{\"Image\":\"x:1\",\"Cmd\":[\"a\",\"b\"],\"Env\":[\"B=1\",\"A_TOKEN=zz9\"]},\"HostConfig\":{\"PortBindings\":{\"80/tcp\":[{\"HostPort\":\"8000\"}]}},\"Mounts\":[{\"Type\":\"volume\",\"Name\":\"v\",\"Destination\":\"/d\"}]}]").ToDictionary(x => x.Name, x => x.Value);
        Ok(insp["Image"] == "x:1" && insp["Port"] == "8000 → 80/tcp" && insp["Volume"] == "v → /d" && insp["Kode keluar"].Contains("RAM") && insp["Perintah"] == "a b" && insp["Variabel"].Contains("B=1") && !insp["Variabel"].Contains("zz9"), "info container");
        Ok(QemuService.HasPanic("[ 0.9] Kernel panic - not syncing: IO-APIC + timer doesn't work!"), "deteksi kernel panic");
        Ok(QemuService.ParseSnapshots("Snapshot list:\nID        TAG               VM SIZE\n1         awal              0 B 2026-12-24\n").Single() == "awal", "baca snapshot");
        Ok(Shell.SafeName("buku-app") && !Shell.SafeName("-x") && !Shell.SafeName("a;b") && Shell.SafeName("getty@tty1.service"), "nama container/layanan");
        // Perintahnya harus sama persis dengan sebelum dipindah dari kode tampilan.
        Ok(string.Join("|", Enum.GetValues<ComposeCommand>().Select(DockerService.Arguments)) == "up -d|up -d --build|stop|restart|down", "perintah compose");
        Ok(string.Join("|", Enum.GetValues<ContainerCommand>().Select(x => DockerService.Script(x, "a"))) == "docker start a|docker stop a|docker restart a|docker rm -f a", "perintah container");
        Ok(string.Join("|", Enum.GetValues<UnitCommand>().Select(x => SystemService.Script(x, "ssh"))) == "systemctl start 'ssh.service'|systemctl stop 'ssh.service'|systemctl restart 'ssh.service'", "perintah layanan");
        Ok(Throws(() => DockerService.Script(ContainerCommand.Remove, "a; reboot")) && Throws(() => SystemService.ServiceLog("$(reboot)")) && Throws(() => new SystemService(null).Run(UnitCommand.Stop, "ssh", null, default)), "nama berbahaya dan penghentian SSH ditolak");
        Ok(SystemService.Parse("ssh.service loaded active running OpenBSD\nx.service not-found inactive dead x\n").Single().State == "active (running)", "baca daftar layanan");
        Ok(DockerService.ComposeScript(new ProjectConfig { VmDir = "/home/dev/a", ComposeFiles = "a.yml, b.yml" }, "up -d") ==
            "cd '/home/dev/a' && docker compose -f 'a.yml' -f 'b.yml' up -d", "perintah compose");

        var tmp = Path.Combine(Path.GetTempPath(), "vmc-" + Guid.NewGuid().ToString("N"), "config.json");
        var c = AppConfig.Load(tmp);
        c.Projects.Add(new ProjectConfig { Name = "Toko é" });
        c.Save();
        c.Save();
        Ok(AppConfig.Load(tmp).Projects.Single().Name == "Toko é", "simpan dan baca pengaturan");
        var held = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Delay(300).ContinueWith(_ => held.Dispose());
        Ok(!Throws(c.Save), "simpan pengaturan menunggu pemindai Windows melepas filenya");
        release.Wait();
        Directory.Delete(Path.GetDirectoryName(tmp), true);
    }
    static FileEntry E(long s, double m) => new FileEntry { Size = s, Mtime = m };

    static async Task Live(string part)
    {
        var root = Path.Combine(Path.GetTempPath(), "vmc-live-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var src = Path.Combine(root, "proyek uji");
        Directory.CreateDirectory(Path.Combine(src, "node_modules"));
        var cfg = AppConfig.Load(Path.Combine(root, "data", "config.json"));
        cfg.DockerTunnel = false;
        cfg.Extras = AppConfig.Load(AppConfig.DefaultPath()).Extras; // VM yang diuji adalah VM pengguna
        var name = "vmc-test-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        var p = new ProjectConfig { Name = "Uji", WindowsDir = src, VmDir = "/home/dev/" + name, Ports = "18765" };
        cfg.Projects.Add(p);
        using var ssh = new SshClient(cfg);
        var qemu = new QemuService(cfg, ssh);
        var docker = new DockerService(ssh);
        var status = new StatusService(cfg, ssh, qemu);
        Func<string, string> file = f => Path.Combine(src, f);
        try
        {
            if (part == "basic")
            {
                using (var q = qemu.FindProcess())
                using (var s = new System.Management.ManagementObjectSearcher("select CommandLine from Win32_Process where ProcessId=" + q.Id))
                    foreach (var o in s.Get())
                    {
                        var cl = Regex.Replace((string)o["CommandLine"], " +", " ").Trim();
                        // CPU dan RAM adalah pilihan pengguna, jadi diambil dari VM yang berjalan.
                        cfg.Cpus = int.Parse(Regex.Match(cl, @"-smp (\d+)").Groups[1].Value);
                        cfg.MemoryMb = int.Parse(Regex.Match(cl, @"-m (\d+)").Groups[1].Value);
                        var old = ",hostfwd=tcp:127.0.0.1:8000-:8000,hostfwd=tcp:127.0.0.1:5173-:5173,hostfwd=tcp:127.0.0.1:8080-:8080";
                        Ok(cl.Replace(old, "").EndsWith(qemu.QemuArgs(cl.Contains("-accel whpx"))), "argumen QEMU sama dengan VM yang berjalan, tanpa penerus port web");
                    }
                var logs = new List<string>();
                await qemu.Start(logs.Add);
                Ok(logs.Single() == "VM siap.", "Start saat VM sudah menyala tidak menyalakan ulang");
                Ok((await ssh.Run("id -u; echo \"kutip ' \\\" $HOME é\"", 30, true)).Out.StartsWith("0\nkutip ' \" "), "perintah root dan tanda kutip");
                Ok((await ssh.Run("exit 7")).Code == 7, "kode keluar diteruskan");
                var st = await status.Get();
                Ok(st.SshOk && st.DockerOk && st.MemTotal > 5000 && st.DiskTotal > 1000, "status: " + st.Containers.Count + " container, RAM " + st.MemUsed + "/" + st.MemTotal);

                return;
            }

            File.WriteAllText(file("a b's é日.txt"), "satu");
            File.WriteAllText(file("hapus.txt"), "x");
            File.WriteAllText(file("node_modules\\n.js"), "x");
            File.WriteAllText(file("compose.yml"), "services: {}\n");
            if (part == "log")
            {
                // Container sepi: justru kasus yang meninggalkan proses di VM jika tidak ditutup benar.
                Func<string, Task<int>> count = async pat => int.Parse((await ssh.Run("pgrep -fc -- " + Shell.Quote(pat) + " || true", 30)).Out.Trim());
                var got = new System.Collections.Concurrent.ConcurrentQueue<string>();
                var tail = new Random().Next(200, 100000); // unik, supaya sisa tes lain tidak ikut terhitung
                var mark = "vmc" + Guid.NewGuid().ToString("N").Substring(0, 8);
                using (var ls = new LogStream(ssh, "docker logs -f --tail " + tail + " portainer; echo " + mark, got.Enqueue))
                {
                    for (int i = 0; i < 120 && got.Count < 3; i++)
                        await Task.Delay(250); // login SSH bisa lama saat VM sibuk
                    Ok(got.Count >= 3 && !ls.Ended, "log langsung: " + got.Count + " baris, tetap tersambung");
                }
                int before = 1;
                for (int i = 0; i < 8 && before > 0; i++)
                {
                    await Task.Delay(500);
                    before = await count("[d]ocker logs -f --tail " + tail + " portainer");
                }
                Ok(before == 0, "proses log di VM berhenti saat ditutup");
                // Aplikasi mati mendadak: koneksi terbuka tetapi tidak ada tanda hidup.
                using (var q = Process.Start(ProcessRunner.Hidden(SshClient.SshExe, ssh.Options(true) + " " + ssh.Target + " " + SshClient.RemoteCommand(LogStream.Script("sleep 40", 4), false))))
                {
                    var t0 = DateTime.UtcNow;
                    bool ended = await Task.Run(() => q.WaitForExit(25000));
                    ProcessRunner.TryKill(q);
                    Ok(ended, "log tanpa tanda hidup berhenti sendiri: " + (int)(DateTime.UtcNow - t0).TotalSeconds + " dtk");
                }
                got = new System.Collections.Concurrent.ConcurrentQueue<string>();
                using (var ls = new LogStream(ssh, "echo satu; echo dua >&2; echo tiga", got.Enqueue))
                {
                    for (int i = 0; i < 40 && !ls.Ended; i++)
                        await Task.Delay(250);
                    await Task.Delay(300);
                    Ok(ls.Ended && string.Join(",", got.OrderBy(x => x)) == "dua,satu,tiga", "log container berhenti: lengkap lalu selesai");
                }
                Ok((await docker.Inspect("portainer")).Any(x => x.Name == "Image" && x.Value.Contains("portainer")), "info dari Docker asli");
                var stt = await docker.Stats(new[] { "portainer" });
                Ok(stt.Count == 1 && stt[0].Cpu.EndsWith("%"), "pemakaian dari Docker asli: " + (stt.Count == 1 ? stt[0].Cpu + " " + stt[0].Mem : "-"));
                return;
            }

            if (part == "conn")
            {
                Func<Task<int>> pending = async () =>
                {
                    for (int i = 0; i < 8; i++)
                    {
                        var r = await ssh.Run("ps -eo args | grep -cE '^sshd: .*[[](net|accepted)[]]'", 30);
                        if (int.TryParse(r.Out.Trim(), out int n))
                            return n;
                    }
                    throw new Exception("SSH terus menolak koneksi");
                };
                await ConnectionLive(cfg);
                int before = await pending();
                await Task.WhenAll(Enumerable.Range(0, 6).Select(i => status.Get()));
                await Task.Delay(1500);
                // Tes lain yang berjalan bersamaan juga membuka koneksi, tetapi cepat selesai. Yang menggantung bertahan sampai 2 menit.
                int after = await pending();
                for (int i = 0; i < 6 && after - before > 2; i++)
                {
                    await Task.Delay(3000);
                    after = await pending();
                }
                Ok(after - before <= 2, "cek status tidak meninggalkan koneksi menggantung (" + before + " -> " + after + ")");
                return;
            }

            if (part == "compose")
            {
                File.WriteAllText(file("compose.yml"), "services:\n  uji:\n    image: portainer/portainer-ce:latest\n");
                using (var s1 = new ProjectSync(ssh, p, m => { }))
                    await s1.Full(false);
                Ok((await ssh.Run(DockerService.ComposeScript(p, "up -d --pull never"), 120)).Ok, "compose up");
                try
                {
                    var s2 = await status.Get();
                    for (int i = 0; i < 3 && !s2.DockerOk; i++) // VM yang sibuk bisa terlambat menjawab
                        s2 = await status.Get();
                    Ok(s2.Containers.Any(c => c.Project == "Uji" && c.Running), "container dikenali sebagai milik proyek (Docker menjawab: " + s2.DockerOk + ")");
                    Ok((await ssh.Run(DockerService.ComposeScript(p, "stop"), 90)).Ok && !(await status.Get()).Containers.Any(c => c.Project == "Uji" && c.Running), "compose stop");
                }
                finally { Ok(ssh.Run(DockerService.ComposeScript(p, "down -v"), 90).Result.Ok, "compose down"); }
                return;
            }

            if (part == "cli")
            {
                await CliLive(ssh, root, name);
                return;
            }

            if (part == "vmc")
            {
                await VmcLive(ssh, root, name);
                return;
            }
            if (part == "jaga")
            {
                await StartGuardLive(ssh, root, name);
                return;
            }
            if (part == "paket-vm")
            {
                await PackageLive(ssh, root, name);
                return;
            }
            if (part == "port")
            {
                await SharedPortLive(ssh, root, name);
                return;
            }

            if (part == "cancel")
            {
                foreach (var root2 in new[] { false, true, false, true, false, true })
                {
                    string pid = null;
                    var run = ssh.Run("echo \"@@PID $$\"; sleep 50; echo x", 60, root2, l => { if (l.StartsWith("@@PID ")) pid = l.Substring(6).Trim(); });
                    while (pid == null && !run.IsCompleted)
                        await Task.Delay(200);
                    var t0 = DateTime.UtcNow; // sejak prosesnya berjalan: lamanya login SSH saat VM sibuk tidak ikut diukur
                    var k = await ssh.Run("kill -TERM -- -" + pid, 20, true);
                    var rr = await run;
                    double took = (DateTime.UtcNow - t0).TotalSeconds;
                    var left = await ssh.Run("kill -0 -- -" + pid + " 2>/dev/null", 20, true);
                    Ok(took < 30 && left.Code == 1, "pembatalan menghentikan proses di VM (root=" + root2 + ") pid=" + pid + " kill=" + k.Code + " " + k.Message + " run=" + rr.Code + " sisa=" + left.Code + " " + left.Message + " " + (int)took + "s");
                }
                return;
            }

            using (var sync = new ProjectSync(ssh, p, m => { }))
            {
                Ok((await sync.Full(false)).Sent == 3, "salinan pertama");
                Ok((await sync.Full(false)).Sent == 0, "salinan kedua tidak mengirim apa pun");
                Ok((await ssh.Run("cat " + Shell.Quote(p.VmDir + "/a b's é日.txt"))).Out.Trim() == "satu", "nama file dengan spasi, kutip, dan Unicode");
                await ssh.Run("echo diubah > " + p.VmDir + "/compose.yml; touch -d '+1 hour' " + p.VmDir + "/compose.yml " + p.VmDir + "/hapus.txt");
                var r = await sync.Full(false);
                Ok(r.Sent == 0 && r.Conflicts.Count == 1 && r.Conflicts[0] == "compose.yml", "perubahan di VM tidak ditimpa; isi sama bukan konflik");
                Ok((await sync.Full(true)).Sent == 2, "timpa paksa");

                sync.Watch();
                await sync.Pump();
                File.WriteAllText(file("live.txt"), "live");
                File.Delete(file("hapus.txt"));
                Directory.CreateDirectory(file("sub\\dalam"));
                File.WriteAllText(file("sub\\dalam\\z.txt"), "z");
                await Task.Delay(1200);
                await sync.Pump();
                Ok((await ssh.Run("cd " + p.VmDir + "; cat live.txt sub/dalam/z.txt; ls hapus.txt node_modules 2>/dev/null")).Out.Trim() == "livez", "perubahan langsung: kirim, hapus, subfolder");
            }
            await SyncGit(ssh, root, "/home/dev/" + name + "/git");
            await RealGit(ssh, new ProjectConfig { Name = "Git nyata", WindowsDir = Path.Combine(root, "git-nyata"), VmDir = "/home/dev/" + name + "/git-nyata", Exclude = ".git", FirstCopyOnly = "", UseGitIgnore = true });
            await TwoWayLive(ssh, root, "/home/dev/" + name + "/dua");
            var foreign = new ProjectConfig { Name = "Asing", WindowsDir = src, VmDir = p.VmDir, NewVmDir = true };
            using (var s = new ProjectSync(ssh, foreign, m => { }))
                Ok(await Refused(() => s.Full(false)) && foreign.NewVmDir, "folder VM yang sudah berisi file ditolak");
            foreign.VmDir += "-kosong";
            using (var s = new ProjectSync(ssh, foreign, m => { }))
                Ok((await s.Full(false)).Sent > 0 && !foreign.NewVmDir, "folder VM yang belum ada diterima");
            Ok((await VmFiles.UsedFolders(ssh)).Contains(p.VmDir) && !(await VmFiles.UsedFolders(ssh)).Contains("/home/dev/tidak-ada"), "folder VM yang terpakai dikenali");
            var ct = new CancellationTokenSource();
            var srv = ssh.Stream("cd " + p.VmDir + " && timeout 90 python3 -m http.server 18765 --bind 127.0.0.1", false, 100, _ => { }, ct.Token);
            await TunnelLive(cfg, p);
            ct.Cancel();
            await srv;
        }
        finally
        {
            ssh.Run("rm -rf -- /home/dev/" + name + " /home/dev/" + name + "-kosong /home/dev/.vmcontrol/sinkron/home_dev_" + name + "*").Wait();
            for (int i = 1; ; i++)
                try
                {
                    Directory.Delete(root, true);
                    break;
                }
                catch (Exception e) when (i < 10 && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(300); } // pemindai Windows bisa masih memegang file, dan .NET menolak junction pada percobaan pertama
        }
    }
}
