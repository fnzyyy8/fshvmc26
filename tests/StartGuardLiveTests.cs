using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Penjaga perintah start di container sungguhan, dengan "artisan" tiruan yang hanya menulis namanya. Tidak ada database atau unduhan.</summary>
static partial class Tests
{
    static async Task StartGuardLive(SshClient ssh, string root, string name)
    {
        // Image PHP apa pun yang sudah ada; hanya setelannya yang dibaca.
        var image = (await ssh.Run("docker image ls --format '{{.Repository}}:{{.Tag}}' | grep -v '<none>' | sort | while read i; do docker image inspect --format '{{.Config.Env}}' $i | grep -q PHP_VERSION= && echo $i && break; done")).Out.Trim();
        if (image == "")
        {
            Ok(false, "image PHP tersedia di VM"); // tidak ada yang diunduh
            return;
        }
        var config = Path.Combine(root, "jaga", "config.json");
        var dir = Path.Combine(root, name + "-jaga");
        Directory.CreateDirectory(Path.Combine(dir, ".git"));
        File.WriteAllText(Path.Combine(dir, "artisan"), "<?php echo 'JALAN ' . implode(' ', array_slice($argv, 1)) . PHP_EOL;\n");
        File.WriteAllText(Path.Combine(dir, "start.sh"), "set -eu\nphp artisan migrate --force\nphp artisan db:seed --class=X --force\nphp artisan optimize:clear\necho SIAP\nexec sleep 600\n");
        string service(string n, string command) => "  " + n + ":\n    image: " + image + "\n    pull_policy: never\n    init: true\n    network_mode: none\n    stop_grace_period: 1s\n    working_dir: /app\n    volumes: [\".:/app\"]\n    " + command + "\n";
        File.WriteAllText(Path.Combine(dir, "compose.yaml"), "services:\n" +
            service("web", "entrypoint: [\"sh\", \"-c\", \"sh start.sh # artisan\"]") +
            service("migrasi", "entrypoint: [\"php\", \"artisan\", \"migrate\", \"--force\"]").Replace("    init: true\n", "")); // menjadi proses pertama
        string extra = null;
        try
        {
            using var app = new HeadlessApp(config);
            Register(app, dir);
            async Task<string> logs(string s)
            {
                for (int i = 0; ; i++)
                {
                    var l = (await RunDocker(config, dir, "compose", "logs", "--no-log-prefix", s)).Out;
                    if (i == 10 || l.Contains(s == "web" ? "SIAP" : "artisan"))
                        return l;
                    await Task.Delay(500);
                }
            }
            var r = await RunDocker(config, dir, "compose", "up", "-d");
            extra = app.Get(a => a.Keeper.FileFor(a.Config.Projects.Single(), CliPlan.SetOf(a.Config.Projects.Single()), true)?.Path);
            var web = await logs("web");
            Ok(r.Code == 0 && web.Contains("\"php artisan migrate\"") && web.Contains("\"php artisan db:seed\"") && !web.Contains("JALAN migrate") && !web.Contains("JALAN db"), "migrate dan db:seed dari skrip start dilewati: " + web.Replace("\n", " | ") + r.Err);
            Ok(web.Contains("JALAN optimize:clear") && web.Contains("SIAP"), "perintah lain tetap berjalan dan container tetap menyala");
            var alone = await logs("migrasi");
            Ok(alone.Contains("dilewati") && !alone.Contains("JALAN"), "layanan yang isinya hanya migrasi dilewati: " + alone);
            r = await RunDocker(config, dir, "compose", "exec", "-T", "web", "sh", "-c", "php artisan migrate --force && php artisan db:seed");
            Ok(r.Out.Contains("JALAN migrate --force") && r.Out.Contains("JALAN db:seed"), "exec: yang diminta tetap berjalan: " + r.Out + r.Err);
            r = await RunDocker(config, dir, "compose", "run", "--rm", "-T", "--entrypoint", "sh", "web", "-c", "php artisan migrate; true");
            Ok(r.Code == 0 && r.Out.Contains("JALAN migrate") && !r.Out.Contains("dilewati"), "run lewat shell dan init: yang diminta tetap berjalan: " + r.Out + r.Err);
            r = await RunDocker(config, dir, "compose", "run", "--rm", "-T", "migrasi");
            Ok(r.Code == 0 && r.Out.Contains("JALAN migrate"), "run layanan migrasi: berjalan: " + r.Out + r.Err);
            var id = (await RunDocker(config, dir, "compose", "ps", "-q", "web")).Out;
            await RunDocker(config, dir, "compose", "up", "-d");
            Ok(id != "" && (await RunDocker(config, dir, "compose", "ps", "-q", "web")).Out == id, "up kedua tidak membuat ulang container");
            app.Get(a => a.Config.Projects.Single().SkipMigrate = false);
            await RunDocker(config, dir, "compose", "up", "-d");
            web = await logs("web");
            Ok(web.Contains("JALAN migrate") && web.Contains("JALAN db:seed"), "pilihannya dimatikan: skrip start berjalan utuh: " + web.Replace("\n", " | "));
            Ok((await RunDocker(config, dir, "compose", "down")).Code == 0, "docker compose down");
        }
        finally
        {
            await ssh.Run("docker ps -aq --filter label=com.docker.compose.project=" + name + "-jaga | xargs -r docker rm -f; rm -rf -- /home/dev/" + name + "-jaga" + (extra == null ? "" : "; rm -f -- " + Shell.Quote(extra)), 90);
        }
    }
}
