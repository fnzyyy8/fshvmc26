using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Perintah vmc: memilih container, lalu mencobanya di VM sungguhan.</summary>
static partial class Tests
{
    static void PickService()
    {
        string line(string name, string service, string state, string dir, string source = null, string inside = "/app", string oneoff = "False") =>
            "{\"Name\":\"/" + name + "\",\"State\":\"" + state + "\",\"Labels\":{\"com.docker.compose.service\":\"" + service + "\",\"com.docker.compose.oneoff\":\"" + oneoff + "\",\"com.docker.compose.project.working_dir\":\"" + dir + "\"},\"Mounts\":[" +
            (source == null ? "{\"Type\":\"volume\",\"Source\":\"/var/lib/docker/volumes/x\",\"Destination\":\"/data\"}" : "{\"Type\":\"bind\",\"Source\":\"" + source + "\",\"Destination\":\"" + inside + "\"}") + "]}\n";
        var p = new ProjectConfig { Name = "Toko", VmDir = "/home/dev/toko" };
        var all = ServicePicker.Parse(line("toko-db-1", "db", "running", "/home/dev/toko") + line("toko-app-1", "app", "exited", "/home/dev/toko", "/home/dev/toko", "/var/www") +
            line("toko-app-run-1", "app", "running", "/home/dev/toko", "/home/dev/toko", "/var/www", "True") + line("toko-api-1", "api", "running", "/home/dev/toko/api") + line("lain-app-1", "app", "running", "/home/dev/toko-lain", "/home/dev/toko-lain") + "Error: No such object\n");
        Ok(all.Count == 4, "container sekali pakai dan pesan error dilewati: " + string.Join(" ", all.Select(c => c.Name)));
        var near = ServicePicker.Near(all, p, "/home/dev/toko/app/Http");
        Ok(string.Join(" ", near.Select(c => c.Name)) == "toko-app-1 toko-db-1", "hanya container proyek ini, dari file compose terdekat: " + string.Join(" ", near.Select(c => c.Name)));
        Ok(ServicePicker.Near(all, p, "/home/dev/toko/api/src").Single().Service == "api", "file compose di subfolder didahulukan");
        Ok(ServicePicker.Near(ServicePicker.Parse(line("m-api-1", "api", "running", "/home/dev/toko/api", "/home/dev/toko/api")), p, "/home/dev/toko/web").Count == 0, "container dari file compose di folder tetangga tidak dipakai");
        Ok(ServicePicker.Near(ServicePicker.Parse(line("m-app-1", "app", "running", "/home/dev/toko/docker", "/home/dev/toko")), p, "/home/dev/toko/src").Count == 1, "file compose di folder lain yang memasang folder ini tetap dipakai");
        Ok(ServicePicker.Services(near, p, "/home/dev/toko").Single() == "app", "layanan yang memasang folder proyek dipilih, database tidak");
        var app = near.Single(c => c.Service == "app");
        Ok(!app.Running && app.Inside("/home/dev/toko/app/Http") == "/var/www/app/Http" && app.Inside("/home/dev/toko") == "/var/www" && app.Inside("/home/dev/toko-lain") == null, "folder terminal diterjemahkan ke folder di container");
        Ok(new ServiceContainer("a", "a", "running", "", [("/home/dev/toko", "/")]).Inside("/home/dev/toko") == "/", "dipasang di akar container");

        var copied = ServicePicker.Parse(line("t-db-1", "db", "running", "/home/dev/toko") + line("t-web-1", "web", "running", "/home/dev/toko"));
        Ok(ServicePicker.Services(copied, p, "/home/dev/toko").Count == 2, "tidak ada petunjuk: semuanya ditawarkan");
        p.PortSets = [new PortSet { Files = "a", Guarded = [new GuardedService { Name = "web", Dockerfile = "/home/dev/toko/Dockerfile" }] }];
        Ok(ServicePicker.Services(copied, p, "/home/dev/toko").Single() == "web", "kode yang disalin ke image: layanan dari Dockerfile dipilih");

        Ok(ServicePicker.Argument(@".\src\a.js") == "./src/a.js" && ServicePicker.Argument(@"..\a") == "../a" && ServicePicker.Argument(@"App\Models\User") == @"App\Models\User" && ServicePicker.Argument(".") == ".", "hanya path yang jelas dari Windows yang diterjemahkan");
    }

    /// <summary>Container proyek mati atau belum ada: perintahnya berjalan di container sementara.</summary>
    static void OffContainer()
    {
        const string json = "{\"name\":\"toko\",\"services\":{" +
            "\"app\":{\"build\":{\"context\":\"/home/dev/toko\"},\"volumes\":[{\"type\":\"bind\",\"source\":\"/home/dev/toko\",\"target\":\"/var/www\"},{\"type\":\"volume\",\"source\":\"v\",\"target\":\"/var/www/vendor\"}]}," +
            "\"db\":{\"image\":\"mysql:8.4\",\"network_mode\":\"none\"}," +
            "\"web\":{\"image\":\"toko-web\",\"build\":{\"context\":\"/home/dev/toko/web\"}}}}";
        var all = TemporaryRun.Read(json);
        Ok(string.Join(" ", all.Select(s => s.Service + "=" + s.Name)) == "app=toko-app db=mysql:8.4 web=toko-web", "image setiap layanan, juga yang namanya dibuat compose: " + string.Join(" ", all.Select(s => s.Service + "=" + s.Name)));
        Ok(all[0].Inside("/home/dev/toko/app/Http") == "/var/www/app/Http", "folder terminal diterjemahkan dari file compose");
        Ok(string.Join(" ", TemporaryRun.Candidates(all, "/home/dev/toko")) == "app", "layanan yang memasang folder proyek dipilih");
        Ok(string.Join(" ", TemporaryRun.Candidates(all, "/home/dev/lain")) == "app web", "kode di dalam image: layanan yang dibangun dipilih, database tidak");
        Ok(TemporaryRun.Read("{\"name\":\"x\"}").Count == 0, "file compose tanpa layanan");

        var args = TemporaryRun.Arguments("app", "/var/www", "vmc-1", false, ["php", "artisan", "-v", "a b"]);
        var text = string.Join("|", args);
        Ok(text.EndsWith("|-w|/var/www|app|php|artisan|-v|a b") && text.Contains("|run|--rm|--no-deps|") && text.Contains("|--pull|never|") && text.Contains("|--entrypoint|env|") && text.Contains("|-T|"), "tanpa skrip start, layanan lain, dan unduhan: " + text);
        Ok(!TemporaryRun.Arguments("app", null, "vmc-1", true, ["sh"]).Any(a => a is "-T" or "-w"), "terminal interaktif, folder kerja bawaan image");
        Ok(DockerCommandLine.Parse(args) is { ComposeAt: 3, NeedsProject: true }, "dikenali sebagai perintah compose");

        var extra = TemporaryRun.Override(json, "app");
        Ok(extra.Contains("init: true") && extra.Contains(ComposePorts.WindowsHost) && !extra.Contains("\"db\""), "Ctrl+C sampai ke programnya, dan alamat laptop ini dikenal: " + extra);
        Ok(!TemporaryRun.Override(json, "db").Contains(ComposePorts.WindowsHost), "layanan tanpa jaringan tidak diberi alamat");

        var status = new VmStatus();
        StatusService.Parse("@@ps\ntoko-app-1\tx\trunning\tUp\t/home/dev/toko\t\tapp\t\nvmc-1\tx\trunning\tUp\t/home/dev/toko\t\tapp\t1\n@@dockerok\n@@end\n", status);
        Ok(status.Containers.Single().Name == "toko-app-1", "container sementara tidak dilaporkan mati oleh pengawas");
    }

    /// <summary>VM dipakai seperti komputer sendiri: alat, proyek tanpa file compose, dan tabel layanan.</summary>
    static void OwnComputer()
    {
        var near = new List<ServiceContainer>
        {
            new("t-app-1", "app", "running", "", []), new("t-vite-1", "vite", "running", "", []), new("t-db-1", "db", "running", "", [])
        };
        string route(string having, params string[] code) => string.Join(" ", ServicePicker.Route([.. code], near, having.Split(' ').ToHashSet()));
        Ok(route("t-app-1", "app", "vite") == "app" && route("t-vite-1", "app", "vite") == "vite", "layanan yang punya programnya dipilih");
        Ok(route("t-app-1 t-vite-1 t-db-1", "app", "vite") == "app vite", "beberapa layanan punya programnya: ditanyakan, tanpa database");
        Ok(route("t-db-1", "app", "vite") == "db", "hanya database yang punya programnya, misalnya mysql");
        Ok(route("", "app", "vite") == "app vite", "tidak ada yang punya: pilihannya tetap");
        near[1] = near[1] with { State = "exited" };
        Ok(route("t-db-1", "app", "vite") == "app vite", "layanan yang mati tidak diam-diam diganti database");

        var s = ToolInstaller.Script(["PHP", "composer", "npm", "redis-tools"]);
        Ok(s.Split("php-cli").Length == 2 && s.Contains("nodejs.org") && s.Contains("sha256sum -c") && s.Contains("dpkg-query -W -f='${Status}' redis-tools"), "vmc install: nama lain dikenali, satu kali saja, dan paket Ubuntu lain diterima");
        Ok(!ToolInstaller.Script(["php"]).Contains("nodejs.org") && s.Contains("NEEDRESTART_SUSPEND=1"), "node tidak ikut terpasang, dan Docker tidak dinyalakan ulang");
        Ok(Throws(() => ToolInstaller.Script(["-y"])) && Throws(() => ToolInstaller.Script(["a b"])) && Throws(() => ToolInstaller.Script(["a\nb"])), "nama paket yang bisa menjadi opsi atau perintah ditolak");
        Ok(ToolInstaller.For("composer") == "php" && ToolInstaller.For("npx") == "node" && ToolInstaller.For("mvn") == "java" && ToolInstaller.For("jq") == null, "alat yang belum ada: nama untuk vmc install");

        var here = LanguageCheck.Read("PHP\tOK\tPHP 8.3.6 (cli) (built: Jan 1 2026)\nGo\tOK\tgo version go1.22.2 linux/amd64\nJava\tRUSAK\terror 1.2\nrusak\n");
        var there = LanguageCheck.Read("PHP\tOK\tPHP 8.4.1\r\n");
        var languages = LanguageCheck.Table([("VM", here), ("app", there)]);
        Ok(languages == "\n  LANGUAGE   VM       app\n  PHP        8.3.6    8.4.1\n  Java       broken   -\n  Go         1.22.2   -", "vmc langs: tabel: " + languages);
        Ok(LanguageCheck.Missing([("VM", here), ("app", there)]) is var none && none.Contains("Rust") && !none.Contains("Java"), "vmc langs: yang tidak ditemukan");

        s = ToolInstaller.Script(["mysql", "psql", "redis-cli", "pnpm", "yarn"]);
        Ok(s.Contains("mysql-client") && s.Contains("postgresql-client") && s.Contains("redis-tools") && s.Contains("nodejs.org") && s.Contains("npm install -g") && !s.Contains("dpkg-query"), "nama program yang bukan nama paket dipetakan ke paket yang benar");

        var status = new VmStatus();
        StatusService.Parse("@@ports\n127.0.0.1\t5173\t/home/dev/toko/web\n[::1]\t5174\t/home/dev/toko\n0.0.0.0\t80\t/home/dev/toko\nrusak\n@@ps\ntoko-app-1\tx\trunning\tUp 1 minute\t/home/dev/toko\t0.0.0.0:8000->80/tcp\tapp\nlain\tx\texited\tExited (0)\t\t\n@@dockerok\n@@end\n", status);
        Ok(string.Join(" ", status.Apps.Select(a => a.Port.Host + ":" + a.Port.Port + a.Dir)) == "127.0.0.1:5173/home/dev/toko/web ::1:5174/home/dev/toko", "port aplikasi yang berjalan langsung di VM terbaca");
        Ok(status.Containers[0].Service == "app" && status.Containers[1].Service == "", "nama layanan terbaca");

        status.Containers.Add(new ContainerInfo { Name = "toko-db-1", Service = "db", State = "running", Status = "Up 1 minute (unhealthy)", Ports = "3306/tcp" });
        var table = CliHost.ServiceTable(status.Containers, [new PortState(8000, true, null, 8001)]);
        Ok(table == "\n  SERVICE   STATUS      ADDRESS\n  app       running     localhost:8001 (asked for 8000)\n  lain      exited\n  db        unhealthy", "tabel layanan: " + table);

        var root = TempDir();
        try
        {
            var c = AppConfig.Load(Path.Combine(root, "data", "config.json"));
            c.Projects.Clear();
            var sub = Directory.CreateDirectory(Path.Combine(root, "toko", "api", "src")).FullName;
            var toko = Path.Combine(root, "toko");
            var m = ProjectFinder.Find(c, toko, null, true);
            Ok(m.IsNew && m.Project.WindowsDir == toko && Throws(() => ProjectFinder.Find(c, toko)), "folder biasa menjadi proyek hanya lewat vmc init");
            Ok(!ProjectFinder.HasCompose(m.Project, sub), "tanpa file compose: berjalan langsung di VM");
            File.WriteAllText(Path.Combine(toko, "api", "compose.yaml"), "services: {}");
            Ok(ProjectFinder.HasCompose(m.Project, sub) && !ProjectFinder.HasCompose(m.Project, toko), "file compose di folder induk ditemukan, yang di subfolder tidak dihitung");
            Ok(ProjectFinder.Find(c, sub, null, true).Project.WindowsDir == Path.Combine(toko, "api"), "penanda proyek tetap didahulukan");
            Ok(Throws(() => ProjectFinder.Find(c, Path.GetPathRoot(root), null, true)), "akar drive tetap ditolak");
            var p = ProjectConfig.NewInVm(ProjectConfig.New());
            var skip = ProjectConfig.Split(p.Exclude);
            Ok(p.TwoWay && skip.Contains("vendor@composer.json") && ProjectSync.Matches("web/node_modules/a.js", skip) && !ProjectSync.Matches("composer.lock", skip), "file buatan perintah muncul di Windows, paketnya tidak");
        }
        finally { Directory.Delete(root, true); }

        KnownFolders();

        var said = VmControl.T.VmcNoContainer("Toko");
        Ok(said.StartsWith("Proyek Toko") && Lang.English(said).StartsWith("Project Toko") && Lang.Current == Language.Indonesian, "kalimat terminal berbahasa Inggris, aplikasinya tidak berubah");
        Ok(Lang.English(VmControl.T.AskCopy(VmControl.T.CopySize(3, 4, "C:\\x"))) is var nested && !nested.Contains("salin", StringComparison.OrdinalIgnoreCase) && Lang.English("lain") == "lain" && Lang.English(null) == null, "kalimat di dalam kalimat ikut diterjemahkan: " + nested);
    }

    /// <summary>Folder yang dilepas lalu didaftarkan lagi kembali ke folder VM lamanya, supaya database-nya tidak tampak kosong.</summary>
    static void KnownFolders()
    {
        var root = TempDir();
        try
        {
            var path = Path.Combine(root, "data", "config.json");
            var c = AppConfig.Load(path);
            var src = Directory.CreateDirectory(Path.Combine(root, "klon2026")).FullName;
            c.Add(new ProjectConfig { Name = "Klon", WindowsDir = src, VmDir = "/home/dev/klon", ComposeFiles = "a.yml, b.yml", TwoWay = true });
            c.Save();
            c.Remove(c.Projects.Single());
            c.Save();
            c = AppConfig.Load(path);
            var m = ProjectFinder.Find(c, src, null, true);
            Ok(c.Projects.Count == 0 && m is { IsNew: true, Known: true } && m.Project is { Name: "Klon", VmDir: "/home/dev/klon", ComposeFiles: "a.yml, b.yml", TwoWay: true }, "folder yang dilepas: folder VM dan setelannya diingat: " + m.Project.VmDir);
            Ok(ProjectFinder.Find(c, src, null, true, false).Project.VmDir == "/home/dev/klon2026", "pengguna boleh memulai dari awal");
            c.Projects.Add(new ProjectConfig { Name = "Lain", WindowsDir = Path.Combine(root, "lain"), VmDir = "/home/dev/klon" });
            Ok(!ProjectFinder.Find(c, src, null, true).Known, "folder VM yang sudah dipakai proyek lain tidak dikembalikan");
            c.Projects.Clear();
            c.Add(m.Project);
            Ok(c.Removed.Count == 0, "yang terdaftar lagi tidak diingat dua kali");

            // Setelan versi lama tidak punya daftar proyek yang dilepas.
            string old(string projects) => "{\"User\":\"dev\",\"Projects\":[" + projects + "]}";
            File.WriteAllText(path, old(""));
            File.WriteAllText(path + ".bak", old("{\"Name\":\"Klon\",\"WindowsDir\":" + System.Text.Json.JsonSerializer.Serialize(src) + ",\"VmDir\":\"/home/dev/klon\",\"ComposeFiles\":\"a.yml, b.yml\"}"));
            c = AppConfig.Load(path);
            Ok(ProjectFinder.Find(c, src, null, true).Project is { VmDir: "/home/dev/klon", ComposeFiles: "a.yml, b.yml" }, "proyek yang dilepas di versi lama diambil dari setelan cadangan");
            c.Save();
            Ok(AppConfig.Load(path).Removed.Count == 1, "tetap diingat setelah setelan cadangan ditimpa");

            // Hanya catatan sinkronisasinya yang tersisa.
            File.WriteAllText(path + ".bak", "rusak");
            File.WriteAllText(path, old(""));
            c = AppConfig.Load(path);
            Ok(!ProjectFinder.Find(c, src, null, true).Known, "folder yang belum pernah terdaftar adalah proyek baru");
            var record = SyncRecord.Load(SyncRecord.PathFor(c.DataDir, "/home/dev/klon_lama"));
            record.Reset(src);
            record.Token = "x";
            record.Save();
            m = ProjectFinder.Find(c, src, null, true);
            Ok(m.Known && m.Project is { VmDir: "/home/dev/klon_lama", Name: "klon2026", TwoWay: true }, "folder VM lama dikenali dari catatan sinkronisasi");
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task<(int Code, string Out, string Err)> RunVmc(string exe, string config, string cwd, params string[] args)
    {
        var start = DockerStart(config, cwd, args);
        start.FileName = exe;
        using var p = Process.Start(start);
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        p.StandardInput.Close();
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        return (p.ExitCode, (await output).Replace("\r", "").Trim(), (await error).Trim());
    }

    static async Task VmcLive(SshClient ssh, string root, string name)
    {
        if (!(await ssh.Run("docker image inspect alpine >/dev/null 2>&1 && echo ADA")).Out.Contains("ADA"))
        {
            Ok(false, "image alpine tersedia di VM"); // tidak ada yang diunduh
            return;
        }
        var config = Path.Combine(root, "vmc", "config.json");
        var exe = VmcExe(Directory.CreateDirectory(Path.Combine(root, "vmc")).FullName);
        var dir = Path.Combine(root, name + "-vmc");
        var sub = Directory.CreateDirectory(Path.Combine(dir, "Src")).FullName;
        Directory.CreateDirectory(Path.Combine(dir, ".git"));
        string service(string n, string more) => "  " + n + ":\n    image: alpine\n    pull_policy: never\n    init: true\n    network_mode: none\n    stop_grace_period: 1s\n    command: [\"sleep\", \"600\"]\n" + more;
        var compose = "services:\n" + service("app", "    working_dir: /app\n    restart: unless-stopped\n    entrypoint: [\"sh\", \"-c\", \"touch /app/skrip-start; exec \\\"$$@\\\"\", \"sh\"]\n    volumes: [\".:/app\"]\n") + service("db", "");
        File.WriteAllText(Path.Combine(dir, "compose.yaml"), compose);
        File.WriteAllText(Path.Combine(sub, "a.sh"), "echo dari-skrip \"$1\"\n");
        Task<(int Code, string Out, string Err)> vmc(string cwd, params string[] args) => RunVmc(exe, config, cwd, args);
        string extra = null;
        try
        {
            using var app = new HeadlessApp(config);
            var r = await vmc(dir, "ls");
            Ok(r.Code == 1 && r.Err.Contains("is not registered") && app.Get(a => a.Config.Projects.Count) == 0, "sebelum didaftarkan: " + r.Err);
            r = await vmc(dir, "docker", "compose", "up", "-d");
            Ok(r.Code == 1 && r.Err.Contains("is not registered") && app.Get(a => a.Config.Projects.Count) == 0, "vmc docker compose up tidak mendaftarkan: " + r.Err);
            r = await vmc(dir, "init");
            Ok(r.Code == 0 && r.Err.Contains("is registered") && app.Get(a => a.Config.Projects.Single()) is { TwoWay: true } && AppConfig.Load(config).Projects.Count == 1, "vmc init mendaftarkan: " + r.Err);
            r = await vmc(dir, "docker", "compose", "up", "-d");
            Ok(r.Code == 0 && r.Err.Contains("SERVICE") && r.Err.Contains("  app       running") && r.Err.Contains("  db        running"), "vmc docker compose up -d menampilkan tabel layanan: " + r.Err);
            extra = app.Get(a => a.Keeper.FileFor(a.Config.Projects.Single(), CliPlan.SetOf(a.Config.Projects.Single()), true)?.Path);
            r = await vmc(sub, "ping");
            Ok(r.Code == 0 && r.Err.Contains(name + "-vmc is registered in VM Control.") && r.Err.Contains("Folder: " + dir) && r.Err.EndsWith("VM: on"), "vmc ping: " + r.Err);
            r = await vmc(sub, "langs");
            Ok(r.Code == 0 && r.Err.Contains("LANGUAGE") && System.Text.RegularExpressions.Regex.IsMatch(r.Err, @"LANGUAGE +VM +app +db") && System.Text.RegularExpressions.Regex.IsMatch(r.Err, @"Perl +5\.\d+[.\d]* +- +-"), "vmc langs: VM dan container: " + r.Err);
            r = await vmc(dir, "init");
            Ok(r.Code == 0 && r.Err.Contains("is already registered") && app.Get(a => a.Config.Projects.Count) == 1, "vmc init kedua kali: " + r.Err);
            r = await vmc(sub, "pwd");
            Ok(r is { Code: 0, Out: "/app/Src", Err: "" }, "dijalankan di container, di folder yang sama, tanpa pesan tambahan: " + r.Out + " " + r.Err);
            r = await vmc(sub, "sh", @".\a.sh", @"App\Models $HOME 'x' ""y""");
            Ok(r.Out == @"dari-skrip App\Models $HOME 'x' ""y""", "path Windows diterjemahkan, argumen lain utuh: " + r.Out + r.Err);
            File.WriteAllText(Path.Combine(sub, "a.sh"), "echo baru\nexit 7\n");
            r = await vmc(sub, "sh", "a.sh");
            Ok(r.Code == 7 && r.Out == "baru", "simpanan terakhir ikut, dan kode keluar diteruskan: " + r.Code + " " + r.Out);
            r = await vmc(dir, "tidak-ada-program");
            Ok(r.Code is 126 or 127, "program yang tidak ada: kode dari docker: " + r.Code + " " + r.Err);
            r = await vmc(dir, "-e", "UJI=a b'c", "-e", @"LETAK=" + sub, "sh", "-c", "echo \"$UJI|$LETAK|$1\"", "x", "--file=" + Path.Combine(dir, "src", "a.sh"));
            Ok(r.Out == "a b'c|/app/Src|--file=/app/Src/a.sh", "variabel dan path absolut di container: " + r.Out + " " + r.Err);
            r = await RunGitBash(exe, config, sub, "vmc ls /etc/hostname \"$PWD/a.sh\" && vmc docker compose exec -T app ls /etc/hostname");
            Ok(r.Code == 0 && r.Out == "/app/Src/a.sh\n/etc/hostname\n/etc/hostname", "Git Bash: path Linux dan path proyek: " + r.Out + " " + r.Err);
            r = await vmc(dir, "-s", "db", "sh", "-c", "pwd; ls /app");
            Ok(r.Code != 0 && r.Out == "/" && app.Get(a => a.Config.Projects.Single().Services.Count) == 0, "-s: layanan lain, sekali saja: " + r.Out);
            r = await vmc(dir, "-s", "salah", "ls");
            Ok(r.Code == 1 && r.Err.Contains("app, db"), "layanan yang salah: " + r.Err);

            // Dua layanan memasang folder yang sama.
            File.WriteAllText(Path.Combine(dir, "compose.yaml"), compose + service("antrean", "    volumes: [\".:/kerja\"]\n"));
            await vmc(dir, "docker", "compose", "up", "-d");
            r = await vmc(dir, "pwd");
            Ok(r.Code == 1 && r.Out == "" && r.Err.Contains("antrean, app") && r.Err.Contains("vmc -s antrean"), "beberapa layanan tanpa terminal untuk bertanya: " + r.Err);
            r = await vmc(dir, "-s", "antrean");
            Ok(r.Code == 0 && r.Err.Contains("antrean") && (await vmc(dir, "pwd")).Out == "/kerja" && AppConfig.Load(config).Projects.Single().Services.Values.Single() == "antrean", "pilihan diingat: " + r.Err);

            await vmc(dir, "docker", "compose", "stop");
            async Task<string> containers(string which) => (await ssh.Run("docker ps " + which + " --filter label=com.docker.compose.project=" + name + "-vmc --format '{{.Names}}'")).Out.Trim();
            var old = await containers("-a");
            File.Delete(Path.Combine(dir, "skrip-start"));
            r = await vmc(sub, "sh", "-c", "pwd; echo isi > dari-sementara.txt; exit 7");
            Ok(r is { Code: 7, Out: "/kerja/Src" } && r.Err.StartsWith("[VM Control]") && r.Err.Contains("temporary container") && !r.Err.Contains('\n'), "container mati: berjalan di container sementara, dan kode keluar diteruskan: " + r.Code + " " + r.Out + " " + r.Err);
            Ok(File.Exists(Path.Combine(sub, "dari-sementara.txt")), "file buatannya muncul di Windows");
            r = await vmc(sub, "-e", "UJI=satu dua", "sh", "-c", "echo \"$UJI|$1\"", "x", Path.Combine(sub, "a.sh"));
            Ok(r.Out == "satu dua|/kerja/Src/a.sh", "variabel dan path absolut di container sementara: " + r.Out + " " + r.Err);
            r = await vmc(sub, "-s", "app", "sh", "-c", "pwd; ls /app");
            Ok(r.Code == 0 && r.Out.StartsWith("/app/Src") && !r.Out.Contains("skrip-start"), "skrip start tidak dijalankan: " + r.Out + " " + r.Err);
            Ok(await containers("") == "" && await containers("-a") == old, "container proyek tidak dinyalakan, dan yang sementara dihapus");
            r = await vmc(dir, "tidak-ada-program");
            Ok(r.Code is 126 or 127, "program yang tidak ada di container sementara: " + r.Code + " " + r.Err);

            var start = DockerStart(config, dir, "sleep", "300");
            start.FileName = exe;
            using (var waiting = Process.Start(start))
            {
                _ = waiting.StandardOutput.ReadToEndAsync();
                _ = waiting.StandardError.ReadToEndAsync();
                async Task<bool> until(bool running)
                {
                    for (int i = 0; i < 80; i++, await Task.Delay(500))
                        if ((await containers("") != "") == running)
                            return true;
                    return false;
                }
                Ok(await until(true), "container sementara berjalan selama perintahnya berjalan");
                await vmc(dir, "docker", "ps"); // status dibaca ulang
                Ok(app.Get(a => a.Status.Containers.All(c => !System.Text.RegularExpressions.Regex.IsMatch(c.Name, "^vmc-[0-9a-f]{12}$"))), "container sementara tidak tampil di aplikasi");
                waiting.Kill(true);
                Ok(await until(false) && await containers("-a") == old, "terminal ditutup: container sementara dihapus");
            }

            await vmc(dir, "docker", "compose", "down");
            r = await vmc(dir, "pwd");
            Ok(r is { Code: 0, Out: "/kerja" } && await containers("-a") == "", "setelah down: tetap berjalan, tanpa meninggalkan container: " + r.Out + " " + r.Err);
            r = await vmc(dir, "-s", "salah", "ls");
            Ok(r.Code == 1 && r.Err.Contains("antrean, app, db"), "setelah down: layanan yang salah: " + r.Err);
            File.WriteAllText(Path.Combine(dir, "compose.yaml"), "services:\n  baru:\n    build: .\n");
            r = await vmc(dir, "ls");
            Ok(r.Code == 1 && r.Out == "" && r.Err.Contains("has not been built yet") && r.Err.Contains("vmc docker compose up -d"), "image belum pernah dibuat: " + r.Err);
            File.WriteAllText(Path.Combine(dir, "compose.yaml"), "services: [\n");
            r = await vmc(dir, "ls");
            Ok(r.Code == 1 && r.Err.Contains("Compose files of"), "file compose salah: " + r.Err);
            await DirectLive(app, ssh, vmc, exe, config, Directory.CreateDirectory(Path.Combine(root, name + "-langsung")).FullName);
        }
        finally
        {
            await ssh.Run("docker ps -aq --filter label=com.docker.compose.project=" + name + "-vmc | xargs -r docker rm -f; rm -rf -- /home/dev/" + name + "-vmc /home/dev/" + name + "-langsung" + (extra == null ? "" : "; rm -f -- " + Shell.Quote(extra)), 90);
        }
    }

    /// <summary>Proyek tanpa file compose. Hanya memakai program yang selalu ada di Ubuntu, jadi tidak ada yang dipasang.</summary>
    static async Task DirectLive(HeadlessApp app, SshClient ssh, Func<string, string[], Task<(int Code, string Out, string Err)>> vmc, string exe, string config, string dir)
    {
        var r = await vmc(dir, ["pwd"]);
        Ok(r.Code == 1 && r.Out == "" && r.Err.Contains("is not registered"), "folder kosong yang belum terdaftar ditolak: " + r.Err);
        await vmc(dir, ["init"]);
        r = await vmc(dir, ["sh", "-c", "pwd; mkdir -p src vendor; echo {} > composer.json; echo satu > src/a.txt; echo x > vendor/b.txt"]);
        var p = app.Get(a => a.Config.Projects.SingleOrDefault(x => x.WindowsDir == dir));
        Ok(r.Code == 0 && r.Out == p?.VmDir && p.TwoWay, "folder kosong langsung bisa dipakai, di folder yang sama di VM: " + r.Out + " " + r.Err);
        Ok(File.Exists(Path.Combine(dir, "src", "a.txt")) && !Directory.Exists(Path.Combine(dir, "vendor")), "file buatan perintah sudah ada di Windows saat selesai, vendor tidak");
        File.WriteAllText(Path.Combine(dir, "src", "a.txt"), "dua");
        r = await vmc(Path.Combine(dir, "src"), ["cat", @".\a.txt"]);
        Ok(r is { Code: 0, Out: "dua", Err: "" }, "perubahan di Windows langsung terbaca, tanpa pesan tambahan: " + r.Out + " " + r.Err);
        r = await vmc(dir, ["-e", "UJI=satu dua", "sh", "-c", "echo \"$UJI\"; cat \"$1\"", "x", Path.Combine(dir, "src", "a.txt")]);
        Ok(r.Out == "satu dua\ndua", "variabel dan path absolut langsung di VM: " + r.Out + " " + r.Err);
        r = await vmc(dir, ["sh", "-c", "exit 7"]);
        Ok(r.Code == 7, "kode keluar diteruskan: " + r.Code);
        r = await vmc(dir, ["tidak-ada-program"]);
        Ok(r.Code == 127 && r.Err.EndsWith("[VM Control] tidak-ada-program is not installed in the VM. Find the Ubuntu package that contains it, then run: vmc install PACKAGE"), "alat yang belum ada dijelaskan: " + r.Code + " " + r.Err);

        r = await vmc(dir, ["sh", "-c", "mkdir -p toko/vendor/x toko/views/vendor; echo {} > toko/composer.json; echo x > toko/views/vendor/m.txt; for i in $(seq 1500); do echo $i > toko/vendor/x/$i.php; done"]);
        Ok(r.Code == 0 && File.Exists(Path.Combine(dir, "toko", "composer.json")) && File.Exists(Path.Combine(dir, "toko", "views", "vendor", "m.txt")) && !Directory.Exists(Path.Combine(dir, "toko", "vendor")), "vendor di subfolder tetap di VM, folder vendor lain muncul: " + r.Err);

        int port = new Random().Next(20000, 30000);
        var start = DockerStart(config, dir, "python3", "-m", "http.server", port.ToString(), "--bind", "127.0.0.1");
        start.FileName = exe;
        using (var server = Process.Start(start))
        {
            var output = server.StandardOutput.ReadToEndAsync();
            var error = server.StandardError.ReadToEndAsync();
            bool open = false;
            for (int i = 0; i < 60 && !open; i++)
            {
                await Task.Delay(500);
                open = await Task.Run(() => TunnelService.Listening().Contains(port) && StatusService.CheckUrl("http://localhost:" + port + "/src/a.txt"));
            }
            Ok(open, "aplikasi yang berjalan langsung di VM terbuka di localhost:" + port);
            Ok(app.Get(a => a.OwnerOf(port)?.Name) == p.Name, "portnya dikenali sebagai milik proyek ini");
            server.Kill(true);
            bool gone = false;
            for (int i = 0; i < 40 && !gone; i++)
            {
                await Task.Delay(500);
                gone = !(await ssh.Run("ss -Hltn")).Out.Contains(":" + port + " ");
            }
            Ok(gone, "terminal ditutup: aplikasinya ikut berhenti di VM");
        }

        // Port yang sama dipakai program Windows, lalu VM Control ditutup selagi aplikasinya berjalan.
        port++;
        using var busy = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
        busy.Start();
        start = DockerStart(config, dir, "python3", "-m", "http.server", port.ToString(), "--bind", "127.0.0.1");
        start.FileName = exe;
        using (var server = Process.Start(start))
        {
            var output = server.StandardOutput.ReadToEndAsync();
            var said = new List<string>();
            server.ErrorDataReceived += (s, e) => { lock (said) said.Add(e.Data ?? ""); };
            server.BeginErrorReadLine();
            string line = null;
            for (int i = 0; i < 40 && line == null; i++)
            {
                await Task.Delay(500);
                lock (said)
                    line = said.FirstOrDefault(x => x.Contains("Address: localhost:"));
            }
            Ok(line != null && !line.Contains("localhost:" + port + " ") && !line.EndsWith("localhost:" + port), "terminal menampilkan alamat Windows yang sebenarnya, bukan port " + port + ": " + line);
            app.Dispose();
            bool gone = false;
            for (int i = 0; i < 20 && !gone; i++)
            {
                gone = !(await ssh.Run("ss -Hltn")).Out.Contains(":" + port + " ");
                await Task.Delay(500);
            }
            Ok(gone, "VM Control ditutup: aplikasinya tidak tertinggal di VM");
            if (!server.WaitForExit(5000))
                server.Kill(true);
        }
    }
}
