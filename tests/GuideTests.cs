using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VmControl;
using Page = VmControl.Page;

/// <summary>Halaman Panduan dan tautan yang membukanya. Tanpa VM.</summary>
static partial class Tests
{
    static async Task GuideSuite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-panduan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            GuideContent(dir);
            GuideLinks(dir);
            await GuideDuringSetup(Path.Combine(dir, "kosong"));
        }
        finally
        {
            Lang.Use(Language.Indonesian);
            await DeleteSoon(dir);
        }
    }

    static AppConfig QuietConfig(string dir)
    {
        var c = AppConfig.Load(Path.Combine(dir, "config.json"));
        c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
        c.QemuDir = dir;
        FakeDisk(dir);
        c.Projects.Clear();
        c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", AutoSync = false });
        return c;
    }

    static void GuideContent(string dir)
    {
        var ui = new FakeDialogs();
        var app = new AppState(QuietConfig(dir), ui);
        var guide = new GuideViewModel(app);
        Ok(string.Join(" ", guide.Sections.Select(s => s.Key)) == "mulai harian github berbeda masalah" && guide.Selected == guide.Sections[0], "lima bagian, dan Mulai terbuka lebih dulu");
        List<string> commands() => guide.Sections.SelectMany(s => s.Blocks.Where(b => b.Command != null).Select(b => s.Key + ": " + b.Command)).ToList();
        bool filled() => guide.Sections.All(s => s.Title.Length > 0 && s.Blocks.Count(b => b.Text != null) >= 2 && s.Blocks.All(b => b.Text == null != (b.Command == null) && (b.Text ?? b.Command).Trim().Length > 0));
        var indonesian = commands();
        var words = guide.Sections.SelectMany(s => s.Blocks).Select(b => b.Text).Where(t => t != null).ToList();
        Ok(filled(), "Indonesia: tiap bagian terisi");
        foreach (var wanted in new[] { "mulai: vmc init", "mulai: vmc docker compose up -d", "harian: vmc docker compose logs -f", "harian: vmc docker compose stop", "harian: vmc bash", "github: vmc docker compose up -d --build", "github: vmc php artisan migrate", "github: *.sh text eol=lf", "masalah: vmc docker system df" })
            Ok(indonesian.Contains(wanted), "perintah ada di Panduan: " + wanted);
        guide.Open("berbeda");
        var before = guide.Sections;
        app.RaiseRefreshed();
        Ok(ReferenceEquals(before, guide.Sections), "status baru tidak menyusun ulang Panduan yang sedang dibaca");
        Lang.Use(Language.English);
        var english = guide.Sections.SelectMany(s => s.Blocks).Select(b => b.Text).Where(t => t != null).ToList();
        Ok(filled() && english.Count == words.Count && !english.Intersect(words).Any(), "Inggris: tiap bagian terisi, tidak ada kalimat Indonesia yang tertinggal " + string.Join(", ", english.Intersect(words)));
        Ok(commands().SequenceEqual(indonesian), "perintahnya sama persis di kedua bahasa");
        Ok(guide.Selected.Key == "berbeda" && guide.Sections.Contains(guide.Selected), "ganti bahasa mempertahankan bagian yang dipilih");
        Lang.Use(Language.Indonesian);
        guide.CopyCommand.Execute("docker compose up -d");
        Ok(ui.Copied == "docker compose up -d" && app.StatusText == "Perintah disalin.", "Salin menyalin perintahnya saja");
        app.Shutdown();
    }

    static void GuideLinks(string dir)
    {
        var app = new AppState(QuietConfig(dir), new FakeDialogs());
        var main = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
        app.ShowStatus(S(In("toko", "toko-web", "running")));
        Ok(!main.ShowLearn, "Docker siap: tidak ada tautan Pelajari di atas");
        app.ShowStatus(new VmStatus { VmRunning = true, SshOk = true });
        Ok(main.ShowLearn && main.Head.State == DockerState.DockerDown, "Docker bermasalah: Pelajari tampil");
        app.ShowStatus(new VmStatus { VmRunning = true, Panic = true });
        Ok(main.ShowLearn, "Docker berhenti mendadak: Pelajari tampil");
        main.LearnCommand.Execute(null);
        Ok(main.SelectedPage == Page.Guide && main.Guide.Selected.Key == "masalah" && !main.AdvancedOpen, "Pelajari di atas membuka Masalah umum");
        main.SelectedPage = Page.Projects;
        main.Guide.Open("mulai");
        main.Projects.LearnCommand.Execute(null);
        Ok(main.SelectedPage == Page.Guide && main.Guide.Selected.Key == "masalah", "Pelajari di pesan port membuka Masalah umum");
        app.Shutdown();
    }

    static async Task GuideDuringSetup(string dir)
    {
        var c = EmptyLaptop(dir);
        c.SshPort = 1;
        var app = new AppState(c, new FakeDialogs());
        var main = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
        app.ShowStatus(new VmStatus());
        var end = new TaskCompletionSource();
        main.Setup.Work = async (p, ct) =>
        {
            await end.Task;
            FakeDisk(c.QemuDir);
        };
        var job = main.Setup.RunCommand.ExecuteAsync(null);
        Ok(!main.ShowBar, "halaman Siapkan menampilkan kemajuannya sendiri");
        main.SelectedPage = Page.Guide;
        Ok(main.SetupMode && main.Guide.IsSelected && main.ShowBar, "Panduan bisa dibaca selama penyiapan, dan kemajuannya tetap terlihat di bawah");
        end.SetResult();
        await job;
        Ok(main.SelectedPage == Page.Guide, "penyiapan yang selesai tidak menutup Panduan yang sedang dibaca");
        main.SelectedPage = Page.Setup;
        main.Guide.Open("berbeda");
        main.Setup.OpenGuideCommand.Execute(null);
        Ok(main.SelectedPage == Page.Guide && main.Guide.Selected.Key == "mulai" && main.SetupMode, "Buka Panduan membuka Mulai bekerja, dan Siapkan masih bisa dibuka");
        main.SelectedPage = Page.Setup;
        main.Setup.FinishCommand.Execute(null);
        Ok(main.SelectedPage == Page.Projects, "Selesai tetap membuka Proyek");
        app.Shutdown();

        var missing = EmptyLaptop(dir + "-2");
        missing.SshPort = 1;
        var waiting = new AppState(missing, new FakeDialogs());
        var late = new MainViewModel(waiting, new Autostart(Path.Combine(dir, "uji.lnk")));
        late.SelectedPage = Page.Guide;
        FakeDisk(missing.QemuDir);
        waiting.ShowStatus(new VmStatus());
        Ok(!late.SetupMode && late.SelectedPage == Page.Guide, "folder VM dikembalikan saat Panduan dibaca: tetap di Panduan");
        waiting.Shutdown();
    }
}
