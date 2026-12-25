using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Sinkronisasi dua arah terhadap VM sungguhan: hak akses, penulisan yang diperiksa, pemantau, dan tanda snapshot.</summary>
static partial class Tests
{
    static async Task TwoWayLive(SshClient ssh, string root, string vmDir)
    {
        var src = Path.Combine(root, "dua arah");
        Directory.CreateDirectory(Path.Combine(src, "node_modules"));
        Func<string, string> file = f => Path.Combine(src, f.Replace('/', '\\'));
        Func<string, string> read = f => File.Exists(file(f)) ? File.ReadAllText(file(f)) : null;
        var p = new ProjectConfig { Name = "Dua", WindowsDir = src, VmDir = vmDir, Exclude = ".git", FirstCopyOnly = "", UseGitIgnore = true, TwoWay = true };
        Func<string, Task<string>> vm = async s => (await ssh.Run("cd " + vmDir + " && " + s, 60)).Out.Trim().Replace("\n", " ");
        var logged = new System.Collections.Concurrent.ConcurrentQueue<string>();

        await ssh.Run("mkdir -p " + vmDir + "/lama && printf vm > " + vmDir + "/lama/vm.txt && chmod 600 " + vmDir + "/lama/vm.txt; mkdir " + vmDir + "-tetangga; stat -c %a " + vmDir + "-tetangga");
        var neighbour = (await ssh.Run("stat -c '%a %n' " + vmDir + "-tetangga /home/dev; getfacl -p " + vmDir + "-tetangga")).Out;
        File.WriteAllText(file(".gitignore"), "node_modules/\n");
        File.WriteAllText(file("a b's é日.txt"), "satu");
        File.WriteAllText(file("mulai.sh"), "#!/bin/sh\n");
        using (var s = new ProjectSync(ssh, p, logged.Enqueue))
        {
            var t = Stopwatch.StartNew();
            var r = await s.Full(false);
            Ok(r.Sent == 3 && read("lama/vm.txt") == "vm" && await vm("cat \"a b's é日.txt\"; test -x mulai.sh && echo x") == "satux", "dua arah: penyamaan pertama dalam " + t.Elapsed.TotalSeconds.ToString("0.0") + " dtk");
            t.Restart();
            r = await s.Full(false);
            Ok(r.Sent == 0 && r.Pulled.Count == 0, "dua arah: tanpa perubahan " + t.Elapsed.TotalSeconds.ToString("0.0") + " dtk");
            var modes = await vm("stat -c %a . lama lama/vm.txt \"a b's é日.txt\" mulai.sh");
            Ok(modes.Split(' ').Length == 5 && modes.Split(' ').All(m => "2367".Contains(m[^1])), "folder proyek bisa ditulis semua pengguna VM: " + modes);
            Ok((await ssh.Run("stat -c '%a %n' " + vmDir + "-tetangga /home/dev; getfacl -p " + vmDir + "-tetangga")).Out == neighbour, "hak akses di luar proyek tidak berubah");

            // File dan folder buatan root, seperti dari container.
            await ssh.Run("umask 077; mkdir " + vmDir + "/milik-root && echo x > " + vmDir + "/milik-root/a.txt && echo y > " + vmDir + "/milik-root/b.txt && chmod 644 " + vmDir + "/milik-root/*; chmod 755 " + vmDir + "/milik-root; setfacl -b " + vmDir + "/milik-root", 60, true);
            await s.Full(false);
            File.WriteAllText(file("milik-root/a.txt"), "dari Windows");
            File.Delete(file("milik-root/b.txt"));
            await s.Full(false);
            Ok(await vm("cat milik-root/a.txt; ls milik-root") == "dari Windowsa.txt", "file dan folder milik root bisa diperbarui dan dihapus dari Windows: " + await vm("ls -la milik-root"));

            File.WriteAllText(file("mulai.sh"), "windows");
            await vm("printf container > mulai.sh; ln -s /etc/passwd tautan; ln -s /tmp keluar; printf x > 'a:b'; mkdir -p baru/dalam; printf dalam > baru/dalam/f; rm lama/vm.txt; mkdir node_modules; touch node_modules/x.js");
            r = await s.Full(false);
            Ok(await vm("cat mulai.sh") == "windows" && r.TwoVersions.Single() == "mulai.sh" && Directory.EnumerateFiles(Path.Combine(ssh.DataDir, "pulih"), "mulai.sh", SearchOption.AllDirectories).Select(File.ReadAllText).Single() == "container", "berubah di dua sisi: versi VM dicadangkan");
            Ok(read("baru/dalam/f") == "dalam" && read("lama/vm.txt") == null && r.Skipped.Count == 3 && read("node_modules/x.js") == null, "file baru diambil, yang dihapus dicadangkan, tautan dan nama terlarang dilaporkan: " + string.Join(", ", r.Skipped.Keys));
            Directory.CreateDirectory(file("keluar"));
            File.WriteAllText(file("keluar/vmc-uji.txt"), "x");
            r = await s.Full(false);
            Ok(r.Skipped.GetValueOrDefault("keluar/vmc-uji.txt") == "foldernya adalah tautan di VM" && (await ssh.Run("ls /tmp/vmc-uji.txt")).Code != 0, "tidak menulis lewat tautan di VM ke luar proyek");
            Directory.Delete(file("keluar"), true);
            await vm("rm keluar tautan a:b");

            var deps = await s.Dependencies();
            Ok(deps.Single().Folder == "node_modules" && (await s.CopyDependencies(new[] { "node_modules" }, default)).Copied == 1 && File.Exists(file("node_modules/x.js")), "folder dependensi disalin sekali");

            // ---------- pemantau ----------
            s.Watch();
            await s.Pump();
            var steps = new System.Collections.Generic.List<string>(); // mulai+lama tiap sinkronisasi
            Func<Func<bool>, Task<double>> seen = async done =>
            {
                var w = Stopwatch.StartNew();
                steps.Clear();
                while (w.Elapsed.TotalSeconds < 30 && !done())
                {
                    double from = w.Elapsed.TotalSeconds;
                    await s.Pump();
                    if (w.Elapsed.TotalSeconds - from > 0.1)
                        steps.Add(from.ToString("0.0") + "+" + (w.Elapsed.TotalSeconds - from).ToString("0.0"));
                    await Task.Delay(200);
                }
                return done() ? w.Elapsed.TotalSeconds : -1;
            };
            await vm("printf 1 > pantau.txt");
            await seen(() => read("pantau.txt") == "1");
            await Task.Delay(1500);
            await s.Pump();
            await vm("mkdir -p x/y && printf 2 > x/y/z.txt; printf 22 > pantau.txt; rm baru/dalam/f");
            var took = await seen(() => read("x/y/z.txt") == "2" && read("pantau.txt") == "22" && read("baru/dalam/f") == null);
            Ok(took >= 0, "folder baru, perubahan, dan penghapusan di VM terlihat dalam " + took.ToString("0.0") + " dtk (" + string.Join(" ", steps) + ")");
            await vm("mv x pindah");
            took = await seen(() => read("pindah/y/z.txt") == "2" && read("x/y/z.txt") == null);
            await vm("printf 3 > pindah/y/z.txt");
            Ok(took >= 0 && await seen(() => read("pindah/y/z.txt") == "3") >= 0, "folder yang dipindah tetap dipantau");
            for (int i = 0; i < 4; i++) // gema dari perubahan terakhir
            {
                await Task.Delay(1000);
                await s.Pump();
            }
            var before = s.State;
            await vm("mkdir -p node_modules/banyak && cd node_modules/banyak && seq 3000 | xargs touch");
            for (int i = 0; i < 8; i++)
            {
                await Task.Delay(400);
                await s.Pump();
            }
            Ok(s.State == before, "ribuan file di node_modules tidak memicu apa pun");
            Ok((await ssh.Run("pgrep -fc '[/]home.*" + Path.GetFileName(Path.GetDirectoryName(vmDir)) + "/dua'")).Out.Trim() != "0", "pemantau berjalan di VM");
        }
        int left = 1;
        for (int i = 0; i < 15 && left > 0; i++)
        {
            await Task.Delay(1000);
            left = int.Parse((await ssh.Run("pgrep -fc '[/]home.*" + Path.GetFileName(Path.GetDirectoryName(vmDir)) + "/dua' || true")).Out.Trim());
        }
        Ok(left == 0, "tidak ada proses pemantau tersisa setelah ditutup");

        // Tanda di VM mundur, seperti saat snapshot dikembalikan.
        var token = "/home/dev/.vmcontrol/sinkron/" + vmDir.Trim('/').Replace('/', '_');
        File.WriteAllText(file("a b's é日.txt"), "terbaru");
        using (var s = new ProjectSync(ssh, p, logged.Enqueue))
        {
            await s.Full(false);
            await ssh.Run("echo lama > " + token + "; rm " + vmDir + "/mulai.sh");
            var r = await s.Full(false);
            Ok(r.Recovered.Count == 0 && read("mulai.sh") == "windows" && await vm("cat mulai.sh") == "windows", "tanda berbeda: file digabungkan, tidak ada yang dihapus");
        }
        await RandomLive(ssh, root, vmDir + "-acak");
        await ssh.Run("rm -rf " + token + " " + token + "-acak; ls /home/dev/.vmcontrol");
    }

    /// <summary>Versi pendek uji acak ke VM sungguhan.</summary>
    static async Task RandomLive(SshClient ssh, string root, string vmDir)
    {
        var src = Path.Combine(root, "acak");
        Directory.CreateDirectory(src);
        var p = new ProjectConfig { Name = "Acak", WindowsDir = src, VmDir = vmDir, Exclude = ".git", FirstCopyOnly = "", TwoWay = true };
        int seed = new Random().Next(1, 1_000_000), next = 0;
        var rnd = new Random(seed);
        var must = new System.Collections.Generic.HashSet<string>();
        await ssh.Run("mkdir -p " + vmDir);
        string lost = null;
        using (var s = new ProjectSync(ssh, p, _ => { }))
            for (int round = 0; round < 8 && lost == null; round++)
            {
                var script = "cd " + vmDir + "\n";
                foreach (var f in new[] { "a", "d/b", "d/e/c", "x y" })
                {
                    var win = Path.Combine(src, f.Replace('/', '\\'));
                    if (rnd.Next(3) == 0)
                    {
                        var old = File.Exists(win) ? File.ReadAllText(win) : null;
                        must.Remove(old ?? "");
                        Directory.CreateDirectory(Path.GetDirectoryName(win));
                        var text = "w" + ++next + ".";
                        must.Add(text);
                        File.WriteAllText(win, text);
                    }
                    if (rnd.Next(3) == 0)
                    {
                        var text = "v" + ++next + ".";
                        must.Add(text);
                        script += "echo \"@$(cat '" + f + "' 2>/dev/null)\"; mkdir -p \"$(dirname '" + f + "')\"; printf %s " + text + " > '" + f + "'\n";
                    }
                    else if (rnd.Next(5) == 0)
                        script += "echo \"@$(cat '" + f + "' 2>/dev/null)\"; rm -f '" + f + "'\n";
                }
                foreach (var gone in (await ssh.Run(script)).Out.Split('\n').Where(l => l.StartsWith("@")))
                    must.Remove(gone.Substring(1));
                var r = await s.Full(false);
                if (r.Waiting.Count > 0)
                {
                    s.Answer(r.Waiting, rnd.Next(2) == 0);
                    await s.Full(false);
                }
                var kept = Path.Combine(ssh.DataDir, "pulih", "Acak");
                var have = Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Concat(Directory.Exists(kept) ? Directory.EnumerateFiles(kept, "*", SearchOption.AllDirectories) : new string[0]).Select(File.ReadAllText).ToHashSet();
                lost = must.FirstOrDefault(m => !have.Contains(m));
            }
        var same = (await ssh.Run("cd " + vmDir + " && find . -type f | sort | while read -r f; do echo \"$f=$(cat \"$f\")\"; done")).Out.Trim();
        var here = string.Join("\n", Directory.EnumerateFiles(src, "*", SearchOption.AllDirectories).Select(f => "./" + f.Substring(src.Length + 1).Replace('\\', '/') + "=" + File.ReadAllText(f)).OrderBy(x => x, StringComparer.Ordinal));
        Ok(lost == null && same == here, "urutan acak ke VM sungguhan (benih " + seed + ", " + next + " isi) tanpa kehilangan data" + (lost == null ? "" : ": " + lost));
    }
}
