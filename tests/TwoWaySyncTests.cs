using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VmControl;

/// <summary>Sinkronisasi dua arah dengan file Windows sungguhan dan VM di memori.</summary>
static partial class Tests
{
    sealed class Pair : IDisposable
    {
        public readonly string Root, Src;
        public readonly FakeVm Vm = new FakeVm();
        public readonly ProjectConfig P;
        public readonly List<string> Logged = new List<string>();
        readonly SshClient ssh;
        readonly AppConfig cfg;
        public ProjectSync Sync;

        public Pair(string ignore = "node_modules/\n.env\n")
        {
            Root = TempDir();
            Src = Path.Combine(Root, "proyek");
            Directory.CreateDirectory(Src);
            if (ignore != null)
                Write(".gitignore", ignore);
            cfg = AppConfig.Load(Path.Combine(Root, "data", "config.json"));
            cfg.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            cfg.QemuDir = Root;
            ssh = new SshClient(cfg);
            P = new ProjectConfig { Name = "Uji", WindowsDir = Src, VmDir = "/home/dev/uji", Exclude = ".git", FirstCopyOnly = "", UseGitIgnore = true, TwoWay = true };
            Reopen();
        }

        public void Reopen()
        {
            Sync?.Dispose();
            Sync = new ProjectSync(ssh, P, m => { lock (Logged) Logged.Add(m); }, Vm);
        }

        public string At(string rel) => Path.Combine(Src, rel.Replace('/', '\\'));
        public void Write(string rel, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(rel)));
            File.WriteAllText(At(rel), text);
        }
        public string Read(string rel) => File.Exists(At(rel)) ? File.ReadAllText(At(rel)) : null;
        public SyncResult Go(bool force = false) => Sync.Full(force).GetAwaiter().GetResult();
        public List<string> Kept() => Directory.Exists(Path.Combine(cfg.DataDir, "pulih"))
            ? Directory.EnumerateFiles(Path.Combine(cfg.DataDir, "pulih"), "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "catatan.txt").Select(File.ReadAllText).ToList() : new List<string>();
        public void Dispose()
        {
            Sync.Dispose();
            ssh.Dispose();
            Directory.Delete(Root, true);
        }
    }

    static void NestedPackages()
    {
        using var x = new Pair(null);
        ProjectConfig.NewInVm(x.P);
        x.Reopen();
        x.Vm.Put("toko/composer.json", "{}");
        x.Vm.Put("toko/vendor/x/a.php", "a");
        x.Vm.Put("toko/resources/views/vendor/mail.php", "tampilan");
        x.Vm.Put("jasa/pom.xml", "");
        x.Vm.Put("jasa/target/a.class", "k");
        x.Go();
        Ok(x.Read("toko/composer.json") == "{}" && x.Read("toko/vendor/x/a.php") == null && x.Read("jasa/target/a.class") == null, "vendor dan target di subfolder tidak disalin ke Windows");
        Ok(x.Read("toko/resources/views/vendor/mail.php") == "tampilan", "folder vendor yang bukan paket Composer tetap disalin");
        x.Vm.Put("toko/vendor/x/b.php", "b");
        x.Write("toko/vendor/c.php", "c");
        x.Sync.VmChanged(["toko/vendor/x/b.php"]);
        x.Go();
        Ok(x.Read("toko/vendor/x/b.php") == null && x.Vm.Get("toko/vendor/c.php") == null && x.Read("toko/vendor/c.php") == "c", "paketnya tetap tidak disentuh di kedua arah");

        // composer.json muncul belakangan: file vendor yang sudah tersalin tidak dianggap dihapus.
        x.Write("lama/vendor/a.php", "a");
        x.Go();
        Ok(x.Vm.Get("lama/vendor/a.php") == "a", "tanpa composer.json: folder vendor adalah folder biasa");
        x.Vm.Put("lama/composer.json", "{}");
        var r = x.Go();
        Ok(x.Read("lama/vendor/a.php") == "a" && x.Vm.Get("lama/vendor/a.php") == "a" && r.Recovered.Count == 0 && x.Kept().Count == 0, "composer.json yang muncul belakangan tidak menghapus apa pun");
    }

    static void TwoWaySync()
    {
        NestedPackages();
        using (var x = new Pair())
        {
            x.Write("a.txt", "a");
            x.Write(".env", "RAHASIA");
            x.Write("node_modules/m.js", "m");
            x.Write(".git/config", "git");
            x.Vm.Put("vm.txt", "vm");
            x.Vm.Put("node_modules/v.js", "v");
            x.Vm.Put("sub/.git/hooks/post-commit", "jahat");
            var r = x.Go();
            Ok(x.Vm.Get("a.txt") == "a" && x.Vm.Get(".env") == "RAHASIA" && x.Read("vm.txt") == "vm" && x.Vm.Opened, "penyamaan pertama menggabungkan kedua sisi");
            Ok(x.Vm.Get("node_modules/m.js") == null && x.Read("node_modules/v.js") == null && x.Vm.Get(".git/config") == null && !Directory.Exists(x.At("sub")), "folder yang diabaikan dan .git tidak disentuh di kedua arah");
            int sends = x.Vm.Sends;
            r = x.Go();
            Ok(r.Sent == 0 && r.Pulled.Count == 0 && x.Vm.Sends == sends, "file hasil ambil tidak terkirim balik");

            x.Write("a.txt", "a2");
            x.Vm.Put("vm.txt", "vm2");
            r = x.Go();
            Ok(x.Vm.Get("a.txt") == "a2" && x.Read("vm.txt") == "vm2" && x.Kept().Count == 0, "perubahan satu sisi diteruskan ke sisi lain");
            x.Write("a.txt", "win");
            x.Vm.Put("a.txt", "dari vm");
            r = x.Go();
            Ok(x.Vm.Get("a.txt") == "win" && x.Read("a.txt") == "win" && x.Kept().Single() == "dari vm" && r.TwoVersions.Single() == "a.txt", "berubah di dua sisi: versi Windows dipakai, versi VM dicadangkan satu kali");
            x.Write("a.txt", "sama");
            x.Vm.Put("a.txt", "sama");
            r = x.Go();
            Ok(r.Sent == 0 && r.TwoVersions.Count == 0 && x.Kept().Count == 1, "berubah di dua sisi dengan isi sama: catatan saja");

            foreach (var f in new[] { "b", "c", "d", "e" })
                x.Write("dir/" + f, f);
            x.Go();
            File.Delete(x.At("dir/b"));
            x.Vm.Files.Remove("dir/c");
            File.Delete(x.At("dir/d"));
            x.Vm.Put("dir/d", "d baru");
            x.Vm.Files.Remove("dir/e");
            x.Write("dir/e", "e baru");
            x.Reopen(); // seperti aplikasi yang baru dibuka
            r = x.Go();
            Ok(x.Vm.Get("dir/b") == null && x.Read("dir/b") == null, "dihapus di Windows: terhapus di VM");
            Ok(x.Read("dir/c") == null && x.Kept().Contains("c") && r.Recovered.Single() == "dir/c", "dihapus di VM: versi Windows pindah ke cadangan");
            Ok(x.Read("dir/d") == "d baru" && x.Vm.Get("dir/e") == "e baru", "dihapus di satu sisi, berubah di sisi lain: perubahannya yang menang");

            x.Vm.Hidden.Add("vm.txt");
            x.Go();
            Ok(x.Read("vm.txt") == "vm2", "file yang tidak lagi bisa dibaca di VM tidak dianggap terhapus");
            x.Vm.Hidden.Clear();
            x.Vm.Links.Add("tautan");
            x.Vm.Put("a:b", "x");
            x.Vm.Put("A.TXT", "x");
            x.Vm.Put("DIR/baru", "x");
            r = x.Go();
            Ok(new[] { "tautan", "a:b", "A.TXT", "DIR/baru" }.All(r.Skipped.ContainsKey) && x.Read("a.txt") == "sama", "tautan, nama terlarang, dan beda huruf besar-kecil dilaporkan");
            int lines = x.Logged.Count;
            x.Go();
            Ok(x.Logged.Count == lines, "hal yang sama tidak dilaporkan berulang kali");
            File.Move(x.At("dir/d"), x.At("dir/D"));
            x.Go();
            Ok(x.Vm.Get("dir/D") == "d baru" && x.Vm.Get("dir/d") == null, "ganti huruf besar-kecil di Windows diteruskan ke VM");
        }

        using (var x = new Pair())
        {
            for (int i = 0; i < 10; i++)
                x.Write("f" + i, "isi" + i);
            x.Go();
            var before = x.Vm.Files.ToDictionary(f => f.Key, f => f.Value);
            var token = x.Vm.Token;
            for (int i = 0; i < 9; i++)
                x.Vm.Files.Remove("f" + i);
            var r = x.Go();
            Ok(r.Waiting.Count == 9 && x.Read("f0") == "isi0" && x.Go().Waiting.Count == 9, "penghapusan besar dari VM menunggu jawaban");
            x.Sync.Answer(r.Waiting, false);
            r = x.Go();
            Ok(r.Sent == 9 && x.Vm.Get("f0") == "isi0" && x.Sync.Waiting.Count == 0, "jawaban tidak: file dikirim kembali ke VM");
            for (int i = 0; i < 9; i++)
                x.Vm.Files.Remove("f" + i);
            x.Sync.Answer(x.Go().Waiting, true);
            r = x.Go();
            Ok(r.Recovered.Count == 9 && x.Read("f0") == null && x.Kept().Count == 9 && x.Sync.Waiting.Count == 0, "jawaban ya: dipindahkan ke cadangan");

            x.Write("f9", "terbaru");
            x.Go();
            x.Vm.Files = before; // snapshot lama dikembalikan
            x.Vm.Token = token;
            r = x.Go();
            Ok(x.Read("f9") == "terbaru" && x.Vm.Get("f9") == "terbaru" && r.Deleted == 0 && r.Recovered.Count == 0, "snapshot lama tidak menimpa atau menghapus file yang lebih baru");
            x.Vm.Files.Clear();
            x.Vm.Folder = "2:2";
            r = x.Go();
            Ok(r.Recovered.Count == 0 && r.Waiting.Count == 0 && x.Vm.Get("f9") == "terbaru", "folder VM yang dibuat ulang diisi lagi, tidak ada yang dihapus di Windows");
        }

        using (var x = new Pair())
        {
            x.Write("a.txt", "a");
            x.Write("b.txt", "b");
            x.Go();
            x.Write("a.txt", "ketikan");
            bool done = false;
            x.Vm.Before = op =>
            {
                if (op == "send-tulis" && !done)
                {
                    done = true;
                    x.Vm.Put("a.txt", "container");
                }
            };
            x.Go();
            Ok(x.Vm.Get("a.txt") == "container", "file yang berubah di VM saat dikirim tidak ditimpa");
            x.Go();
            Ok(x.Vm.Get("a.txt") == "ketikan" && x.Kept().Single() == "container", "lalu diputuskan ulang: kedua versi selamat");
            x.Vm.Put("b.txt", "dari vm");
            done = false;
            x.Vm.Before = op =>
            {
                if (op == "pull-baca" && !done)
                {
                    done = true;
                    x.Write("b.txt", "ketikan b");
                }
            };
            x.Go();
            Ok(x.Read("b.txt") == "ketikan b", "file yang diketik saat diambil tidak ditimpa");
            x.Go();
            Ok(x.Vm.Get("b.txt") == "ketikan b" && x.Kept().Contains("dari vm"), "lalu versi VM dicadangkan");
            x.Vm.Before = _ => { };

            x.Vm.Put("b.txt", "");
            x.Go();
            Ok(x.Read("b.txt") == "" && x.Kept().Contains("ketikan b"), "file yang menjadi kosong di VM: isi Windows dicadangkan");
            x.Write("a.txt", "win");
            x.Vm.Put("a.txt", "rahasia container");
            x.Vm.Unreadable.Add("a.txt");
            var r = x.Go();
            Ok(x.Vm.Get("a.txt") == "rahasia container" && r.Skipped.ContainsKey("a.txt"), "versi VM yang tidak bisa dicadangkan tidak ditimpa");
            x.Vm.Unreadable.Clear();
            x.Write(".git/index.lock", "");
            x.Vm.Put("vm.txt", "x");
            Ok(x.Go().Pulled.Count == 0 && x.Read("vm.txt") == null, "tidak menulis ke Windows selama Git bekerja");
            File.Delete(x.At(".git/index.lock"));

            x.Vm.Put("vm.txt", "y");
            x.Write("a.txt", "win2");
            x.Go();
            x.Write("a.txt", "win3");
            x.Vm.Before = op => { if (op == "token") throw new IOException("putus"); };
            Ok(Throws(() => x.Go()), "koneksi putus dilaporkan");
            x.Vm.Before = _ => { };
            x.Reopen();
            r = x.Go();
            Ok(x.Vm.Get("a.txt") == "win3" && r.TwoVersions.Count == 0 && r.Recovered.Count == 0, "setelah putus di tengah jalan, dilanjutkan tanpa konflik palsu");
        }

        using (var x = new Pair())
        {
            x.Write("a.txt", "a");
            x.Sync.Watch();
            x.Sync.Pump().Wait();
            x.Write("sub/b.txt", "b");
            x.Vm.Put("log/x.txt", "log");
            x.Sync.VmChanged(new[] { "log" });
            int full = x.Vm.Lists;
            Ok(Until(8, () => { x.Sync.Pump().Wait(); return x.Vm.Get("sub/b.txt") == "b" && x.Read("log/x.txt") == "log"; }).Result, "perubahan langsung dari kedua sisi diteruskan");
            Directory.Delete(x.At("sub"), true);
            Ok(Until(8, () => { x.Sync.Pump().Wait(); return x.Vm.Get("sub/b.txt") == null; }).Result && x.Vm.Get("a.txt") == "a", "folder yang dihapus di Windows hilang dari VM");
            System.Threading.Thread.Sleep(900);
            x.Sync.Pump().Wait();
            int quiet = x.Vm.Lists;
            x.Sync.Pump().Wait();
            Ok(x.Vm.Lists == quiet, "tanpa perubahan, VM tidak ditanya");
        }

        using (var x = new Pair("vendor/\nnode_modules/\n"))
        {
            x.Write("vendor/a.php", "lama");
            x.Write("vendor/lokal.php", "lokal");
            x.Vm.Put("vendor/a.php", "baru");
            x.Vm.Put("vendor/dalam/b.php", "b");
            x.Vm.Put("vendor/aux.php", "x");
            x.Vm.Put("node_modules/n.js", "n");
            x.Vm.Put("src/kode.php", "k");
            x.Vm.Links.Add("vendor/bin");
            x.Go();
            Ok(string.Join(" ", x.Sync.Dependencies().Result.Select(d => d.Folder).OrderBy(d => d)) == "node_modules vendor", "folder dependensi di VM terdaftar");
            var r = x.Sync.CopyDependencies(new[] { "vendor", "src" }, default).Result;
            Ok(r.Copied == 2 && x.Read("vendor/a.php") == "baru" && x.Read("vendor/dalam/b.php") == "b" && x.Read("vendor/lokal.php") == "lokal" && x.Read("node_modules/n.js") == null, "folder yang dipilih disalin, tidak ada yang dihapus");
            Ok(r.Skipped.ContainsKey("vendor/bin") && r.Skipped.ContainsKey("vendor/aux.php"), "tautan dan nama terlarang dilaporkan");
            Ok(x.Sync.CopyDependencies(new[] { "vendor" }, default).Result.Copied == 0, "salinan kedua tidak mengulang file yang sama");
            x.Write("vendor/a.php", "diubah di Windows");
            x.Go();
            Ok(x.Vm.Get("vendor/a.php") == "baru" && x.Vm.Get("vendor/lokal.php") == null, "folder dependensi tidak pernah terkirim balik");
        }

        using (var x = new Pair(null))
        {
            var second = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            x.Write("a", "satu");
            x.Write("b", "dua.");
            File.SetLastWriteTimeUtc(x.At("a"), second.AddMilliseconds(100));
            File.SetLastWriteTimeUtc(x.At("b"), second.AddMilliseconds(100.2));
            x.Go();
            x.Vm.Files.Remove("a", out var moved);
            x.Vm.Files["b"] = moved;
            x.Go();
            Ok(x.Read("b") == "satu", "mv di VM terlihat walaupun ukuran dan detiknya sama: " + x.Read("b"));
        }

        Ok(VmWatcher.Decode("+612fc3a9") == "a/é" && new[] { "SIAP", "+", "+6", "+zz", "Connection closed" }.All(l => VmWatcher.Decode(l) == null), "laporan pemantau dibaca, pesan lain diabaikan");

        using (var x = new Pair(null))
        {
            // Proyek lama: daftar Jangan disalin, dan folder yang hanya disalin saat pertama.
            x.P.UseGitIgnore = false;
            x.P.Exclude = ProjectConfig.DefaultExclude;
            x.P.FirstCopyOnly = "/storage";
            x.Reopen();
            x.Write("storage/awal.txt", "s");
            x.Write("vendor/v.php", "v");
            x.Go();
            x.Vm.Put("storage/log.txt", "log");
            File.Delete(x.At("storage/awal.txt"));
            x.Go();
            Ok(x.Vm.Get("storage/awal.txt") == "s" && x.Read("storage/log.txt") == null && x.Vm.Get("vendor/v.php") == null, "aturan proyek lama tetap berlaku di kedua arah");
        }
    }

    static void TwoWaySuite(int seed, int count)
    {
        TwoWayRules();
        TwoWaySync();
        Random(seed, count);
    }
}
