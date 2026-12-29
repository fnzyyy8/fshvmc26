using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Paket dari folder proyek, volume Docker, dan image di VM sungguhan, serta pembesaran disk pada VM sementara.</summary>
static partial class Tests
{
    static async Task PackageLive(SshClient ssh, string root, string name)
    {
        var dir = "/home/dev/" + name + "/paket";
        var src = Path.Combine(root, "paket");
        Directory.CreateDirectory(src);
        Func<string, string> read = f => File.Exists(Path.Combine(src, f)) ? File.ReadAllText(Path.Combine(src, f)) : null;
        var p = ProjectConfig.New();
        (p.Name, p.WindowsDir, p.VmDir, p.NewVmDir) = ("Paket", src, dir, false);
        File.WriteAllText(Path.Combine(src, ".gitignore"), "/vendor/\nnode_modules/\n");
        // Container uji tanpa jaringan dan tanpa port. Semuanya dihapus lagi di bawah.
        Func<string, Task<string>> vm = async s => { var r = await ssh.Run("cd " + dir + " && { " + s + "\n}", 180); if (!r.Ok) throw new Exception(r.Message + r.Out); return r.Out.Trim(); };
        await ssh.Run("mkdir -p " + dir);
        string compose = """
            services:
              app:
                image: alpine:latest
                pull_policy: never
                network_mode: none
                init: true
                working_dir: /var/www
                volumes: ["./:/var/www", "paket:/var/www/vendor"]
                command: ["sh", "-c", "mkdir -p vendor/pdf vendor/bin && echo 'class Pdf' > vendor/pdf/Pdf.php && ln -sf ../pdf/Pdf.php vendor/bin/pdf && sleep 600"]
              depan:
                build: ./depan
                pull_policy: build
                network_mode: none
                init: true
            volumes:
              paket:
            """.Replace("\r", "");
        try
        {
            await vm("echo '{}' > composer.json; mkdir -p depan; echo '{\"name\":\"depan\"}' > depan/package.json\n" +
                "printf '%s\\n' 'FROM alpine:latest' 'WORKDIR /srv/web' 'COPY . .' 'RUN mkdir -p node_modules/.pnpm/vue/node_modules/vue && echo vue > node_modules/.pnpm/vue/node_modules/vue/index.js && ln -s .pnpm/vue/node_modules/vue node_modules/vue && ln -s /etc node_modules/luar' 'CMD [\"sleep\",\"600\"]' > depan/Dockerfile\n" +
                "echo " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(compose)) + " | base64 -d > compose.yml\n" +
                "mkdir -p biasa/node_modules/lodash/.cache; echo '{}' > biasa/package.json; echo lodash > 'biasa/node_modules/lodash/a b é.js'; echo x > biasa/node_modules/lodash/.cache/x; docker compose up -d --build 2>&1 | tail -5; sleep 2");
            using var s = new ProjectSync(ssh, p, _ => { });
            await s.Full(false);
            var t = Stopwatch.StartNew();
            var r = await s.MirrorPackages(default);
            Ok(r.Settled && r.Copied == 3, "paket disalin: " + r + " dalam " + t.Elapsed.TotalSeconds.ToString("0.0") + " dtk");
            Ok(read("vendor/pdf/Pdf.php") == "class Pdf\n", "paket di volume Docker terbaca di Windows");
            Ok(read("biasa/node_modules/lodash/a b é.js") == "lodash\n" && read("biasa/node_modules/lodash/.cache/x") == null, "paket di folder proyek terbaca, cache dilewati");
            Ok(read("depan/node_modules/vue/index.js") == "vue\n", "paket di dalam image terbaca, juga lewat tautan pnpm");
            Ok(!Directory.Exists(Path.Combine(src, "depan", "node_modules", "luar")), "tautan ke luar proyek tidak diikuti");
            t.Restart();
            r = await s.MirrorPackages(default);
            Ok(r == (0, 0, true), "tanpa perubahan: " + t.Elapsed.TotalSeconds.ToString("0.0") + " dtk");
            await vm("docker compose exec -T app sh -c 'echo baru > vendor/pdf/Baru.php; rm vendor/pdf/Pdf.php'");
            r = await s.MirrorPackages(default);
            Ok(read("vendor/pdf/Baru.php") == "baru\n" && read("vendor/pdf/Pdf.php") == null, "perubahan di container diikuti: " + r);
            await s.Full(false);
            Ok(await vm("ls depan; ls vendor") == "Dockerfile\npackage.json", "tidak ada paket yang dikirim balik ke VM");
            await vm("docker compose down -t 1 2>&1");
            await s.MirrorPackages(default);
            Ok(read("vendor/pdf/Baru.php") != null && read("depan/node_modules/vue/index.js") != null, "setelah docker compose down, autocomplete tetap ada");

            await vm("mkdir -p banyak/node_modules && cd banyak/node_modules && for i in $(seq 100); do mkdir p$i; for j in $(seq 100); do echo $i$j > p$i/$j.js; done; done");
            t.Restart();
            r = await s.MirrorPackages(default);
            Ok(r.Copied == 10000, "10.000 file pertama: " + t.Elapsed.TotalSeconds.ToString("0.0") + " dtk");
            t.Restart();
            await s.MirrorPackages(default);
            Ok(t.Elapsed.TotalSeconds < 10, "pengecekan berikutnya: " + t.Elapsed.TotalSeconds.ToString("0.0") + " dtk");
        }
        finally
        {
            await ssh.Run("cd " + dir + " && docker compose down -t 1 -v --rmi local", 120);
        }
    }

    /// <summary>VM sementara dari NewVm: dimatikan, disknya dibesarkan lewat setelan, lalu dinyalakan lagi.</summary>
    static Func<SshClient, Process, Task> GrowLive(string dir) => async (ssh, vm) =>
    {
        var c = trial;
        var tools = Path.Combine(AppConfig.Load(AppConfig.DefaultPath()).QemuDir, "qemu");
        Directory.CreateDirectory(Path.Combine(dir, "qemu"));
        foreach (var f in Directory.GetFiles(tools).Where(f => f.EndsWith(".dll") || Path.GetFileName(f) == "qemu-img.exe"))
            File.Copy(f, Path.Combine(dir, "qemu", Path.GetFileName(f)));
        // Tanpa cloud-init, supaya yang membesarkan partisinya pasti VM Control.
        await ssh.Run("touch /etc/cloud/cloud-init.disabled; echo utuh > /home/dev/data.txt; sync; poweroff", 60, true);
        Ok(vm.WaitForExit(120000), "VM sementara dimatikan");
        Process next = null;
        var q = new QemuService(c, ssh)
        {
            Running = () => next is { HasExited: false },
            Kill = () => { ProcessRunner.TryKill(next); next.WaitForExit(15000); return Task.CompletedTask; }
        };
        q.Launch = a => next = Process.Start(new ProcessStartInfo(Path.Combine(tools, "qemu-system-x86_64.exe"), a.Replace("user,id=n0,", "user,id=n0,restrict=on,")) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
        File.WriteAllText(q.QemuExe, "");
        try
        {
            c.DiskGb = 70;
            await q.Start(Console.WriteLine);
            var size = (await ssh.Run("df -BG --output=size / | tail -1; cat /home/dev/data.txt; sudo -n dmesg | grep -ci 'ext4.*error'", 30)).Out.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            Ok(q.DiskGb() == 70 && int.Parse(size[0].TrimEnd('G')) >= 66 && size[1] == "utuh" && size[2] == "0", "disk 40 GB menjadi 70 GB di dalam Ubuntu, isinya utuh: " + string.Join(" ", size));
        }
        finally
        {
            if (next != null)
                await q.Kill();
        }
    };
}
