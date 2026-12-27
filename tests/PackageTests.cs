using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;
using VmControl;

/// <summary>Mencopot aplikasi hasil installer, dan isi paketnya.</summary>
static partial class Tests
{
    static void Removal()
    {
        var root = TempDir();
        var name = @"Software\VMControlTes-" + Guid.NewGuid().ToString("N");
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(name);
            var bin = Path.Combine(root, "bin");
            var link = Path.Combine(root, "uji.lnk");
            var cli = new CliInstaller(bin, key, () => new MemoryStream(new byte[] { 1 }));
            var start = new Autostart(link);
            var other = Path.Combine(root, "aplikasi lain", "VMControl.exe");

            Removal removal = new(cli, start);
            removal.Detach(Environment.ProcessPath);
            Ok(!cli.Enabled && !start.Enabled, "mencopot tanpa docker dan shortcut tidak gagal");

            key.SetValue("Path", @"C:\a", RegistryValueKind.ExpandString);
            Ok(removal.OwnsData(other), "tanpa pemilik lain, pertanyaan data ditampilkan");
            cli.Enabled = true;
            Ok(!removal.OwnsData(other) && removal.OwnsData(Environment.ProcessPath), "data yang dipakai VM Control lain tidak ditawarkan untuk dihapus");
            start.Enabled = true;
            Ok(string.Equals(start.Target, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase), "tujuan shortcut Startup terbaca: " + start.Target);
            removal.Detach(other);
            Ok(cli.Enabled && start.Enabled, "docker dan shortcut milik salinan aplikasi lain tidak dilepas");
            removal.Detach(Environment.ProcessPath.ToUpperInvariant());
            Ok(cli.Announced.IsCompleted, "Windows sudah diberi tahu sebelum programnya ditutup");
            Ok(!cli.Enabled && !start.Enabled && (string)key.GetValue("Path") == @"C:\a", "docker dilepas dari PATH dan shortcut Startup dihapus: " + key.GetValue("Path"));

            cli.Enabled = true;
            start.Enabled = true;
            File.Delete(Path.Combine(bin, "app.path"));
            File.WriteAllText(link, "rusak");
            removal.Detach(Environment.ProcessPath);
            Ok(cli.Enabled && File.Exists(link), "yang pemiliknya tidak diketahui dibiarkan");
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(name, false);
            Directory.Delete(root, true);
        }
    }

    /// <summary>Pilihan simpan atau hapus data setelah aplikasi dicopot.</summary>
    static async Task Leftovers()
    {
        var root = TempDir();
        string data = Path.Combine(root, "setelan"), vmRoot = Path.Combine(root, "vm saya"), project = Path.Combine(root, "proyek"), outside = Path.Combine(root, "luar");
        void write(params string[] path)
        {
            var file = Path.Combine(path);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, "isi");
        }
        AppConfig fill()
        {
            foreach (var f in new[] { "config.json", "config.json.bak", "app.log", "known_hosts", "pembaruan.json", @"bin\docker.exe", @"cache\ubuntu.img", @"sync\a.json", @"pulih\Toko\a.txt" })
                write(data, f);
            foreach (var f in new[] { @"vm\ubuntu.qcow2", @"vm\id_ed25519", @"vm\id_ed25519.pub", @"vm\console.log", @"qemu\qemu-system-x86_64.exe", @"qemu\share\bios.bin" })
                write(vmRoot, f);
            write(project, "kode.txt");
            write(outside, "penting.txt");
            var c = new AppConfig { QemuDir = vmRoot, FilePath = Path.Combine(data, "config.json") };
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = project, VmDir = "/home/dev/toko" });
            return c;
        }
        string all() => string.Join("|", Directory.GetFileSystemEntries(root, "*", SearchOption.AllDirectories).Order());
        try
        {
            var c = fill();
            var before = all();
            int gentle = 0, force = 0;
            bool off = true;
            async Task<FakeDialogs> ask(params bool[] answers)
            {
                var ui = new FakeDialogs();
                foreach (var a in answers)
                    ui.Answers.Enqueue(a);
                await new Farewell(c, ui)
                {
                    TurnOff = () => Task.FromResult(++gentle > 0 && off),
                    ForceOff = () => Task.FromResult(++force)
                }.Run();
                return ui;
            }

            var keep = await ask(false);
            Ok(all() == before && keep.Asked.Count == 1 && gentle == 1 && force == 0 && keep.Notified.Count == 0, "simpan data: tidak ada yang berubah, Docker dimatikan dengan rapi");
            Ok(keep.Buttons[0] == "Hapus semua data | Simpan data | bahaya", "pilihannya jelas, dan menutup jendela berarti menyimpan: " + keep.Buttons[0]);
            var unsure = await ask(true, false);
            Ok(all() == before && unsure.Asked.Count == 2 && force == 0, "ragu di pertanyaan kedua: data tetap ada");
            off = false;
            Ok((await ask(false)).Notified.Single().Contains("masih menyala") && all() == before, "Docker yang tidak mau mati dijelaskan");

            write(vmRoot, "skrip-saya.ps1");
            write(vmRoot, "vm", "seed", "punya-pengguna.txt");
            write(data, "catatan-saya.txt");
            var link = Path.Combine(data, "cache", "tautan");
            var made = await ProcessRunner.Exec("cmd.exe", "/d /c mklink /J \"" + link + "\" \"" + outside + "\"", 10000, null, default);
            var gone = await ask(true, true);
            var rest = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).Order(StringComparer.Ordinal).ToList();
            Ok(made.Ok && force == 1 && string.Join("|", rest) == @"luar\penting.txt|proyek\kode.txt|setelan\catatan-saya.txt|vm saya\skrip-saya.ps1|vm saya\vm\seed\punya-pengguna.txt", "hapus semua: proyek, isi tautan, dan file lain milik pengguna tetap ada: " + string.Join("|", rest));
            Ok(gone.Notified.Single().StartsWith("Semua data VM Control sudah dihapus."), "hasilnya dikabarkan");
            Ok((await ask(true, true)).Asked.Count == 0, "tanpa data yang tertinggal tidak ada pertanyaan");

            Directory.Delete(data, true);
            Directory.Delete(vmRoot, true);
            c = fill();
            using (new FileStream(Path.Combine(vmRoot, "vm", "ubuntu.qcow2"), FileMode.Open, FileAccess.Read, FileShare.Read))
                Ok(new LeftoverData(c).Delete(2).Single().EndsWith("ubuntu.qcow2") && !Directory.Exists(data), "file yang sedang dipakai dilaporkan, yang lain tetap dihapus");
            Ok(new LeftoverData(c).Delete().Count == 0 && !Directory.Exists(vmRoot), "folder yang sudah kosong ikut dihapus");
            c.QemuDir = "";
            Ok(new LeftoverData(c).Existing().Count == 0, "letak VM yang kosong tidak menunjuk ke folder lain");
        }
        finally { await DeleteSoon(root); }
    }

    static string RepoDir()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !File.Exists(Path.Combine(d.FullName, "VmControl.slnx")))
            d = d.Parent;
        return d?.FullName ?? throw new Exception("Jalankan tes ini dari folder proyek.");
    }

    static Task<CmdResult> Script(string name, string args) => ProcessRunner.Exec("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + Path.Combine(RepoDir(), "installer", name) + "\" " + args, 60000, null, default);

    /// <summary>Skrip yang dipakai alur rilis di GitHub.</summary>
    static async Task Releasing()
    {
        Func<string, string, Task<CmdResult>> version = (name, tags) => Script("versi.ps1", "-Nama \"" + name + "\" -Tags \"" + tags + "\"");
        var good = await Task.WhenAll(version("vmc-3.0.0", ""), version("vmc-3.10.0", "vmc-3.9.0 vmc-3.2.11 lain"), version("vmc-3.0.0", "vmc-3.0.0 vmc-2.9.9"));
        Ok(string.Join(",", good.Select(r => r.Ok ? r.Out.Trim() : r.Message)) == "3.0.0,3.10.0,3.0.0", "nama rilis yang benar diterima: " + string.Join(",", good.Select(r => r.Out.Trim())));
        var names = new[] { "vmc-3.0", "v3.0.0", "vmc-3.0.0-beta", "vmc-03.0.0", "VMC-3.0.0", "vmc-3.0.0;calc" };
        var bad = await Task.WhenAll(names.Select(n => version(n, "")));
        Ok(bad.All(r => !r.Ok && r.Message.Contains("vmc-x.x.x")), "nama rilis yang salah ditolak: " + string.Join(", ", names));
        var old = await Task.WhenAll(version("vmc-3.0.0", "vmc-3.0.1"), version("vmc-3.9.0", "vmc-3.10.0"));
        Ok(old.All(r => !r.Ok && r.Message.Contains("tidak lebih baru")), "versi yang lebih lama ditolak: " + old[1].Message);

        var root = TempDir();
        try
        {
            var setup = Path.Combine(root, "Setup.exe");
            File.WriteAllText(setup, "installer");
            var to = Path.Combine(root, "rilis baru");
            var r = await Script("catatan.ps1", "-Versi 3.0.0 -Setup \"" + setup + "\" -Ke \"" + to + "\"");
            var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(setup))).ToLowerInvariant();
            var files = Directory.Exists(to) ? Directory.GetFiles(to).Select(Path.GetFileName).OrderBy(f => f, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            Ok(files.SequenceEqual(new[] { "catatan.md", "versi.json", "vmc-3.0.0-setup.exe", "vmc-3.0.0-setup.exe.sha256" }), "file rilis: " + string.Join(", ", files) + " " + r.Message);
            var notes = File.ReadAllText(Path.Combine(to, "catatan.md"));
            Ok(notes.StartsWith("## Yang baru sejak 2.0.0") && notes.Contains("## Memasang atau memperbarui") && notes.Contains("bersama Windows") && !notes.Contains('\r'), "catatan rilis memuat yang baru dan cara memasang");
            await Script("catatan.ps1", "-Versi 3.0.9 -Setup \"" + setup + "\" -Ke \"" + Path.Combine(root, "lain") + "\"");
            Ok(File.ReadAllText(Path.Combine(root, "lain", "catatan.md")).StartsWith("## Memasang"), "versi tanpa catatan tetap bisa dirilis");
            Ok(ReleaseCheck.Parse(File.ReadAllText(Path.Combine(to, "versi.json"))) == new Version(3, 0, 0), "versi.json di rilis terbaca oleh aplikasi");
            Ok(File.ReadAllText(Path.Combine(to, "vmc-3.0.0-setup.exe.sha256")) == hash + "  vmc-3.0.0-setup.exe\n" && File.ReadAllText(Path.Combine(to, "catatan.md")).Contains("`" + hash + "`"), "hash di catatan rilis sama dengan installernya");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Skrip pembuat paket, dengan QEMU palsu.</summary>
    static async Task Packaging()
    {
        var root = TempDir();
        try
        {
            var script = Path.Combine(RepoDir(), "installer", "siapkan.ps1");
            string app = Path.Combine(root, "app"), qemu = Path.Combine(root, "qemu"), to = Path.Combine(root, "isi"), list = Path.Combine(root, "daftar.txt");
            Directory.CreateDirectory(app);
            Directory.CreateDirectory(Path.Combine(qemu, "share"));
            File.WriteAllText(Path.Combine(app, "VMControl.exe"), "aplikasi");
            File.WriteAllText(Path.Combine(qemu, "qemu-img.exe"), "img");
            File.WriteAllText(Path.Combine(qemu, "share", "bios.bin"), "bios");
            File.WriteAllText(Path.Combine(qemu, "qemu-system-arm.exe"), "tidak perlu");
            Func<string, string> line = f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(qemu, f)))).ToLowerInvariant() + "  " + f.Replace('\\', '/');
            File.WriteAllLines(list, new[] { line("qemu-img.exe"), line(@"share\bios.bin") });
            Func<Task<CmdResult>> pack = () => ProcessRunner.Exec("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" -App \"" + app + "\" -Qemu \"" + qemu + "\" -Daftar \"" + list + "\" -Ke \"" + to + "\"", 60000, null, default);

            var r = await pack();
            var files = Directory.Exists(to) ? Directory.GetFiles(to, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(to, f)).OrderBy(f => f, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            Ok(r.Ok && files.SequenceEqual(new[] { "LISENSI-QEMU.txt", "VMControl.exe", @"qemu\qemu-img.exe", @"qemu\share\bios.bin" }), "hanya file di daftar yang ikut: " + string.Join(", ", files) + " " + r.Message);

            // Satu per satu, supaya tiap pola terbukti dikenali.
            var seen = new List<string>();
            foreach (var bad in new[] { "ubuntu.qcow2", "id_ed25519", "id_ed25519.pub", "known_hosts", "config.json", "config.json.bak", ".env" })
            {
                var f = Path.Combine(app, "dalam", bad);
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                File.WriteAllText(f, "x");
                r = await pack();
                if (!r.Ok && r.Message.Contains(bad))
                    seen.Add(bad);
                File.Delete(f);
            }
            Ok(seen.Count == 7, "file pribadi menggagalkan pembuatan paket: " + string.Join(", ", seen));

            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var leaked = new List<string>();
            foreach (var encoding in new[] { Encoding.Latin1, Encoding.Unicode })
            {
                File.WriteAllBytes(Path.Combine(app, "VMControl.exe"), new byte[] { 0, 255, 7 }.Concat(encoding.GetBytes(profile.ToLowerInvariant() + @"\kode\x.pdb")).ToArray());
                r = await pack();
                if (!r.Ok && r.Message.Contains("VMControl.exe"))
                    leaked.Add(encoding.WebName);
            }
            Ok(leaked.Count == 2, "path folder akun di dalam program menggagalkan pembuatan paket: " + string.Join(", ", leaked));
            File.WriteAllText(Path.Combine(app, "VMControl.exe"), "aplikasi");

            File.WriteAllText(Path.Combine(qemu, "share", "bios.bin"), "diubah");
            r = await pack();
            Ok(!r.Ok && r.Message.Contains("bios.bin"), "file QEMU yang isinya berbeda ditolak: " + r.Message.Split('\n')[0]);
            File.Delete(Path.Combine(qemu, "share", "bios.bin"));
            r = await pack();
            Ok(!r.Ok && r.Message.Contains("bios.bin"), "file QEMU yang hilang ditolak");
        }
        finally { Directory.Delete(root, true); }
    }
}
