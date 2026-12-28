using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using VmControl;

/// <summary>docker.exe sungguhan ke VM sungguhan, dengan aplikasi tanpa jendela dan pengaturan sementara.</summary>
static partial class Tests
{
    /// <summary>Aplikasi tanpa jendela. Memakai satu thread tampilan seperti aslinya, karena CliHost bergantung padanya.</summary>
    sealed class HeadlessApp : IDisposable
    {
        readonly Dispatcher ui;
        readonly CliHost host;
        public readonly AppState App;
        public readonly FakeDialogs Dialogs = new FakeDialogs();

        public HeadlessApp(string config)
        {
            var ready = new TaskCompletionSource<Dispatcher>();
            var t = new Thread(() =>
            {
                var d = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
                ready.SetResult(d);
                Dispatcher.Run();
            })
            { IsBackground = true };
            t.Start();
            ui = ready.Task.Result;
            (App, host) = ui.Invoke(() =>
            {
                var app = new AppState(AppConfig.Load(config), Dialogs);
                app.Ssh.Trouble += detail => Console.WriteLine("      rincian koneksi " + DateTime.Now.ToString("HH:mm:ss.f") + ": " + detail);
                app.Config.DockerTunnel = false;
                var h = new CliHost(app, CliProtocol.InstanceId(config));
                h.Start();
                return (app, h);
            });
        }

        public T Get<T>(Func<AppState, T> read) => ui.Invoke(() => read(App));

        bool closed;
        public void Dispose()
        {
            if (closed)
                return;
            closed = true;
            ui.Invoke(() =>
            {
                host.Dispose();
                App.Shutdown();
            });
            ui.InvokeShutdown();
        }
    }

    /// <summary>Mendaftarkan folder seperti lewat halaman Proyek.</summary>
    static void Register(HeadlessApp app, params string[] dirs) => app.Get(a =>
    {
        foreach (var d in dirs)
            a.Config.Projects.Add(ProjectFinder.Find(a.Config, d).Project);
        a.Config.Save();
        return 0;
    });

    static async Task<(int Code, string Out, string Err)> RunDocker(string config, string cwd, params string[] args)
    {
        using var p = Process.Start(DockerStart(config, cwd, args));
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        p.StandardInput.Close();
        try
        {
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(4));
        }
        catch (TimeoutException)
        {
            p.Kill();
            return (-1, await output, "HABIS WAKTU " + await error);
        }
        return (p.ExitCode, (await output).Replace("\r", "").Trim(), (await error).Trim());
    }

    /// <summary>File buatan container dan hasil docker cp/save/export sudah ada di Windows saat perintahnya selesai.</summary>
    static async Task CliFiles(SshClient ssh, string config, HeadlessApp app, string a, string b, string image)
    {
        var p = app.Get(x => x.Config.Projects.Single(q => q.WindowsDir == a));
        app.Get(x => p.TwoWay = false);
        var r = await RunDocker(config, a, "compose", "cp", "uji:/app/isi.txt", "hasil.txt");
        Ok(r.Code != 0 && !File.Exists(Path.Combine(a, "hasil.txt")), "cp ke Windows ditolak selama perubahan VM tidak diambil: " + r.Err);
        app.Get(x => p.TwoWay = true);
        try
        {
            r = await RunDocker(config, a, "run", "--rm", "--network", "none", "--user", "12345:12345", "--entrypoint", "sh", "-v", ".:/w", image, "-c", "mkdir -p /w/buatan && echo container > /w/buatan/x.txt");
            Ok(r.Code == 0 && File.Exists(Path.Combine(a, "buatan", "x.txt")), "file dari container tanpa root ada di Windows saat perintahnya selesai: " + r.Code + " " + r.Err);
            r = await RunDocker(config, a, "run", "--rm", "--network", "none", "--entrypoint", "sh", "-v", ".:/w", image, "-c", "echo gagal > /w/gagal.txt; exit 9");
            Ok(r.Code == 9 && File.Exists(Path.Combine(a, "gagal.txt")), "kode keluar tetap diteruskan dan filenya tetap diambil: " + r.Code);
            File.WriteAllText(Path.Combine(a, "buatan", "x.txt"), "Windows");
            r = await RunDocker(config, a, "compose", "exec", "-T", "uji", "cat", "buatan/x.txt");
            Ok(r.Out == "Windows", "file buatan container bisa diubah dari Windows: " + r.Out + " " + r.Err);
            r = await RunDocker(config, a, "compose", "cp", "uji:/app/isi.txt", "hasil.txt");
            Ok(r.Code == 0 && File.Exists(Path.Combine(a, "hasil.txt")) && File.ReadAllText(Path.Combine(a, "hasil.txt")) == "dua", "docker compose cp ke Windows: " + r.Code + " " + r.Err);
            Directory.CreateDirectory(Path.Combine(a, "kosong"));
            r = await RunDocker(config, a, "compose", "cp", "uji:/app/isi.txt", "kosong");
            Ok(r.Code == 0 && File.Exists(Path.Combine(a, "kosong", "isi.txt")), "cp ke folder kosong di Windows masuk ke folder itu: " + r.Code + " " + r.Err);

            r = await RunDocker(config, a, "save", "-o", @"arsip\image.tar", image);
            var tar = new FileInfo(Path.Combine(a, "arsip", "image.tar"));
            Ok(r.Code == 0 && tar.Exists && tar.Length > 1000, "docker save -o ke Windows: " + (tar.Exists ? (tar.Length >> 20) + " MB" : "-") + " " + r.Err);
            r = await RunDocker(config, a, "load", "-i", @"arsip\image.tar");
            Ok(r.Code == 0 && r.Out.Contains("Loaded image"), "docker load -i dari Windows: " + r.Out + " " + r.Err);
        }
        finally
        {
            app.Get(x => p.TwoWay = false);
        }
    }

    static async Task CliLive(SshClient ssh, string root, string name)
    {
        // Image apa pun yang sudah ada dan punya sh; tidak ada yang diunduh.
        var image = (await ssh.Run("for i in $(docker image ls --format '{{.Repository}}:{{.Tag}}' | grep -v '<none>' | sort); do " +
            "docker run --rm --pull never --network none --entrypoint sh $i -c true >/dev/null 2>&1 && echo $i && break; done", 180)).Out.Trim();
        Ok(image != "", "image dengan sh tersedia di VM: " + image);
        if (image == "")
            return;

        var config = Path.Combine(root, "cli", "config.json");
        string a = Path.Combine(root, name + "-a"), b = Path.Combine(root, name + "-b"), api = Path.Combine(a, "Api");
        foreach (var d in new[] { a, b })
        {
            Directory.CreateDirectory(Path.Combine(d, ".git"));
            Directory.CreateDirectory(Path.Combine(d, "Api"));
            File.WriteAllText(Path.Combine(d, "compose.yml"), "services:\n  uji:\n    image: " + image + "\n    pull_policy: never\n    init: true\n    network_mode: none\n" +
                "    stop_grace_period: 1s\n    entrypoint: [\"sleep\", \"900\"]\n    working_dir: /app\n    volumes: [\".:/app:ro\"]\n");
        }
        const int port = 18767;
        File.AppendAllText(Path.Combine(a, "compose.yml"), "  web:\n    image: " + image + "\n    pull_policy: never\n    init: true\n    stop_grace_period: 1s\n    ports: [\"" + port + ":8080\"]\n" +
            "    entrypoint: [\"sh\", \"-c\", \"while :; do printf 'HTTP/1.1 200 OK\\\\r\\\\nContent-Length: 2\\\\r\\\\nConnection: close\\\\r\\\\n\\\\r\\\\nok' | nc -l -p 8080; done\"]\n");
        File.WriteAllText(Path.Combine(a, "isi.txt"), "satu");
        File.WriteAllText(Path.Combine(a, "hapus.txt"), "x");
        File.WriteAllText(Path.Combine(b, "lama.yml"), "services:\n  lama:\n    build: .\n");
        File.WriteAllText(Path.Combine(b, "Dockerfile"), "FROM " + image + "\nUSER root\nRUN sleep 300; echo " + name + "\n");
        var pidsBefore = (await ssh.Run("ls /tmp/vmcontrol-*.pid 2>/dev/null")).Out.Split('\n');

        try
        {
            using (var app = new HeadlessApp(config))
            {
                var r = await RunDocker(config, api, "compose", "up", "-d");
                Ok(r.Code == 1 && r.Err.Contains("is not registered") && app.Get(x => x.Config.Projects.Count) == 0, "folder yang belum terdaftar ditolak: " + r.Err);
                Register(app, a, b);
                r = await RunDocker(config, api, "compose", "up", "-d");
                var t2 = Stopwatch.StartNew();
                Ok(r.Code == 0, "docker compose up -d dari subfolder: " + r.Code + " " + r.Err);
                var p = app.Get(x => x.Config.Projects.SingleOrDefault(q => q.WindowsDir == a));
                Ok(p != null && await Eventually(() => app.Get(x => x.ContainersOf(p)).Any(c => c.Running)), "container dikenali sebagai milik proyek");

                Ok(r.Err.Contains("[VM Control]") && r.Err.Contains("localhost:" + app.Get(x => x.LocalPort(port))) && r.Out == "", "up -d menampilkan alamat di stderr: " + r.Err.Split('\n').Last());
                await RunDocker(config, api, "compose", "up", "-d");
                Console.WriteLine("      up -d tanpa perubahan: " + t2.Elapsed.TotalSeconds.ToString("0.0") + " detik");
                Ok(await Until(15, () => StatusService.CheckUrl("http://localhost:" + port)), "alamat itu langsung bisa dibuka tanpa mengatur port");
                Ok(await Until(10, () => app.Get(x => x.Web.Of(port)) == WebKind.Http), "port itu dikenali sebagai web");

                // Aplikasi uji ini tidak punya pengecekan berkala, jadi hanya docker events yang bisa memberitahunya.
                var t1 = Stopwatch.StartNew();
                await ssh.Run("docker kill " + name + "-a-web-1");
                Ok(await Until(8, () => app.Get(x => x.ContainersOf(p)).Any(c => c.Name.Contains("-web-") && !c.Running)), "container yang mati sendiri terlihat dalam " + t1.Elapsed.TotalSeconds.ToString("0.0") + " detik");
                Ok(await Until(5, () => !TunnelService.Listening().Contains(port)) && app.Dialogs.Notified.Count == 1, "portnya ditutup dan dilaporkan satu kali: " + string.Join(" | ", app.Dialogs.Notified));
                var busy = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, port);
                busy.Start();
                r = await RunDocker(config, a, "compose", "up", "-d");
                Ok(r.Code == 0 && r.Err.Contains("Port " + port + " is used by Tests.") && r.Err.Contains("localhost:" + (port + 1)), "port yang dipakai program Windows dialihkan: " + r.Err.Split('\n').Last());
                busy.Stop();

                File.WriteAllText(Path.Combine(a, "isi.txt"), "dua");
                r = await RunDocker(config, a, "compose", "exec", "-T", "uji", "cat", "isi.txt");
                Ok(r.Code == 0 && r.Out == "dua", "perubahan file langsung terlihat di container: " + r.Out + " " + r.Err);
                r = await RunDocker(config, a, "compose", "exec", "-T", "uji", "sh", "-c", "exit 7");
                Ok(r.Code == 7, "kode keluar diteruskan: " + r.Code);
                await CliFiles(ssh, config, app, a, b, image);

                var both = await Task.WhenAll(RunDocker(config, a, "compose", "ps", "-q"), RunDocker(config, b, "compose", "up", "-d"));
                Ok(both.All(x => x.Code == 0) && both[0].Out != "", "dua proyek bersamaan: " + string.Join(" | ", both.Select(x => x.Code + " " + x.Err)));

                using (var build = Process.Start(DockerStart(config, b, "compose", "-f", "lama.yml", "build")))
                {
                    _ = build.StandardOutput.ReadToEndAsync();
                    _ = build.StandardError.ReadToEndAsync();
                    build.StandardInput.Close();
                    // Tanda [] mencegah pgrep menemukan dirinya sendiri.
                    Func<Task<bool>> alive = async () => (await ssh.Run("pgrep -f 'sleep 300; echo [" + name[0] + "]" + name.Substring(1) + "'")).Out.Trim() != "";
                    var limit = DateTime.UtcNow.AddSeconds(90);
                    bool started = false;
                    while (!started && !build.HasExited && DateTime.UtcNow < limit)
                        started = await alive();
                    build.Kill();
                    var t0 = DateTime.UtcNow;
                    bool left = true;
                    while (left && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(30))
                        left = await alive();
                    Ok(started && !left, "terminal ditutup saat build: prosesnya di VM berhenti dalam " + (int)(DateTime.UtcNow - t0).TotalSeconds + " detik (sempat berjalan: " + started + ")");
                }
            }

            File.Delete(Path.Combine(a, "hapus.txt")); // selama aplikasi tertutup
            using (var app = new HeadlessApp(config))
            {
                var r = await RunDocker(config, a, "compose", "exec", "-T", "uji", "ls");
                Ok(r.Code == 0 && r.Out.Contains("isi.txt") && !r.Out.Contains("hapus.txt"), "file yang dihapus saat aplikasi tertutup hilang dari container: " + r.Out.Replace("\n", " ") + " " + r.Err);
                foreach (var d in new[] { a, b })
                {
                    r = await RunDocker(config, d, "compose", "down", "-v");
                    Ok(r.Code == 0, "docker compose down: " + r.Code + " " + r.Err);
                }
                Ok(app.Dialogs.Notified.Count == 0, "down dari terminal tidak memunculkan peringatan" + string.Concat(app.Dialogs.Notified.Select(n => "\n        " + n)));
            }

            string[] pids = null;
            for (int i = 0; i < 20 && (pids == null || pids.Length > 0); i++)
                pids = (await ssh.Run("sleep 1; ls /tmp/vmcontrol-*.pid 2>/dev/null")).Out.Split('\n').Except(pidsBefore).ToArray();
            Ok(pids.Length == 0, "tidak ada file PID tertinggal: " + string.Join(" ", pids));
        }
        finally
        {
            await ssh.Run("docker ps -aq --filter label=com.docker.compose.project=" + name + "-a | xargs -r docker rm -f; " +
                "docker ps -aq --filter label=com.docker.compose.project=" + name + "-b | xargs -r docker rm -f; " +
                "rm -rf -- /home/dev/" + name + "-a /home/dev/" + name + "-b", 90);
        }
    }
}
