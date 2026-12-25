using System;
using System.IO;
using System.Threading.Tasks;
using VmControl;

/// <summary>Folder VM milik data lain tidak boleh tertimpa proyek baru.</summary>
static partial class Tests
{
    static async Task<bool> Refused(Func<Task> work)
    {
        try
        {
            await work();
            return false;
        }
        catch (InvalidOperationException) { return true; }
    }

    static void FolderGuard()
    {
        var root = TempDir();
        try
        {
            var src = Path.Combine(root, "toko");
            Directory.CreateDirectory(src);
            var cfg = AppConfig.Load(Path.Combine(root, "data", "config.json"));
            cfg.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            cfg.QemuDir = root;
            var p = new ProjectConfig { Name = "Toko", WindowsDir = src, VmDir = "/home/dev/toko", NewVmDir = true };
            using var ssh = new SshClient(cfg);
            int saved = 0;
            var vm = new FakeVm();
            vm.Put("milik-orang.txt", "penting");
            using (var s = new ProjectSync(ssh, p, _ => { }, vm) { Claimed = () => saved++ })
            {
                Ok(Refused(() => s.Full(false)).Result && p.NewVmDir && saved == 0, "folder VM berisi data lain: tidak ada yang disalin");
                Throws(() => s.Full(true).Wait()); // penyalinannya sendiri butuh VM
                Ok(!p.NewVmDir && saved == 1, "Timpa VM adalah persetujuan untuk memakai folder itu");
            }
            p.NewVmDir = true;
            var rec = SyncRecord.Load(SyncRecord.PathFor(cfg.DataDir, p.VmDir));
            rec.Source = src;
            rec.Save();
            using (var s = new ProjectSync(ssh, p, _ => { }, vm))
                Throws(() => s.Full(false).Wait());
            Ok(!p.NewVmDir, "proyek yang didaftarkan lagi boleh memakai folder lamanya");
        }
        finally { Directory.Delete(root, true); }
    }
}
