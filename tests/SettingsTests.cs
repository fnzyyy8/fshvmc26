using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using VmControl;

/// <summary>Setelan yang langsung tersimpan, RAM dalam GB, dan tombol layanan. Tanpa VM.</summary>
static partial class Tests
{
    static async Task SettingsSuite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-setelan-" + Guid.NewGuid().ToString("N"));
        var regName = @"Software\VMControlTes-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(dir);
        using var reg = Registry.CurrentUser.CreateSubKey(regName);
        try
        {
            var c = AppConfig.Load(Path.Combine(dir, "config.json"));
            c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            c.QemuDir = dir;
            c.Cpus = 1;
            var app = new AppState(c, new FakeDialogs());
            Stream exe = null;
            var cli = new CliInstaller(Path.Combine(dir, "bin"), reg, () => exe == null ? null : new MemoryStream(((MemoryStream)exe).ToArray()));
            var link = Path.Combine(dir, "uji.lnk");
            var s = new SettingsViewModel(app, new Autostart(link), cli);
            await SavedAtOnce(app, s, cli, link, () => exe = new MemoryStream(new byte[] { 1 }));
            var broken = new SettingsViewModel(app, new Autostart(Path.Combine(dir, "tidak-ada", "uji.lnk")), cli) { OpenAtLogin = true };
            Ok(!broken.OpenAtLogin && app.StatusText.StartsWith("Pengaturan gagal disimpan."), "buka saat masuk Windows yang gagal dipasang kembali mati: " + app.StatusText);
            await Memory(app, s);
            FakeDisk(dir);
            await DiskSetting(app, s);
            Updates(app, link, cli);
            ServiceButtons(app);
            app.Shutdown();
        }
        finally
        {
            Lang.Use(Language.Indonesian);
            Registry.CurrentUser.DeleteSubKeyTree(regName, false);
            await DeleteSoon(dir);
        }
    }

    static void Updates(AppState app, string link, CliInstaller cli)
    {
        Ok(Version.TryParse(AppRelease.Version, out var v) && v.Major >= 2, "versi aplikasi terbaca: " + AppRelease.Version);
        Ok(new[] { null, "", " ", "http://contoh.id/rilis", "file:///C:/x.exe", "C:\\x.exe", "bukan alamat" }.All(x => AppRelease.Page(x) == null), "alamat rilis yang kosong atau bukan https tidak dipakai");
        Ok(AppRelease.Page(" https://contoh.id/rilis ") == "https://contoh.id/rilis", "alamat rilis https dipakai");

        var opened = new System.Collections.Generic.List<string>();
        var none = new SettingsViewModel(app, new Autostart(link), cli) { ReleasesUrl = null, OpenPage = opened.Add };
        Ok(!none.CanUpdate && none.VersionText == "Versi terpasang: " + AppRelease.Version, "tanpa alamat rilis hanya versinya yang tampil: " + none.VersionText);
        none.OpenReleasesCommand.Execute(null);
        Ok(opened.Count == 0, "tanpa alamat rilis tidak ada yang dibuka");

        var s = new SettingsViewModel(app, new Autostart(link), cli) { ReleasesUrl = "https://contoh.id/rilis", OpenPage = opened.Add };
        s.OpenReleasesCommand.Execute(null);
        Ok(s.CanUpdate && opened.SequenceEqual(new[] { "https://contoh.id/rilis" }), "tombol membuka halaman rilis");
        s = new SettingsViewModel(app, new Autostart(link), cli) { ReleasesUrl = "https://contoh.id/rilis", OpenPage = _ => throw new System.ComponentModel.Win32Exception("tidak ada browser") };
        s.OpenReleasesCommand.Execute(null);
        Ok(app.StatusText.Contains("https://contoh.id/rilis") && app.StatusText.Contains("tidak ada browser"), "browser yang gagal dibuka dijelaskan beserta alamatnya: " + app.StatusText);

        var changed = new System.Collections.Generic.List<string>();
        s.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        Lang.Use(Language.English);
        Ok(changed.Contains("VersionText") && s.VersionText == "Installed version: " + AppRelease.Version, "versi mengikuti bahasa: " + s.VersionText);
        Lang.Use(Language.Indonesian);
    }

    static async Task SavedAtOnce(AppState app, SettingsViewModel s, CliInstaller cli, string link, Action addExe)
    {
        var path = app.Config.FilePath;
        app.Config.Notify = false;
        app.Config.DockerTunnel = false;
        await s.Load();
        app.Config.Notify = true;
        app.Config.DockerTunnel = true;
        app.StatusText = "tetap";
        await s.Load();
        File.WriteAllText(link, "");
        await s.Load();
        Ok(s.Notify && s.DockerTunnel && s.OpenAtLogin && !File.Exists(path) && new FileInfo(link).Length == 0 && app.StatusText == "tetap", "membuka Setelan tidak menulis apa pun");
        Ok(!s.ShowAdvanced, "Lanjutan tertutup");
        s.OpenAtLogin = false;
        Ok(!File.Exists(link), "buka saat masuk Windows langsung dimatikan");
        s.OpenAtLogin = true;
        Ok(File.Exists(link) && app.StatusText == "Pengaturan disimpan.", "buka saat masuk Windows langsung dinyalakan");
        LoginChoices(app, s, link);
        s.Notify = false;
        Ok(!AppConfig.Load(path).Notify, "pemberitahuan langsung tersimpan");

        s.DockerCommand = true;
        Ok(!s.DockerCommand && !cli.Enabled && app.StatusText.StartsWith("Perintah vmc gagal dipasang."), "perintah docker yang gagal dipasang kembali mati dan dijelaskan");
        addExe();
        s.DockerCommand = true;
        Ok(cli.Enabled && app.StatusText.Contains("Buka terminal baru"), "perintah docker langsung diaktifkan");
        var docker = Path.Combine(app.Config.DataDir, "bin", "docker.exe");
        Ok(!s.PlainDocker && !File.Exists(docker), "perintah docker tanpa vmc tidak tersedia secara bawaan");
        s.PlainDocker = true;
        Ok(File.Exists(docker), "perintah docker tanpa vmc dinyalakan");
        s.PlainDocker = false;
        Ok(!File.Exists(docker) && cli.Enabled && app.StatusText == "Pengaturan disimpan.", "docker saja yang dimatikan");
        s.DockerCommand = false;
        Ok(!cli.Enabled && app.StatusText == "Pengaturan disimpan.", "perintah docker langsung dimatikan");

        app.Config.FilePath = Path.Combine(app.Config.DataDir, "tidak-ada", "x.json");
        s.Notify = true;
        Ok(!s.Notify && !app.Config.Notify && app.StatusText.StartsWith("Pengaturan gagal disimpan."), "pilihan yang gagal disimpan kembali ke semula: " + app.StatusText);
        s.DockerTunnel = false;
        s.SaveAdvancedCommand.Execute(null);
        Ok(app.Config.DockerTunnel && app.StatusText.StartsWith("Pengaturan gagal disimpan."), "Lanjutan yang gagal disimpan tidak dipakai");
        app.Config.FilePath = path;

        var done = new TaskCompletionSource();
        var job = app.Run("Uji", _ => done.Task);
        s.Notify = true;
        Ok(!s.Notify && !AppConfig.Load(path).Notify, "selama pekerjaan berjalan pilihan tidak berubah");
        done.SetResult();
        await job;

        s.Cpus = "abc";
        s.DockerTunnel = false;
        Ok(app.Config.DockerTunnel && AppConfig.Load(path).DockerTunnel, "akses Docker menunggu Simpan");
        s.SaveAdvancedCommand.Execute(null);
        Ok(!app.Config.DockerTunnel && !AppConfig.Load(path).DockerTunnel, "akses Docker tersimpan, walaupun isian CPU sedang salah");
    }

    static string LinkArguments(string link)
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        return (string)shell.CreateShortcut(link).Arguments;
    }

    static void LoginChoices(AppState app, SettingsViewModel s, string link)
    {
        var path = app.Config.FilePath;
        s.OpenAtLogin = false;
        s.StartDocker = true;
        Ok(s.OpenAtLogin && s.StartDocker && AppConfig.Load(path).StartAtLogin && LinkArguments(link) == "--tray --login", "nyalakan Docker saat masuk Windows juga membuka aplikasinya: " + LinkArguments(link));
        s.OpenAtLogin = false;
        Ok(!s.StartDocker && !File.Exists(link), "aplikasi tidak dibuka saat masuk Windows: Docker juga tidak dinyalakan");
        s.OpenAtLogin = true;
        s.StartDocker = false;
        Ok(s.OpenAtLogin && !s.StartDocker && File.Exists(link) && !AppConfig.Load(path).StartAtLogin, "Docker saja yang dimatikan: aplikasinya tetap dibuka");
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        var old = shell.CreateShortcut(link);
        old.Arguments = "--tray"; // buatan versi sebelumnya
        old.Save();
        s.StartDocker = true;
        Ok(LinkArguments(link) == "--tray --login", "shortcut buatan versi lama diperbarui");
        s.StartDocker = false;
    }

    static async Task Memory(AppState app, SettingsViewModel s)
    {
        var c = app.Config;
        bool roomy = Desktop.MemoryMb - 6144 >= 6656;
        c.MemoryMb = 6144;
        await s.Load();
        Ok(s.MemoryGb == "6", "6144 MB tampil 6: " + s.MemoryGb);
        foreach (var language in new[] { Language.English, Language.Indonesian })
        {
            Lang.Use(language);
            foreach (var text in new[] { "6,5", "6.5", " 6,50 " })
            {
                c.MemoryMb = 4096;
                s.MemoryGb = text;
                s.SaveCapacityCommand.Execute(null);
                if (roomy)
                    Ok(c.MemoryMb == 6656 && AppConfig.Load(c.FilePath).MemoryMb == 6656, language + ": " + text + " GB menjadi " + c.MemoryMb + " MB");
            }
        }
        c.MemoryMb = 6000;
        c.DockerTunnel = false;
        await s.Load();
        Ok(s.MemoryGb == "5,86", "6000 MB tampil " + s.MemoryGb);
        Lang.Use(Language.English);
        Ok(s.MemoryGb == "5.86", "tanda desimal mengikuti bahasa: " + s.MemoryGb);
        Lang.Use(Language.Indonesian);
        s.DockerTunnel = true;
        s.Cpus = Environment.ProcessorCount.ToString();
        s.SaveCapacityCommand.Execute(null);
        Ok(c.Cpus == Environment.ProcessorCount && c.MemoryMb == 6000, "RAM yang tidak disentuh tetap 6000 MB: " + c.MemoryMb);
        Ok(!c.DockerTunnel, "Simpan di Kapasitas tidak menyimpan akses Docker");
        c.MemoryMb = 900000;
        await s.Load();
        s.Cpus = "1";
        s.SaveCapacityCommand.Execute(null);
        Ok(c.Cpus == 1 && c.MemoryMb == 900000, "RAM lama di luar batas tidak menghalangi penggantian CPU");
        c.MemoryMb = 2048;
        await s.Load();
        foreach (var text in new[] { "abc", "", "1", "-4", "9999", "6144", "1.000,5", "Infinity", "79228162514264337593543950335" })
        {
            s.MemoryGb = text;
            s.SaveCapacityCommand.Execute(null);
            Ok(c.MemoryMb == 2048 && app.StatusText.StartsWith("RAM harus 2 sampai ") && app.StatusText.EndsWith(" GB."), "RAM \"" + text + "\" ditolak: " + app.StatusText);
        }
        s.MemoryGb = "2";
        s.Cpus = "0";
        s.SaveCapacityCommand.Execute(null);
        Ok(c.Cpus == 1 && app.StatusText.StartsWith("Jumlah CPU harus"), "CPU 0 ditolak");
        var path = c.FilePath;
        c.FilePath = Path.Combine(c.DataDir, "tidak-ada", "x.json");
        s.Cpus = Environment.ProcessorCount.ToString();
        s.SaveCapacityCommand.Execute(null);
        Ok(c.Cpus == 1 && app.StatusText.StartsWith("Pengaturan gagal disimpan."), "Kapasitas yang gagal disimpan tidak dipakai");
        c.FilePath = path;
    }

    static void ServiceButtons(AppState app)
    {
        var page = new SystemViewModel(app, new ConsoleViewModel(app));
        bool all(bool on) => new[] { UnitCommand.Start, UnitCommand.Stop, UnitCommand.Restart }.All(x => page.RunUnitCommand.CanExecute(x) == on) && page.ShowLogCommand.CanExecute(null) == on;
        Ok(all(false) && page.ServiceTip == "Pilih layanan dulu." && page.ReloadCommand.CanExecute(null), "tombol layanan mati sampai satu layanan dipilih, dan menyebut alasannya");
        int told = 0;
        page.RunUnitCommand.CanExecuteChanged += (_, _) => told++;
        page.Selected = new ServiceRow { Name = "cron" };
        Ok(all(true) && told > 0 && page.ServiceTip == null, "satu layanan dipilih: tombolnya aktif");
        page.Selected = null;
        Ok(all(false), "pilihan hilang: tombolnya mati lagi");
    }
}
