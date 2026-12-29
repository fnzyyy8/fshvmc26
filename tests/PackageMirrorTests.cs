using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Salinan otomatis vendor dan node_modules dari VM ke Windows, untuk dibaca IDE.</summary>
static partial class Tests
{
    static void PackageMirror()
    {
        using var x = new Pair("vendor/\nnode_modules/\n");
        x.Sync.PackagePause = TimeSpan.Zero;
        Func<(int Copied, int Removed, bool Settled)> go = () => x.Sync.MirrorPackages(default).GetAwaiter().GetResult();
        x.Write("composer.json", "{}");
        x.Write("vendor/sendiri.php", "milik pengguna");
        x.Vm.Pack("vendor/pdf/Pdf.php", "class Pdf");
        x.Vm.Pack("vendor/pdf/lama/Tua.php", "tua");
        x.Vm.Pack("node_modules/.pnpm/vue@3/node_modules/vue/index.js", "vue");
        x.Vm.PackedLinks["node_modules/vue"] = "node_modules/.pnpm/vue@3/node_modules/vue";
        x.Go();
        var r = go();
        Ok(r.Copied == 3 && x.Read("vendor/pdf/Pdf.php") == "class Pdf", "paket di VM muncul di Windows");
        Ok(x.Read("node_modules/vue/index.js") == "vue" && new DirectoryInfo(x.At("node_modules/vue")).Attributes.HasFlag(FileAttributes.ReparsePoint), "tautan folder pnpm menjadi junction");
        r = go();
        Ok(r.Copied == 0 && r.Removed == 0, "tanpa perubahan tidak ada yang disalin");
        x.Go();
        Ok(!x.Vm.Files.Keys.Any(f => f.StartsWith("vendor/") || f.StartsWith("node_modules/")), "paket tidak pernah dikirim balik ke VM");

        x.Vm.Pack("vendor/pdf/Pdf.php", "class Pdf2");
        x.Vm.Packed.Remove("vendor/pdf/lama/Tua.php");
        x.Vm.PackedLinks.Remove("node_modules/vue");
        x.Vm.Pack("node_modules/vue/index.js", "bukan tautan lagi");
        r = go();
        Ok(x.Read("vendor/pdf/Pdf.php") == "class Pdf2", "paket yang diperbarui ikut diperbarui");
        Ok(x.Read("vendor/pdf/lama/Tua.php") == null && !Directory.Exists(x.At("vendor/pdf/lama")) && x.Read("vendor/sendiri.php") == "milik pengguna", "paket yang dihapus di VM hilang di Windows, file lain dibiarkan");
        Ok(x.Read("node_modules/vue/index.js") == "bukan tautan lagi" && x.Read("node_modules/.pnpm/vue@3/node_modules/vue/index.js") == "vue", "junction diganti folder biasa tanpa menyentuh tujuannya");

        x.Reopen();
        x.Sync.PackagePause = TimeSpan.Zero;
        x.Vm.Packed.Remove("vendor/pdf/Pdf.php");
        x.Vm.Pack("vendor/lain.php", "lain");
        go();
        Ok(x.Read("vendor/pdf/Pdf.php") == null && x.Read("vendor/lain.php") == "lain", "setelah aplikasi dibuka lagi, yang pernah disalin masih dikenali");

        x.Vm.Packed.Clear();
        x.Vm.PackedLinks.Clear();
        go();
        Ok(x.Read("vendor/lain.php") == "lain", "paket tetap ada di Windows saat container atau volumenya tidak ada");

        x.Vm.Pack("vendor/lain.php", "lain");
        go();
        Directory.Delete(x.At("vendor"), true);
        // Folder yang baru dihapus bisa masih dipegang pemindai Windows; aplikasinya juga mengulang.
        Ok(Until(8, () => go().Settled).Result && x.Read("vendor/lain.php") == "lain", "folder yang dihapus di Windows disalin lagi");

        int asked = 0;
        x.Vm.Before = op => { if (op == "paket" && asked++ < 10) x.Vm.Pack("vendor/sedang.php", "" + asked); };
        r = go();
        Ok(!r.Settled && x.Read("vendor/sedang.php") == null, "selama pemasangan masih berjalan, belum disalin");
        x.Vm.Before = _ => { };
        Ok(go().Settled && x.Read("vendor/sedang.php") != null, "disalin setelah pemasangannya selesai");

        using var open = new Pair(null);
        open.Sync.PackagePause = TimeSpan.Zero;
        open.Vm.Pack("vendor/a.php", "a");
        open.Sync.MirrorPackages(default).GetAwaiter().GetResult();
        Ok(open.Read("vendor/a.php") == null, "folder yang disinkronkan biasa tidak ikut disalin sebagai paket");

        using var py = new Pair(".venv/\n");
        py.Sync.PackagePause = TimeSpan.Zero;
        py.Write(".venv/Scripts/python.exe", "windows");
        py.Vm.Pack(".venv/lib/a.py", "a");
        py.Sync.MirrorPackages(default).GetAwaiter().GetResult();
        Ok(py.Read(".venv/lib/a.py") == null, ".venv buatan Windows tidak dicampur dengan isi VM");
    }

    static void NewProjectRules()
    {
        var p = ProjectConfig.New();
        Ok(p.TwoWay && p.CopyPackages && ProjectConfig.Split(p.Exclude).Contains("node_modules"), "proyek baru: kode dua arah, paket disalin dari VM");
        Ok(!new ProjectConfig().TwoWay && new ProjectConfig().CopyPackages, "proyek lama: arahnya tetap, paketnya ikut disalin");
    }
}
