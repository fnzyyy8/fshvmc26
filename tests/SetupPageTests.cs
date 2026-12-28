using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Halaman Siapkan dengan penyiapan tiruan. Tidak ada QEMU, unduhan, atau VM.</summary>
static partial class Tests
{
    /// <summary>Folder ini dianggap sudah punya VM, jadi aplikasi tidak membuka halaman Siapkan.</summary>
    static void FakeDisk(string qemuDir)
    {
        Directory.CreateDirectory(Path.Combine(qemuDir, "vm"));
        File.WriteAllText(Path.Combine(qemuDir, "vm", "ubuntu.qcow2"), "");
    }

    static AppConfig EmptyLaptop(string dir)
    {
        var c = AppConfig.Load(Path.Combine(dir, "data", "config.json"));
        c.Extras = true;
        c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
        c.QemuDir = Path.Combine(dir, "vm-baru");
        c.Projects.Clear();
        return c;
    }

    static async Task SetupPageSuite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-siapkan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            await SetupRows(EmptyLaptop(Path.Combine(dir, "a")));
            SetupUnfinished(EmptyLaptop(Path.Combine(dir, "b")));
            await SetupFrame(EmptyLaptop(Path.Combine(dir, "c")), dir);
            await TerminalBeforeSetup(EmptyLaptop(Path.Combine(dir, "d")));
            SetupMissingDisk(EmptyLaptop(Path.Combine(dir, "e")), dir);
        }
        finally { await DeleteSoon(dir); }
    }

    static async Task SetupRows(AppConfig c)
    {
        var ui = new FakeDialogs();
        var app = new AppState(c, ui);
        Func<IProgress<(SetupStep Step, string Text)>, CancellationToken, Task> work = null;
        var page = new SetupViewModel(app, (p, ct) => work(p, ct));
        string states() => string.Join(" ", page.Rows.Select(r => r.State));
        Ok(string.Join(" | ", page.Rows.Select(r => r.Title)) == "Memeriksa laptop | Mengunduh Ubuntu | Menyiapkan tempat kerja | Menyalakan untuk pertama kali | Memasang Docker | Mencoba Docker | Mengaktifkan perintah vmc", "tujuh langkah sesuai rancangan");
        Ok(page.State == SetupState.Fresh && page.RunText == "Siapkan" && page.RunCommand.CanExecute(null) && page.Problem == "" && page.MissingDisk == "", "sebelum mulai: tombol Siapkan");

        var now = new DateTime(2026, 1, 1, 8, 0, 0);
        page.Now = () => now;
        var seen = new List<string>();
        work = (p, ct) =>
        {
            Ok(page.State == SetupState.Running && app.IsBusy && app.SettingUp && app.Power == PowerPhase.Starting && !page.RunCommand.CanExecute(null), "berjalan: terkunci, dan perintah terminal tahu");
            p.Report((SetupStep.Check, VmControl.T.CheckingLaptop));
            p.Report((SetupStep.Check, "RAM laptop kecil."));
            Ok(page.Warning == "RAM laptop kecil." && page.Rows[0].State == RowState.Now, "peringatan tampil, penyiapan tetap berjalan: " + page.Warning);
            p.Report((SetupStep.Download, VmControl.T.DownloadedPart(37, 222, 600)));
            Ok(page.Rows[1].Note == "37%" && states() == "Done Now Waiting Waiting Waiting Waiting Waiting", "unduhan menampilkan persen: " + page.Rows[1].Note);
            p.Report((SetupStep.Disk, "x"));
            p.Report((SetupStep.Identity, "x"));
            Ok(states() == "Done Done Now Waiting Waiting Waiting Waiting" && page.Rows[1].Note == "", "disk dan kunci berbagi satu baris");
            p.Report((SetupStep.Boot, "x"));
            now = now.AddMinutes(4).AddSeconds(20);
            page.Tick();
            Ok(states() == "Done Done Done Now Waiting Waiting Waiting" && page.Rows[3].Note == "4 menit", "lamanya langkah tampil: " + page.Rows[3].Note);
            throw new Exception("Kabel dicabut.\nCoba lagi nanti.");
        };
        await page.RunCommand.ExecuteAsync(null);
        Ok(page.State == SetupState.Failed && states() == "Done Done Done Failed Waiting Waiting Waiting" && page.Problem == "Kabel dicabut.\nCoba lagi nanti." && page.RunText == "Coba lagi", "gagal: langkahnya ditandai, pesannya utuh");
        Ok(!app.SettingUp && app.Power == PowerPhase.None && app.JobLog.Text.Contains("RAM laptop kecil."), "rinciannya tercatat, penanda sibuk dilepas");
        Ok(ui.Notified.Count == 1, "gagal saat jendela tersembunyi: satu notifikasi");

        // Pesan yang menghentikan penyiapan juga dilaporkan lebih dulu di langkah pemeriksaan.
        work = (p, ct) => { p.Report((SetupStep.Check, VmControl.T.CheckingLaptop)); p.Report((SetupStep.Check, "Disk penuh.")); p.Report((SetupStep.Check, "RAM kecil.")); throw new Exception("Disk penuh."); };
        await page.RunCommand.ExecuteAsync(null);
        Ok(page.Problem == "Disk penuh." && page.Warning == "RAM kecil.", "penyebab gagal tidak ditulis dua kali: " + page.Warning);

        work = async (p, ct) => { p.Report((SetupStep.Install, "x")); app.CancelCommand.Execute(null); await Task.Delay(1000, ct); };
        await page.RunCommand.ExecuteAsync(null);
        Ok(page.State == SetupState.Unfinished && states() == "Done Done Done Done Paused Waiting Waiting" && page.RunText == "Lanjutkan" && page.Problem == "" && page.Warning == "", "dibatalkan: belum selesai, bisa dilanjutkan");

        ui.Notified.Clear();
        IProgress<(SetupStep, string)> late = null;
        work = (p, ct) => { late = p; p.Report((SetupStep.Command, "x")); return Task.CompletedTask; };
        bool finished = false;
        page.Finished += () => finished = true;
        await page.RunCommand.ExecuteAsync(null);
        late.Report((SetupStep.Boot, "terlambat"));
        Ok(page.State == SetupState.Done && page.Rows.All(r => r.State == RowState.Done) && ui.Notified.Single().Contains("Docker siap dipakai"), "selesai: semua langkah tercentang, notifikasi terkirim");
        page.CopyStartCommand.Execute(null);
        Ok(ui.Copied == "vmc docker compose up -d", "Salin menyalin perintahnya");
        page.FinishCommand.Execute(null);
        Ok(finished, "Selesai menutup halaman");
        ui.Notified.Clear();
        app.WindowVisible = true;
        await page.RunCommand.ExecuteAsync(null);
        Ok(ui.Notified.Count == 0, "jendela terbuka: tanpa notifikasi");
        app.Shutdown();
    }

    static void SetupUnfinished(AppConfig c)
    {
        var app = new AppState(c, new FakeDialogs());
        SetupViewModel open() => new SetupViewModel(app, (_, _) => Task.CompletedTask);
        var cache = Path.Combine(c.DataDir, "cache");
        Directory.CreateDirectory(cache);
        File.WriteAllText(Path.Combine(cache, "ubuntu.img.abcd.sebagian"), "x");
        var page = open();
        Ok(page.State == SetupState.Unfinished && page.Rows[0].State == RowState.Done && page.Rows[1].State == RowState.Paused, "aplikasi ditutup di tengah unduhan: dilanjutkan");
        FakeDisk(c.QemuDir);
        File.WriteAllText(app.Qemu.SetupMarker, "");
        File.Delete(app.Qemu.Disk);
        page = open();
        Ok(page.State == SetupState.Unfinished && page.Rows[2].State == RowState.Paused, "aplikasi ditutup saat disk dibuat: dilanjutkan");
        FakeDisk(c.QemuDir);
        page = open();
        Ok(page.State == SetupState.Unfinished && page.RunText == "Lanjutkan" && string.Join(" ", page.Rows.Select(r => r.State)) == "Done Done Done Paused Waiting Waiting Waiting", "aplikasi ditutup setelah disk dibuat: dilanjutkan");
        Lang.Use(Language.English);
        app.RaiseRefreshed();
        Ok(page.RunText == "Continue" && page.Rows[0].Title == "Checking the laptop", "langkah dan tombol berganti bahasa: " + page.RunText + ", " + page.Rows[0].Title);
        Lang.Use(Language.Indonesian);
        app.Shutdown();
    }

    static async Task SetupFrame(AppConfig c, string dir)
    {
        var ui = new FakeDialogs();
        var app = new AppState(c, ui);
        var main = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
        app.ShowStatus(new VmStatus());
        Ok(main.SetupMode && main.Setup != null && main.SelectedPage == Page.Setup, "laptop kosong membuka Siapkan");
        Ok(main.Head.Title == "Docker belum disiapkan" && !main.HasHeadAction && !main.StartCommand.CanExecute(null) && !main.StopCommand.CanExecute(null) && !main.RestartCommand.CanExecute(null), "tidak ada yang bisa menyalakan VM di luar Siapkan: " + main.Head.Title);
        Ok(main.Setup.Settings == main.Settings, "pilihan bahasa memakai Setelan");
        main.Setup.Work = (p, ct) =>
        {
            Ok(main.Head.Title == "Docker sedang disiapkan" && !main.ShowBar, "judul mengikuti penyiapan: " + main.Head.Title);
            FakeDisk(c.QemuDir);
            c.Extras = false; // seperti SetupService
            return Task.CompletedTask;
        };
        bool told = false;
        main.Vm.PropertyChanged += (s, e) => told |= e.PropertyName == nameof(VmViewModel.HasExtras) && !main.Vm.HasExtras;
        await main.Setup.RunCommand.ExecuteAsync(null);
        app.ShowStatus(new VmStatus());
        Ok(main.SetupMode && main.Setup.State == SetupState.Done && main.SelectedPage == Page.Setup && main.ShowBar, "selesai: halamannya tetap sampai Selesai ditekan");
        Ok(told, "tombol layanan yang tidak ada langsung hilang");
        app.ShowStatus(S());
        Ok(main.Head.State == DockerState.Ready, "judulnya sudah status Docker yang biasa");
        Ok(main.Setup.StartDocker && !main.Settings.OpenAtLogin && !File.Exists(Path.Combine(dir, "uji.lnk")), "pilihan menyalakan Docker tercentang, tetapi belum dipasang sebelum Selesai");
        main.Setup.FinishCommand.Execute(null);
        Ok(main.Settings.StartDocker && LinkArguments(Path.Combine(dir, "uji.lnk")) == "--tray --login", "Selesai memasang pilihannya");
        Ok(!main.SetupMode && main.Setup == null && main.SelectedPage == Page.Projects && main.StopCommand.CanExecute(null), "Selesai membuka Proyek tanpa membuka ulang aplikasi");
        var again = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
        Ok(again.Setup == null && !again.SetupMode && again.SelectedPage == Page.Projects, "VM sudah ada: halaman Siapkan tidak pernah dibuat");
        app.Shutdown();
    }

    static async Task TerminalBeforeSetup(AppConfig c)
    {
        var app = new AppState(c, new FakeDialogs());
        async Task<string> ask()
        {
            var said = new List<string>();
            try
            {
                await app.EnsureVm(said.Add, default).WaitAsync(TimeSpan.FromSeconds(5));
            }
            catch (Exception e) { return string.Concat(said) + e.Message; }
            return "tidak ditolak";
        }
        var text = await ask();
        Ok(text == "Docker belum disiapkan. Buka VM Control, lalu tekan Siapkan." && !app.IsBusy && app.Activity.Text == "", "perintah docker sebelum disiapkan ditolak, QEMU tidak dijalankan: " + text);
        app.SettingUp = true;
        text = await ask();
        Ok(text == "Docker sedang disiapkan. Tunggu sampai selesai, lalu ulangi perintahnya.", "perintah docker selama penyiapan: " + text);
        app.SettingUp = false;
        app.Shutdown();
    }

    static void SetupMissingDisk(AppConfig c, string dir)
    {
        c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", AutoSync = false });
        var app = new AppState(c, new FakeDialogs());
        var main = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
        Ok(main.Setup.State == SetupState.Fresh && main.Setup.MissingDisk.Contains(c.QemuDir) && main.Setup.MissingDisk.Contains("dipindah"), "disk lama hilang: lokasinya disebut: " + main.Setup.MissingDisk);
        FakeDisk(c.QemuDir);
        app.ShowStatus(new VmStatus());
        Ok(!main.SetupMode && main.SelectedPage == Page.Projects, "folder VM dikembalikan: aplikasi kembali biasa, tanpa VM baru");
        app.Shutdown();
    }
}
