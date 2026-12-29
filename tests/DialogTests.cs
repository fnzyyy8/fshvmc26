using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Tulisan tombol tiap pertanyaan, dan isian Ubah proyek yang tersembunyi. Tanpa VM.</summary>
static partial class Tests
{
    static async Task DialogSuite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-dialog-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var c = AppConfig.Load(Path.Combine(dir, "config.json"));
            c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            c.QemuDir = dir;
            FakeDisk(dir);
            c.Projects.Clear();
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", AutoSync = false });
            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            await Questions(app, new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk"))), ui);
            HiddenFields(c, ui, dir);
            app.Shutdown();
        }
        finally { await DeleteSoon(dir); }
    }

    static async Task Questions(AppState app, MainViewModel main, FakeDialogs ui)
    {
        ui.Answer = false;
        async Task check(string what, Func<Task> press, string buttons, params string[] parts)
        {
            ui.Asked.Clear();
            ui.Buttons.Clear();
            await press();
            Ok(ui.Buttons.Count == 1 && ui.Buttons[0] == buttons && parts.All(ui.Asked[0].Contains) && app.IsIdle, what + ": " + string.Join(" ; ", ui.Buttons) + "  <  " + string.Join(" ; ", ui.Asked).Replace("\n", " "));
        }
        Task run(Action action)
        {
            action();
            return Task.CompletedTask;
        }
        app.ShowStatus(S(In("toko", "toko-web", "running")));
        await check("Matikan", () => main.StopCommand.ExecuteAsync(null), "Matikan | Batal", "Semua proyek ikut berhenti", "tetap ada");
        await check("Nyalakan ulang", () => main.RestartCommand.ExecuteAsync(null), "Nyalakan ulang | Batal", "tetap ada");
        await check("Matikan paksa", () => run(() => main.ConfirmForceStop()), "Matikan paksa | Tunggu dulu | bahaya", "database");
        var p = main.Projects;
        p.SelectKey("p:Toko");
        await check("Hapus container proyek", () => p.RunComposeCommand.ExecuteAsync(ComposeCommand.Down), "Hapus container | Batal | bahaya", "hilang", "tetap ada");
        await check("Ganti file di VM", () => p.SyncCommand.ExecuteAsync(true), "Ganti file | Batal | bahaya", ".env", "hilang");
        app.Config.Projects[0].TwoWay = true;
        await check("Ganti file di VM, dua arah", () => p.SyncCommand.ExecuteAsync(true), "Ganti file | Batal | bahaya", ".env", "folder cadangan");
        app.Config.Projects[0].TwoWay = false;
        await check("Lepas dari daftar", () => run(() => p.RemoveCommand.Execute(null)), "Lepas | Batal", "tidak dihapus");
        p.SelectKey("c:toko-web");
        await check("Hapus satu container", () => p.RunContainerCommand.ExecuteAsync(ContainerCommand.Remove), "Hapus container | Batal | bahaya", "toko-web", "hilang", "tetap ada");
        main.Settings.SelectedSnapshot = "aman";
        await check("Kembalikan snapshot", () => main.Settings.RestoreSnapshotCommand.ExecuteAsync(null), "Kembalikan | Batal | bahaya", "aman", "hilang");
        await check("Hapus snapshot", () => main.Settings.DeleteSnapshotCommand.ExecuteAsync(null), "Hapus | Batal | bahaya", "aman", "tidak berubah");
        main.System.Selected = new ServiceRow { Name = "cron.service" };
        await check("Hentikan layanan", () => main.System.RunUnitCommand.ExecuteAsync(UnitCommand.Stop), "Hentikan | Batal", "cron");
        await check("Restart layanan", () => main.System.RunUnitCommand.ExecuteAsync(UnitCommand.Restart), "Restart | Batal", "cron");
        await check("Perbarui Ubuntu", () => main.System.UpgradeCommand.ExecuteAsync(null), "Perbarui | Batal");
        await check("Bersihkan Docker", () => main.System.PruneCommand.ExecuteAsync(null), "Hapus | Batal", "tidak disentuh");
        using (app.BeginCommand(false))
            await check("Keluar saat ada perintah terminal", () => run(() => main.Quit()), "Keluar | Batal", "1 perintah dari terminal", "localhost");
        ui.Asked.Clear();
        ui.Buttons.Clear();
        bool quit = true;
        await app.Run("Uji", _ => run(() => quit = main.Quit()));
        Ok(!quit && ui.Buttons.Single() == "Keluar | Batal" && ui.Asked[0].StartsWith("Keluar"), "Keluar saat ada pekerjaan: " + ui.Buttons.Single() + "  <  " + ui.Asked[0]);
    }

    static void HiddenFields(AppConfig c, FakeDialogs ui, string dir)
    {
        ProjectEditViewModel save(Action<ProjectEditViewModel> set)
        {
            var e = new ProjectEditViewModel(c, null, ui) { Name = "Baru", WindowsDir = dir, VmDir = "/home/dev/baru" };
            set(e);
            e.SaveCommand.Execute(null);
            return e;
        }
        Ok(!new ProjectEditViewModel(c, null, ui).ShowMore && !new ProjectEditViewModel(c, c.Projects[0], ui).ShowMore, "Pengaturan lain tertutup saat jendela dibuka");
        Ok(save(e => e.Ports = "80").ShowMore && save(e => e.Url = "x").ShowMore && save(e => e.VmDir = "/etc").ShowMore && save(e => e.VmDir = "/home/dev/toko").ShowMore, "isian tersembunyi yang salah langsung terlihat");
        Ok(!save(e => e.Name = "").ShowMore && !save(e => e.Name = "toko").ShowMore && !save(e => e.WindowsDir = @"C:\tidak\ada").ShowMore, "kesalahan di isian yang terlihat tidak membukanya");

        var old = new ProjectConfig { Name = "Lama", WindowsDir = dir, VmDir = "/home/dev/lama", ComposeFiles = "a.yml, b.yml", Url = "http://127.0.0.1:8000/masuk", Ports = "8001", Exclude = "x,\ny", FirstCopyOnly = "/z", UseGitIgnore = true, AutoSync = false, TwoWay = true, AutoStart = true };
        var edit = new ProjectEditViewModel(c, old, ui) { Name = "Lama 2" };
        edit.SaveCommand.Execute(null);
        var same = edit.Result.Clone();
        same.Name = old.Name;
        Ok(edit.Result.Name == "Lama 2" && typeof(ProjectConfig).GetProperties().All(x => Equals(x.GetValue(same), x.GetValue(old))), "mengubah nama saja tidak mengubah isian lain");

        var typed = save(e => e.VmDir = "");
        Ok(typed.Result?.VmDir == "/home/dev/" + Path.GetFileName(dir), "folder diketik tanpa Pilih: folder VM diisi sendiri: " + typed.Result?.VmDir + typed.Error);
        var retyped = save(e => { e.Name = ""; e.VmDir = ""; });
        retyped.Name = "Baru";
        retyped.AutoSync = false;
        retyped.WindowsDir = @"C:\Kode\Lain";
        retyped.SaveCommand.Execute(null);
        Ok(retyped.Result?.VmDir == "/home/dev/lain", "folder diketik ulang setelah gagal disimpan: folder VM ikut berganti: " + retyped.Result?.VmDir);
        ui.Folder = @"C:\Kode\Salah";
        var twice = new ProjectEditViewModel(c, null, ui);
        twice.BrowseCommand.Execute(null);
        ui.Folder = @"C:\Kode\Benar";
        twice.BrowseCommand.Execute(null);
        Ok(twice.Name == "Benar" && twice.VmDir == "/home/dev/benar", "salah pilih folder lalu memilih lagi: nama dan folder VM ikut berganti");
        twice.Name = "Punya saya";
        twice.VmDir = "/home/dev/punya";
        ui.Folder = @"C:\Kode\Lain";
        twice.BrowseCommand.Execute(null);
        Ok(twice.Name == "Punya saya" && twice.VmDir == "/home/dev/punya", "yang diketik sendiri tidak ditimpa");
        var kept = new ProjectEditViewModel(c, old, ui);
        kept.BrowseCommand.Execute(null);
        Ok(kept.Name == "Lama" && kept.VmDir == "/home/dev/lama", "proyek lama: memilih folder lain tidak mengubah folder VM");
        ui.Folder = null;
    }
}
