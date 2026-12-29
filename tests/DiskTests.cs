using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Ukuran disk VM dari Setelan. Memakai qemu-img sungguhan pada disk kecil sementara.</summary>
static partial class Tests
{
    static async Task DiskSuite()
    {
        var own = AppConfig.Load(AppConfig.DefaultPath());
        var img = Path.Combine(own.QemuDir, "qemu", "qemu-img.exe");
        if (!File.Exists(img))
        {
            Console.WriteLine("lewat  ukuran disk: qemu-img tidak ada di laptop ini");
            return;
        }
        var dir = TempDir();
        try
        {
            foreach (var d in new[] { "vm", "qemu" })
                Directory.CreateDirectory(Path.Combine(dir, d));
            foreach (var f in Directory.GetFiles(Path.GetDirectoryName(img)).Where(f => f.EndsWith(".dll") || f == img))
                File.Copy(f, Path.Combine(dir, "qemu", Path.GetFileName(f)));
            var c = new AppConfig { QemuDir = dir };
            var ran = new List<string>();
            var q = new QemuService(c, null) { CanAccelerate = () => false, InVm = s => { ran.Add(s); return Task.FromResult(new CmdResult()); } };
            Func<string, Task> tool = async a => { var r = await ProcessRunner.Exec(img, a + " \"" + q.Disk + "\"", 60000, null, default); if (!r.Ok) throw new Exception(r.Message); };
            File.WriteAllText(q.QemuExe, "");
            Ok(q.DiskGb() == 0, "disk yang belum ada: ukurannya tidak diketahui");
            await ProcessRunner.Exec(img, "create -q -f qcow2 \"" + q.Disk + "\" 20G", 60000, null, default);
            await tool("snapshot -c awal");
            Ok(q.DiskGb() == 20, "ukuran disk dibaca: " + q.DiskGb());

            await Boot(q, _ => "siap");
            Ok(q.DiskGb() == 20 && ran.Count == 0, "tanpa pilihan, disk tidak disentuh");
            await q.Kill();
            c.DiskGb = 60;
            int sizeAtLaunch = 0;
            var r = await Boot(q, _ => { sizeAtLaunch = q.DiskGb(); return "siap"; });
            Ok(r.Error == null && sizeAtLaunch == 60, "disk dibesarkan sebelum VM dinyalakan, juga jika punya snapshot: " + sizeAtLaunch + " " + r.Error);
            Ok(ran.Count == 1 && ran[0].Contains("growpart") && ran[0].Contains("resize2fs"), "Ubuntu diminta memakai ruang barunya");
            await tool("check -q");
            await q.Kill();
            c.DiskGb = 30;
            await Boot(q, _ => "siap");
            Ok(q.DiskGb() == 60, "disk tidak pernah dikecilkan");
            await q.Kill();
            await tool("snapshot -a awal");
            c.DiskGb = 60;
            await Boot(q, _ => "siap");
            Ok(q.DiskGb() == 60, "setelah snapshot lama dikembalikan, dibesarkan lagi");
            await q.Kill();
            File.WriteAllText(q.Disk, "rusak");
            c.DiskGb = 90;
            r = await Boot(q, _ => "siap");
            Ok(r.Error == null, "gagal membesarkan tidak menghalangi VM menyala: " + r.Error);
        }
        finally { await DeleteSoon(dir); }
    }

    static async Task DiskSetting(AppState app, SettingsViewModel s)
    {
        s.Cpus = "2";
        s.FreeBytes = _ => 100L << 30; // tidak bergantung pada ruang kosong komputer yang menjalankan tes
        File.WriteAllBytes(app.Qemu.Disk, Header(20));
        await s.Load();
        Ok(s.DiskGb == "20" && s.DiskHint.StartsWith("20 sampai 90,"), "ukuran disk sekarang tampil: " + s.DiskGb + " | " + s.DiskHint);
        s.SaveCapacityCommand.Execute(null);
        Ok(app.Config.DiskGb == 0, "disk yang tidak diubah tidak ikut disimpan");
        s.DiskGb = "10";
        s.SaveCapacityCommand.Execute(null);
        Ok(app.Config.DiskGb == 0 && app.StatusText.StartsWith("Disk harus 20 sampai "), "disk tidak bisa dikecilkan: " + app.StatusText);
        s.DiskGb = "91";
        s.SaveCapacityCommand.Execute(null);
        Ok(app.Config.DiskGb == 0 && app.StatusText.StartsWith("Disk harus 20 sampai 90 "), "disk tidak bisa melebihi ruang kosong di Windows: " + app.StatusText);
        s.DiskGb = "21";
        s.SaveCapacityCommand.Execute(null);
        Ok(AppConfig.Load(app.Config.FilePath).DiskGb == 21, "ukuran disk baru tersimpan: " + app.StatusText);
        await s.Load();
        Ok(s.DiskGb == "21", "ukuran yang menunggu VM dinyalakan ulang tetap tampil");
    }

    /// <summary>Kepala file qcow2: hanya tanda dan ukurannya.</summary>
    static byte[] Header(int gb)
    {
        var b = new byte[104];
        new byte[] { (byte)'Q', (byte)'F', (byte)'I', 0xfb, 0, 0, 0, 3 }.CopyTo(b, 0);
        System.Buffers.Binary.BinaryPrimitives.WriteInt64BigEndian(b.AsSpan(24), (long)gb << 30);
        return b;
    }
}
