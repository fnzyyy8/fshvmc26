using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading.Tasks;
using VmControl;

/// <summary>
/// Dua proyek sungguhan di VM yang meminta port sama, lewat docker.exe.
/// VM Control milik pengguna yang sedang terbuka juga membuka port container ini, jadi port Windows-nya bisa bergeser. Yang diperiksa port VM-nya.
/// </summary>
static partial class Tests
{
    static async Task SharedPortLive(SshClient ssh, string root, string name)
    {
        if (!(await ssh.Run("docker image inspect alpine >/dev/null 2>&1 && echo ADA")).Out.Contains("ADA"))
        {
            Ok(false, "image alpine tersedia di VM"); // tidak ada yang diunduh
            return;
        }
        var config = Path.Combine(root, "port", "config.json");
        int port = FreeRun(6);
        string[] dirs = [Path.Combine(root, name + "-toko"), Path.Combine(root, name + "-gudang")];
        foreach (var d in dirs)
        {
            Directory.CreateDirectory(Path.Combine(d, ".git"));
            var who = Path.GetFileName(d);
            File.WriteAllText(Path.Combine(d, ".env"), "PORT=" + port + "\n");
            File.WriteAllText(Path.Combine(d, "compose.yaml"), "services:\n  web:\n    image: alpine\n    pull_policy: never\n    init: true\n    restart: unless-stopped\n    stop_grace_period: 1s\n    volumes: [\".:/app\", \"data:/data\"]\n" +
                "    ports: [\"${PORT}:8080\", \"127.0.0.1:" + (port + 3) + ":8081\"]\n" +
                "    entrypoint: [\"sh\", \"-c\", \"while :; do printf 'HTTP/1.1 200 OK\\\\r\\\\nContent-Length: " + who.Length + "\\\\r\\\\nConnection: close\\\\r\\\\n\\\\r\\\\n" + who + "' | nc -l -p 8080; done\"]\nvolumes:\n  data:\n");
        }
        string files(string d) => string.Join("\n", Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(f => Path.GetFileName(f) + " " + PortKeeper.Hash(File.ReadAllText(f))));
        var before = dirs.Select(files).ToList();
        async Task<string> page(int p)
        {
            using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
            for (int i = 0; i < 40; i++)
                try
                {
                    return await web.GetStringAsync("http://localhost:" + p + "/");
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { await Task.Delay(250); }
            return "";
        }
        string toko = Path.GetFileName(dirs[0]), gudang = Path.GetFileName(dirs[1]);
        async Task<string> id(string project) => (await ssh.Run("docker ps -q --no-trunc --filter label=com.docker.compose.project=" + project)).Out.Trim();
        var extra = new string[0];
        try
        {
            int moved;
            using (var app = new HeadlessApp(config))
            {
                Register(app, dirs);
                var both = await Task.WhenAll(dirs.Select(d => RunDocker(config, d, "compose", "up", "-d")));
                Ok(both.All(r => r.Code == 0), "dua proyek dengan port yang sama dijalankan bersamaan: " + string.Join(" | ", both.Select(r => r.Code + " " + r.Err)));
                var maps = app.Get(a => a.Config.Projects.ToDictionary(p => p.Name, p => p.VmPort(port)));
                extra = app.Get(a => a.Config.Projects.Select(p => a.Keeper.FileFor(p, CliPlan.SetOf(p), true)).Where(f => f != null).Select(f => f.Path).ToArray());
                int shifted = app.Get(a => a.Config.Projects.Count(p => a.Keeper.FileFor(p, CliPlan.SetOf(p)) != null));
                Ok(maps.Values.Order().SequenceEqual([port, port + 1]) && extra.Length == 2 && shifted == 1, "satu proyek dialihkan ke port berikutnya: " + string.Join(" ", maps));
                Ok(await page(maps[toko]) == toko && await page(maps[gudang]) == gudang, "keduanya terbuka di alamatnya masing-masing");
                using (var windows = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\nContent-Length: 7\r\nConnection: close\r\n\r\nWindows")))
                    foreach (var d in dirs)
                    {
                        var got = await RunDocker(config, d, "compose", "exec", "-T", "web", "wget", "-T", "10", "-qO-", "http://host.docker.internal:" + windows.Port + "/");
                        Ok(got.Code == 0 && got.Out.Contains("Windows"), "container memanggil program di Windows lewat host.docker.internal: " + got.Out + got.Err);
                    }
                // Yang dialihkan bisa yang mana saja, karena keduanya dijalankan bersamaan.
                if (maps[gudang] == port)
                {
                    (toko, gudang) = (gudang, toko);
                    Array.Reverse(dirs);
                    before.Reverse();
                }
                moved = port + 1;
                var r = both.Single(x => x.Err.Contains("is used by"));
                Ok(r.Err.Contains("Port " + port + " is used by " + toko + ". " + gudang + " uses " + moved + " instead."), "terminal menyebut port barunya: " + r.Err.Replace("\n", " "));

                var first = await id(gudang);
                foreach (var command in new[] { "ps -q", "logs", "up -d", "restart" })
                    Ok((await RunDocker(config, dirs[1], ("compose " + command).Split(' '))) is { Code: 0 } && await id(gudang) == first && first != "", "compose " + command + ": container tidak dibuat ulang");
                Ok((await ssh.Run("docker volume ls -q --filter name=" + gudang + "_data")).Out.Trim() == gudang + "_data", "nama proyek dan volume-nya tetap");
                var bound = (await ssh.Run("docker inspect --format '{{json .HostConfig.PortBindings}}' " + first)).Out;
                Ok(bound.Contains("{\"HostIp\":\"127.0.0.1\",\"HostPort\":\"" + (port + 4) + "\"}") && bound.Contains("\"" + moved + "\""), "portnya tersimpan di container, jadi sama setelah VM dinyalakan ulang: " + bound.Trim());
                await ssh.Run("docker restart " + first);
                Ok(await page(moved) == gudang && await page(port) == toko, "container dinyalakan ulang di VM: portnya sama");

                // Program Windows merebut port saat proyeknya mati.
                await RunDocker(config, dirs[0], "compose", "stop");
                Ok(await Until(10, () => !TunnelService.Listening().Contains(port)), "port ditutup saat proyek berhenti");
                var same = (await ssh.Run("docker ps -aq --no-trunc --filter label=com.docker.compose.project=" + toko)).Out.Trim();
                var xampp = new TcpListener(IPAddress.Loopback, port);
                xampp.Start();
                r = await RunDocker(config, dirs[0], "compose", "up", "-d");
                int local = app.Get(a => a.LocalPort(port));
                Ok(r.Code == 0 && local > port && r.Err.Contains("is used by Tests") && await page(local) == toko && await id(toko) == same, "program Windows memakai port itu: dibuka di " + local + " tanpa membuat ulang container: " + r.Err.Split('\n').Last());
                xampp.Stop();
            }
            // Aplikasi dibuka lagi.
            using (var app = new HeadlessApp(config))
            {
                var was = await id(gudang);
                var r = await RunDocker(config, dirs[1], "compose", "up", "-d");
                Ok(r.Code == 0 && await id(gudang) == was && app.Get(a => a.Config.Projects.Single(p => p.Name == gudang).VmPort(port)) == moved && await page(app.Get(a => a.LocalPort(moved))) == gudang, "aplikasi dibuka lagi: alamatnya sama dan container tidak dibuat ulang: " + r.Err.Split('\n').Last());
                for (int i = 0; i < 2; i++)
                    Ok(files(dirs[i]) == before[i], "folder proyek di Windows tidak berubah satu file pun");
                var vm = (await ssh.Run("cd /home/dev && find " + toko + " " + gudang + " -type f | sort && cat " + gudang + "/compose.yaml")).Out;
                Ok(vm == string.Concat(new[] { toko, gudang }.Order(StringComparer.Ordinal).Select(p => p + "/.env\n" + p + "/compose.yaml\n")) + File.ReadAllText(Path.Combine(dirs[1], "compose.yaml")), "folder proyek di VM tidak berubah satu file pun: " + vm.Split("services")[0].Replace("\n", " "));
                foreach (var d in dirs)
                    Ok((await RunDocker(config, d, "compose", "down", "-v")).Code == 0, "docker compose down");
                Ok(await id(toko) == "" && await id(gudang) == "", "tidak ada container tertinggal");
            }
        }
        finally
        {
            foreach (var p in dirs.Select(Path.GetFileName))
                await ssh.Run("docker ps -aq --filter label=com.docker.compose.project=" + p + " | xargs -r docker rm -f; docker volume rm " + p + "_data; docker network rm " + p + "_default; rm -rf -- /home/dev/" + p, 90);
            foreach (var f in extra)
                await ssh.Run("rm -f -- " + Shell.Quote(f));
        }
    }
}
