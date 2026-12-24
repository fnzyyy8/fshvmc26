using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Sinkronisasi proyek yang memakai .gitignore, terhadap VM sungguhan.</summary>
static partial class Tests
{
    static async Task SyncGit(SshClient ssh, string root, string vmDir)
    {
        var src = Path.Combine(root, "proyek git");
        foreach (var d in new[] { "node_modules", "vendor", @"lama\dalam" })
            Directory.CreateDirectory(Path.Combine(src, d));
        Func<string, string> file = f => Path.Combine(src, f);
        File.WriteAllText(file(".gitignore"), "node_modules/\n.env\n");
        File.WriteAllText(file(".env"), "RAHASIA=1");
        File.WriteAllText(file(@"node_modules\n.js"), "x");
        File.WriteAllText(file(@"vendor\v.php"), "x");
        File.WriteAllText(file("hapus.txt"), "x");
        File.WriteAllText(file("ubah-vm.txt"), "x");
        File.WriteAllText(file(@"lama\dalam\a.txt"), "x");
        File.WriteAllText(file("mulai.sh"), "#!/bin/sh\r\necho a\r\n");
        var p = new ProjectConfig { Name = "Git", WindowsDir = src, VmDir = vmDir, Exclude = ".git", FirstCopyOnly = "", UseGitIgnore = true };
        Func<string, Task<string>> vm = async script => (await ssh.Run("cd " + p.VmDir + " && " + script)).Out.Trim().Replace("\n", " ");

        using (var s = new ProjectSync(ssh, p, m => { }))
        {
            Ok(s.Measure().Files == 7, "ukuran salinan pertama tanpa folder yang diabaikan: " + s.Measure().Files + " file");
            var r = await s.Flush();
            Ok(r.CrlfScripts.Single() == "mulai.sh" && await vm("head -1 mulai.sh | od -c | grep -c '\\\\r'") == "1", "skrip CRLF dilaporkan dan terkirim apa adanya");
            Ok(await vm("cat .env; ls -d node_modules 2>/dev/null") == "RAHASIA=1", "file yang diabaikan terkirim, foldernya tidak");
        }

        // Selama aplikasi tertutup: git pull menghapus file, dan vendor mulai diabaikan.
        await vm("mkdir -p node_modules lama/dalam/node_modules && touch node_modules/vm.js buatan.txt && echo beda-panjang > ubah-vm.txt");
        File.Delete(file("hapus.txt"));
        File.Delete(file("ubah-vm.txt"));
        Directory.Delete(file("lama"), true);
        Directory.Delete(file("vendor"), true);
        File.WriteAllText(file(".gitignore"), "node_modules/\nvendor/\n.env\n");
        var logged = new System.Collections.Generic.List<string>();
        using (var s = new ProjectSync(ssh, p, logged.Add))
        {
            var r = await s.Flush();
            Ok(logged.Any(m => m.Contains("ubah-vm.txt")), "file yang dibiarkan di VM dicatat di Aktivitas");
            Ok(await vm("ls -d hapus.txt lama/dalam/a.txt 2>/dev/null") == "" && r.Deleted == 2, "file yang dihapus saat aplikasi tertutup hilang dari VM");
            Ok(await vm("ls vendor/v.php node_modules/vm.js buatan.txt; ls -d lama/dalam/node_modules") == "buatan.txt node_modules/vm.js vendor/v.php lama/dalam/node_modules", "dependensi dan file buatan container tidak ikut terhapus");
            Ok(r.Kept.Single() == "ubah-vm.txt" && await vm("cat ubah-vm.txt") == "beda-panjang", "file yang diubah di VM dibiarkan dan dilaporkan");
            Ok((await s.Flush()).Kept.Count == 0, "file yang dibiarkan hanya dilaporkan sekali");

            // Ukuran sama dan waktunya hampir sama: tidak terlihat dari perbandingan dengan VM saja.
            File.WriteAllText(file("cepat.txt"), "satu");
            await s.Flush();
            File.WriteAllText(file("cepat.txt"), "duaa");
            File.SetLastWriteTimeUtc(file("cepat.txt"), File.GetLastWriteTimeUtc(file("cepat.txt")).AddMilliseconds(5));
            await s.Flush();
            Ok(await vm("cat cepat.txt") == "duaa", "perubahan beruntun dengan ukuran sama tetap terkirim");
            File.SetLastWriteTimeUtc(file("cepat.txt"), DateTime.UtcNow.AddDays(-3));
            File.WriteAllText(file("tua.txt"), "x");
            File.WriteAllText(file("cepat.txt"), "tiga!");
            File.SetLastWriteTimeUtc(file("cepat.txt"), DateTime.UtcNow.AddDays(-3));
            Ok((await s.Flush()).Conflicts.Count == 0 && await vm("cat cepat.txt") == "tiga!", "file lama yang dikembalikan di Windows tetap terkirim");

            using (new FileStream(file("terkunci.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Ok((await s.Flush()).Missed.Single() == "terkunci.txt", "file terkunci dilaporkan");
            Ok((await s.Flush()).Missed.Count == 0 && await vm("ls terkunci.txt") == "terkunci.txt", "setelah dibuka, file itu terkirim");

            s.Watch();
            File.Delete(file("tua.txt"));
            await s.Flush();
            Ok(await vm("ls tua.txt 2>/dev/null") == "", "file yang dihapus tepat sebelum Flush hilang dari VM");

            Directory.CreateDirectory(file(".git"));
            File.WriteAllText(file(@".git\index.lock"), "");
            File.WriteAllText(file("cabang.txt"), "x");
            var wait = s.Flush();
            await Task.Delay(1500);
            bool waited = !wait.IsCompleted;
            File.Delete(file(@".git\index.lock"));
            await wait;
            Ok(waited && await vm("ls cabang.txt; ls -d .git 2>/dev/null") == "cabang.txt", "menunggu Git selesai, dan .git tidak disalin");
        }
    }
}
