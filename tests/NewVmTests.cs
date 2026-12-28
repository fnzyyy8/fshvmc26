using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Booting pertama VM baru dengan ISO penyiapan. Folder, disk, dan port sendiri; VM pengguna tidak disentuh.</summary>
static partial class Tests
{
    /// <summary>Setelan VM sementara yang sedang diuji.</summary>
    static AppConfig trial;

    /// <param name="image">Image Ubuntu yang sudah diunduh. Hanya dibaca.</param>
    /// <param name="instead">Dijalankan di VM itu sebagai ganti pemeriksaan penyiapan.</param>
    static async Task NewVm(string dir, string image, Func<SshClient, Process, Task> instead = null)
    {
        var own = AppConfig.Load(AppConfig.DefaultPath());
        var tools = Path.Combine(own.QemuDir, "qemu");
        foreach (var r in await new LaptopCheck(dir, Path.Combine(tools, "qemu-system-x86_64.exe")).Run(default))
            Ok(r.Ok, "laptop ini: " + r.Name + ": " + r.Message);

        if (Directory.Exists(dir))
            throw new Exception("Folder uji sudah ada: " + dir);
        var c = AppConfig.Load(Path.Combine(dir, "data", "config.json"));
        trial = c;
        c.QemuDir = dir;
        c.Extras = false;
        c.SshPort = TunnelService.FreePort(2310);
        c.Cpus = 4;
        c.MemoryMb = 2048;
        Directory.CreateDirectory(Path.Combine(dir, "vm"));
        using var ssh = new SshClient(c);
        var qemu = new QemuService(c, ssh);
        var key = await new VmIdentity().Create(ssh.Key);
        var ca = Certificate("CN=\"Kantor: 'A' # é\"");
        File.WriteAllText(qemu.SetupMarker, "");
        SeedIso.Write(qemu.SeedIso, new SeedOptions("vmc-uji", "dev", key, "http://127.0.0.1:3128", new[] { ca }));
        var made = await ProcessRunner.Exec(Path.Combine(tools, "qemu-img.exe"), "create -q -f qcow2 -F qcow2 -b \"" + image + "\" \"" + qemu.Disk + "\" 40G", 60000, null, default);
        Ok(made.Ok, "disk sementara siap " + made.Message);

        // Tanpa internet: pemasangan Docker sengaja gagal, supaya uji ini tidak mengunduh apa pun.
        var args = qemu.QemuArgs(Acceleration.Available()).Replace("user,id=n0,", "user,id=n0,restrict=on,");
        Func<Process> launch = () => Process.Start(new ProcessStartInfo(Path.Combine(tools, "qemu-system-x86_64.exe"), args) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
        var vm = launch();
        int panics = 0;
        try
        {
            var t = Stopwatch.StartNew();
            bool ready = false;
            while (!ready && t.Elapsed.TotalMinutes < 8 && !vm.HasExited)
            {
                ready = (await ssh.Run("echo READY", 25)).Out.Contains("READY");
                if (ready)
                    break;
                // Emulasi QEMU kadang gagal di uji timer kernel. QemuService.Start mengulangnya dengan cara yang sama.
                if (QemuService.HasPanic(qemu.ReadConsole(200000)) && panics++ < 2)
                {
                    vm.Kill();
                    vm.WaitForExit(15000);
                    vm.Dispose();
                    vm = launch();
                }
                await Task.Delay(2000);
            }
            Ok(ready, "login dengan kunci baru setelah " + (int)t.Elapsed.TotalSeconds + " detik, kernel panic " + panics + " kali");
            if (!ready)
                return;
            if (instead != null)
            {
                await instead(ssh, vm);
                return;
            }
            Func<string, Task<string>> run = async s => { var r = await ssh.Run(s, 60); return (r.Out + r.Err).Trim(); };
            Ok((await run("cloud-id")).EndsWith("nocloud"), "cloud-init membaca ISO");
            var who = await run("id -nG; sudo -n passwd -S dev | cut -d' ' -f2; sudo -n sshd -T | grep -i ^passwordauth");
            Ok(who.Contains("docker") && who.Contains("\nL\n") && who.EndsWith("no"), "akun, grup docker, dan login password mati: " + who.Replace("\n", " | "));
            Ok((await run("grep -c http://10.0.2.2:3128/ /etc/docker/daemon.json; python3 -m json.tool /etc/docker/daemon.json >/dev/null && echo SAH")).Contains("SAH"), "setelan proxy Docker sah");
            Ok((await run("apt-config dump | grep -i 'proxy \"'")).Split('\n').Count(l => l.Contains("http://10.0.2.2:3128/")) == 2, "proxy apt terbaca");
            Ok((await run("bash -lc 'echo $https_proxy $NO_PROXY'")).StartsWith("http://10.0.2.2:3128/ localhost"), "proxy terminal terbaca");
            File.WriteAllText(Path.Combine(dir, "ca.pem"), ca);
            var body = ca.Split('\n')[1];
            Ok(await run("grep -c '" + body + "' /etc/ssl/certs/ca-certificates.crt") == "1", "sertifikat perusahaan dipercaya VM");
            Ok(await run("stat -c %a " + SeedIso.Script + "; sudo -n bash -n " + SeedIso.Script + " && echo SAH") == "755\nSAH", "skrip pemasangan utuh");
            var schema = await run("sudo -n cloud-init schema --system");
            Ok(schema.Contains("Valid"), "susunan user-data diterima cloud-init: " + schema.Replace("\n", " | "));
            var log = await run("sudo -n timeout 50 " + SeedIso.Script + " 2>&1 | grep '^@@'");
            Ok(log.Contains("@@PASANG") && log.Contains("@@ULANG 1 ") && await run("test -e " + SeedIso.Done + " || echo BELUM") == "BELUM", "tanpa internet: dicoba ulang, dan tidak dianggap siap: " + log.Replace("\n", " | "));
        }
        finally
        {
            ProcessRunner.TryKill(vm); // disk ini hanya untuk uji
            vm.WaitForExit(15000);
            vm.Dispose();
        }
        Directory.Delete(dir, true);
    }
}
