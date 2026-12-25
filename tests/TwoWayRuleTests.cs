using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.Linq;
using System.Text;
using VmControl;

/// <summary>Bagian sinkronisasi dua arah yang tidak butuh VM: keputusan, nama Windows, cadangan, dan penulisan file.</summary>
static partial class Tests
{
    static void TwoWayRules()
    {
        Decisions();
        Names();
        var root = TempDir();
        try
        {
            Recovery(root);
            Reader(root);
        }
        finally { Directory.Delete(root, true); }
    }

    static void Decisions()
    {
        Func<FileEntry, FileEntry, FileEntry, SyncAction> one = (l, r, was) =>
        {
            var rec = new SyncRecord();
            if (was != null)
                rec.Files["a"] = was;
            Func<FileEntry, Dictionary<string, FileEntry>> side = x => x == null ? new Dictionary<string, FileEntry>() : new Dictionary<string, FileEntry> { ["a"] = x };
            return SyncPlan.Decide(side(l), side(r), rec).GetValueOrDefault("a");
        };
        var was = new FileEntry { Size = 5, Mtime = 100.5, VmMtime = 100 };
        FileEntry sameL = E(5, 100.5), sameR = E(5, 100), newL = E(6, 200), newR = E(7, 300);
        Ok(one(sameL, sameR, was) == SyncAction.None, "tetap, tetap: tidak ada yang dikerjakan");
        Ok(one(newL, sameR, was) == SyncAction.Send, "berubah di Windows: kirim");
        Ok(one(sameL, newR, was) == SyncAction.Pull, "berubah di VM: ambil");
        Ok(one(newL, newR, was) == SyncAction.NeedHash, "berubah di dua sisi: bandingkan isinya");
        Ok(SyncPlan.Differs(newL, newR, true) == SyncAction.SendKeepVm, "isi berbeda: versi Windows dipakai, versi VM dicadangkan");
        Ok(one(null, sameR, was) == SyncAction.DeleteInVm, "dihapus di Windows: hapus di VM");
        Ok(one(sameL, null, was) == SyncAction.RecoverLocal, "dihapus di VM: pindahkan ke cadangan");
        Ok(one(null, newR, was) == SyncAction.Pull, "dihapus di Windows, berubah di VM: ambil versi VM");
        Ok(one(newL, null, was) == SyncAction.Send, "berubah di Windows, dihapus di VM: kirim lagi");
        Ok(one(null, null, was) == SyncAction.None, "dihapus di dua sisi");
        Ok(one(E(5, 100.6), sameR, was) == SyncAction.Send && one(sameL, E(5, 101), was) == SyncAction.Pull, "perubahan berukuran sama dalam 2 detik tetap terlihat");

        Ok(one(E(5, 100), E(5, 100), null) == SyncAction.NeedHash, "tanpa catatan, waktu yang sama belum membuktikan isinya sama");
        Ok(one(newL, null, null) == SyncAction.Send && one(null, newR, null) == SyncAction.Pull && one(newL, newR, null) == SyncAction.NeedHash, "tanpa catatan hanya digabungkan, tidak ada penghapusan");
        Ok(SyncPlan.Differs(newL, newR, false) == SyncAction.PullKeepLocal && SyncPlan.Differs(E(1, 300), E(2, 200), false) == SyncAction.SendKeepVm, "tanpa catatan, yang lebih baru dipakai dan yang lain dicadangkan");
    }

    static void Names()
    {
        foreach (var bad in new[] { "../luar.txt", "a//b", "/etc/x", "a/./b", "CON", "a/nul.txt", "com1", "a:b", "x.", "x ", "a\\b", "tanya?", "baris\nbaru", ".git/config", "sub/.GIT/hooks/x" })
            Ok(WindowsNames.Problem(bad) != null, "nama ditolak: " + bad.Replace("\n", "\\n"));
        Ok(new[] { "a/b c.txt", ".env", "日本/é.txt", "console.log", ".gitignore", "a.b.c" }.All(n => WindowsNames.Problem(n) == null), "nama biasa diterima");
        var hit = WindowsNames.Collisions(new[] { "Src/a.txt", "sama.txt" }, new[] { "src/b.txt", "Src/c.txt", "SAMA.txt", "x.txt", "X.txt", "sama.txt" });
        Ok(string.Join(" ", hit.OrderBy(x => x, StringComparer.Ordinal)) == "SAMA.txt src/b.txt x.txt", "nama yang hanya berbeda huruf besar-kecil: " + string.Join(" ", hit));
    }

    static void Recovery(string root)
    {
        var store = new RecoveryStore(root);
        var p = new ProjectConfig { Name = "Toko: a/b." };
        var src = Path.Combine(root, "asli.txt");
        File.WriteAllText(src, "satu");
        string one = store.Save(p, "sub/asli.txt", src, "uji"), two = store.Save(p, "sub/asli.txt", src, "uji");
        Ok(one != two && File.ReadAllText(one) == "satu" && File.ReadAllText(two) == "satu" && File.Exists(src), "tiap cadangan menjadi file sendiri");
        Ok(one.StartsWith(Path.Combine(root, "pulih") + "\\") && File.ReadAllLines(Path.Combine(store.FolderOf(p), "catatan.txt")).Length == 2, "cadangan berada di folder pulih, alasannya dicatat");
        var other = new ProjectConfig { Name = "Bentrok" };
        Ok(new[] { "a", "a/x", "a", "b/c", "b" }.Select(n => store.Save(other, n, src, "uji")).Distinct().Count(File.Exists) == 5, "file dan folder bernama sama bisa dicadangkan bersamaan");
        Ok(Throws(() => store.Save(p, "../../lari.txt", src, "uji")) && !File.Exists(Path.Combine(root, "pulih", "lari.txt")), "cadangan tidak pernah keluar dari foldernya");
        Ok(new[] { "..", "CON", "" }.All(n => Path.GetDirectoryName(store.FolderOf(new ProjectConfig { Name = n })) == Path.Combine(root, "pulih")), "nama proyek aneh tetap di dalam folder pulih");
        foreach (var d in new[] { "2020-01-01 10.00.00", "milik saya" })
        {
            Directory.CreateDirectory(Path.Combine(store.FolderOf(p), d));
            File.WriteAllText(Path.Combine(store.FolderOf(p), d, "x.txt"), "x");
        }
        store.Clean(DateTime.Now);
        Ok(!Directory.Exists(Path.Combine(store.FolderOf(p), "2020-01-01 10.00.00")) && Directory.Exists(Path.Combine(store.FolderOf(p), "milik saya")) && File.Exists(one), "hanya cadangan yang lebih tua dari 14 hari dihapus");
        store.Clean(DateTime.Now.AddDays(15));
        Ok(!File.Exists(one) && File.Exists(src), "cadangan hilang setelah 14 hari");
    }

    static MemoryStream TarOf(params (string Name, string Text)[] files)
    {
        var m = new MemoryStream();
        using (var w = new System.Formats.Tar.TarWriter(m, TarEntryFormat.Pax, true))
            foreach (var f in files)
                w.WriteEntry(f.Text == null ? new PaxTarEntry(TarEntryType.SymbolicLink, f.Name) { LinkName = "/etc/passwd" }
                    : new PaxTarEntry(TarEntryType.RegularFile, f.Name) { DataStream = new MemoryStream(Encoding.UTF8.GetBytes(f.Text)), ModificationTime = DateTimeOffset.FromUnixTimeMilliseconds(1_700_000_000_250) });
        m.Position = 0;
        return m;
    }

    static void Reader(string root)
    {
        var dir = Path.Combine(root, "proyek");
        Directory.CreateDirectory(Path.Combine(dir, "folder"));
        Func<string, string> file = f => Path.Combine(dir, f);
        bool git = false;
        var backed = new List<string>();
        var reader = new VmReader(dir, () => git);
        Func<MemoryStream, string[], ReadResult> read = (tar, names) => reader.Read(tar, names.ToDictionary(n => n, n => VmReader.EntryOf(file(n))), (n, f, vm) => backed.Add(n)).Result;

        File.WriteAllText(file("ada.txt"), "lama");
        var r = read(TarOf(("./baru/dalam.txt", "isi"), ("ada.txt", "baru"), ("../luar.txt", "x"), ("tidak-diminta.txt", "x")), new[] { "baru/dalam.txt", "ada.txt", "../luar.txt" });
        Ok(File.ReadAllText(file(@"baru\dalam.txt")) == "isi" && File.ReadAllText(file("ada.txt")) == "baru" && backed.Single() == "ada.txt", "file baru dan file yang berubah ditulis");
        Ok(!File.Exists(Path.Combine(root, "luar.txt")) && r.Skipped.ContainsKey("../luar.txt") && !File.Exists(file("tidak-diminta.txt")), "path di luar proyek dan file yang tidak diminta tidak pernah ditulis");
        Ok(r.Done["ada.txt"].VmMtime == 1_700_000_000.25 && SyncPlan.SameLocal(r.Done["ada.txt"], VmReader.EntryOf(file("ada.txt"))), "waktu ubahnya disamakan");
        r = read(TarOf(("tautan", null), ("con.txt", "x"), ("folder", "x")), new[] { "tautan", "con.txt", "folder" });
        Ok(r.Skipped.Count == 3 && r.Done.Count == 0, "tautan, nama terlarang, dan nama folder dilewati: " + string.Join("; ", r.Skipped.Select(s => s.Key + " " + s.Value)));

        var decided = new Dictionary<string, FileEntry> { ["ada.txt"] = VmReader.EntryOf(file("ada.txt")), ["muncul.txt"] = null };
        File.WriteAllText(file("ada.txt"), "diketik pengguna");
        File.WriteAllText(file("muncul.txt"), "diketik pengguna");
        r = reader.Read(TarOf(("ada.txt", "vm"), ("muncul.txt", "vm")), decided, (n, f, vm) => { }).Result;
        Ok(r.Later.Count == 2 && File.ReadAllText(file("ada.txt")) == "diketik pengguna" && File.ReadAllText(file("muncul.txt")) == "diketik pengguna", "file yang berubah setelah keputusan dibuat tidak ditimpa");
        r = reader.Read(TarOf(("ada.txt", "vm")), new Dictionary<string, FileEntry> { ["ada.txt"] = VmReader.EntryOf(file("ada.txt")) }, (n, f, vm) => throw new IOException("disk penuh")).Result;
        Ok(r.Later.Single() == "ada.txt" && File.ReadAllText(file("ada.txt")) == "diketik pengguna", "cadangan gagal ditulis: file asli tidak diubah");

        var editor = new FileStream(file("ada.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = System.Threading.Tasks.Task.Delay(300).ContinueWith(_ => editor.Dispose());
        Ok(read(TarOf(("ada.txt", "vm")), new[] { "ada.txt" }).Done.Count == 1 && File.ReadAllText(file("ada.txt")) == "vm", "file yang terkunci editor dicoba lagi");
        release.Wait();
        using (new FileStream(file("ada.txt"), FileMode.Open, FileAccess.Read, FileShare.Read))
            Ok(read(TarOf(("ada.txt", "lagi")), new[] { "ada.txt" }).Later.Count == 1, "file yang tetap terkunci ditunda, bukan gagal");
        git = true;
        Ok(read(TarOf(("ada.txt", "lagi")), new[] { "ada.txt" }).Later.Count == 1 && File.ReadAllText(file("ada.txt")) == "vm", "tidak menulis selama Git bekerja");
        git = false;
        var whole = TarOf(("ada.txt", new string('z', 5000))).ToArray();
        Ok(Throws(() => read(new MemoryStream(whole, 0, whole.Length - 5000), new[] { "ada.txt" })) && File.ReadAllText(file("ada.txt")) == "vm", "kiriman yang terpotong tidak merusak file");
        Ok(!Directory.EnumerateFiles(dir, ".~*", SearchOption.AllDirectories).Any(), "tidak ada file sementara yang tertinggal");

        var outside = Path.Combine(root, "luar");
        Directory.CreateDirectory(outside);
        using (var mk = System.Diagnostics.Process.Start(ProcessRunner.Hidden("cmd.exe", "/c mklink /J \"" + file("sambungan") + "\" \"" + outside + "\"")))
            mk.WaitForExit();
        r = read(TarOf(("sambungan/x.txt", "x")), new[] { "sambungan/x.txt" });
        Ok(Directory.Exists(file("sambungan")) && r.Skipped.Count == 1 && !Directory.EnumerateFileSystemEntries(outside).Any(), "tidak menulis lewat tautan folder ke luar proyek");
        Directory.Delete(file("sambungan"));
    }
}
