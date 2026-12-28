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
        var compose = "services:\n" + service("app", "    working_dir: /app\n    volumes: [\".:/app\"]\n") + service("db", "");
        File.WriteAllText(Path.Combine(dir, "compose.yaml"), compose);
        File.WriteAllText(Path.Combine(sub, "a.sh"), "echo dari-skrip \"$1\"\n");
        Task<(int Code, string Out, string Err)> vmc(string cwd, params string[] args) => RunVmc(exe, config, cwd, args);
        string extra = null;
        try
        {
            using var app = new HeadlessApp(config);
            var r = await vmc(dir, "ls");
            Ok(r.Code == 1 && r.Err.Contains("belum terhubung") && app.Get(a => a.Config.Projects.Count) == 0, "sebelum dijalankan: " + r.Err);
            r = await vmc(dir, "docker", "compose", "up", "-d");
            Ok(r.Code == 0, "vmc docker compose up -d: " + r.Err);
            extra = app.Get(a => a.Keeper.FileFor(a.Config.Projects.Single(), CliPlan.SetOf(a.Config.Projects.Single()), true)?.Path);
            r = await vmc(sub, "pwd");
            Ok(r is { Code: 0, Out: "/app/Src", Err: "" }, "dijalankan di container, di folder yang sama, tanpa pesan tambahan: " + r.Out + " " + r.Err);
            r = await vmc(sub, "sh", @".\a.sh", @"App\Models $HOME 'x' ""y""");
            Ok(r.Out == @"dari-skrip App\Models $HOME 'x' ""y""", "path Windows diterjemahkan, argumen lain utuh: " + r.Out + r.Err);
            File.WriteAllText(Path.Combine(sub, "a.sh"), "echo baru\nexit 7\n");
            r = await vmc(sub, "sh", "a.sh");
            Ok(r.Code == 7 && r.Out == "baru", "simpanan terakhir ikut, dan kode keluar diteruskan: " + r.Code + " " + r.Out);
            r = await vmc(dir, "tidak-ada-program");
            Ok(r.Code is 126 or 127, "program yang tidak ada: kode dari docker: " + r.Code + " " + r.Err);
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
            r = await vmc(dir, "pwd");
            var states = (await ssh.Run("docker ps -q --filter label=com.docker.compose.project=" + name + "-vmc")).Out.Trim();
            Ok(r.Code == 1 && r.Out == "" && r.Err.Contains(name + "-vmc-antrean-1 mati") && states == "", "container mati: ditolak dan tidak dinyalakan: " + r.Err);
            await vmc(dir, "docker", "compose", "down");
            r = await vmc(dir, "pwd");
            Ok(r.Code == 1 && r.Err.Contains("belum punya container"), "setelah down: " + r.Err);
        }
        finally
        {
            await ssh.Run("docker ps -aq --filter label=com.docker.compose.project=" + name + "-vmc | xargs -r docker rm -f; rm -rf -- /home/dev/" + name + "-vmc" + (extra == null ? "" : "; rm -f -- " + Shell.Quote(extra)), 90);
        }
    }
}
