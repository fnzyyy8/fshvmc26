using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;
using VmControl;

/// <summary>Halaman Proyek: tombol sesuai keadaan, menu, port, dan daftar kosong.</summary>
static partial class Tests
{
    static async Task ProjectPage()
    {
        Ok(ProjectButtons.For(false, 4, 0, 0) == new ProjectButtons(MainAction.TurnOnAndRun, false, false, false), "tombol: Docker mati");
        Ok(ProjectButtons.For(true, 0, 0, 0) == new ProjectButtons(MainAction.Run, false, false, false), "tombol: belum dibuat");
        Ok(ProjectButtons.For(true, 4, 0, 0) == new ProjectButtons(MainAction.Run, false, false, false), "tombol: berhenti");
        Ok(ProjectButtons.For(true, 4, 3, 1) == new ProjectButtons(MainAction.Run, true, true, true), "tombol: sebagian berjalan");
        Ok(ProjectButtons.For(true, 4, 3, 0) == new ProjectButtons(MainAction.Run, false, true, true), "tombol: sebagian berjalan tanpa alamat web");
        Ok(ProjectButtons.For(true, 4, 4, 2) == new ProjectButtons(MainAction.Open, false, true, true), "tombol: berjalan dengan alamat web");
        Ok(ProjectButtons.For(true, 2, 2, 0) == new ProjectButtons(MainAction.None, false, true, true), "tombol: berjalan tanpa alamat web");

        Ok(ProjectButtons.For(true, 0, 0, 1) == new ProjectButtons(MainAction.Open, false, false, false), "tombol: berjalan langsung di VM, tanpa container");
        Ok(ProjectButtons.For(true, 2, 0, 1) == new ProjectButtons(MainAction.Run, true, false, false), "tombol: berjalan langsung di VM, container mati");

        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-proyek-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var c = AppConfig.Load(Path.Combine(dir, "config.json"));
            c.SshPort = 1; // tidak pernah menyentuh VM sungguhan
            c.QemuDir = dir;
            c.Projects.Clear();
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", AutoSync = false, AutoStart = true, Url = "http://127.0.0.1:8000" });
            c.Projects.Add(new ProjectConfig { Name = "Blog", WindowsDir = dir, VmDir = "/home/dev/blog", AutoSync = false });
            var app = new AppState(c, new FakeDialogs());
            var page = new ProjectsViewModel(app, ReadOnlyCli(app));
            ButtonStates(app, page);
            PortProblems(app, page);
            await DirectApp(app, page);
            await TurnOnAndRun(app, page);
            FirstProject(dir);
            app.Shutdown();
        }
        finally { await DeleteSoon(dir); }
    }

    /// <summary>Aplikasi tanpa container tetap punya tombol browser.</summary>
    static async Task DirectApp(AppState app, ProjectsViewModel page)
    {
        using var site = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n"));
        var s = S();
        s.Apps.Add((new PublishedPort("127.0.0.1", 5173, 5173), "/home/dev/blog/web"));
        app.ShowPorts(new List<PortState> { new PortState(5173, true, null, site.Port) });
        app.ShowStatus(s);
        await app.Web.Update(s.Containers, new Dictionary<int, int> { [5173] = site.Port }, s.Apps);
        page.SelectKey("p:Blog");
        app.RaiseRefreshed();
        Ok(page.OpenLinks.Count == 1 && page.OpenLinks[0].Url == "http://localhost:" + site.Port + "/" && page.Buttons.Main == MainAction.Open && page.Health == Health.Ok && page.Subtitle == "Berjalan langsung di VM.", "aplikasi langsung di VM: tombol Buka memakai port Windows: " + page.Subtitle);
        Ok(page.Rows.Single(r => r.Key == "p:Blog").Links.Count == 1 && page.Rows.Single(r => r.Key == "p:Toko").Links.Count == 0, "tombol alamat di daftar hanya di proyek pemiliknya");
        app.ShowPorts(new List<PortState>());
        app.ShowStatus(S());
        await app.Web.Update([], new Dictionary<int, int>());
        app.Config.Projects.Single(p => p.Name == "Blog").PortMap = new();
        page.SelectKey("p:Toko");
    }

    /// <summary>Perintah docker yang tidak pernah aktif dan tidak bisa diaktifkan: PATH pengguna hanya dibaca.</summary>
    static CliInstaller ReadOnlyCli(AppState app) => new CliInstaller(Path.Combine(app.Config.DataDir, "bin-uji"), Registry.CurrentUser.OpenSubKey("Environment"), () => null);

    static void PortProblems(AppState app, ProjectsViewModel page)
    {
        var s = S(Publishing("toko", "web", (8000, 80)), Publishing("toko", "db", (3307, 3306)), Publishing("toko", "cache", (6379, 6379)), Publishing("blog", "blog-web", (8100, 80)));
        PortState bad(int port) => new PortState(port, false, "Port " + port + " sudah dipakai mysqld.");
        page.SelectKey("p:Toko");
        app.ShowPorts(new List<PortState> { new PortState(8000, true, null), new PortState(3307, true, null), new PortState(6379, true, null) });
        app.ShowStatus(s);
        Ok(page.PortSummary == "" && !page.HasPortDetails, "tanpa masalah port: tidak ada ringkasan");
        Ok(string.Join(" ", page.ShownPorts.Select(x => x.Text)) == "localhost:3307 localhost:6379" && page.ShownPorts.All(x => x.Url == null), "port yang bukan alamat web tetap tampil sebagai teks");
        app.ShowPorts(new List<PortState> { bad(3307) });
        app.RaiseRefreshed();
        Ok(page.PortSummary == "Port 3307 sudah dipakai mysqld." && !page.HasPortDetails, "satu masalah: langsung kalimatnya");
        Ok(page.ShownPorts.Single().Text == "localhost:6379", "port yang bermasalah tidak ditulis dua kali");
        app.ShowPorts(new List<PortState> { bad(3307), bad(6379) });
        app.RaiseRefreshed();
        Ok(page.PortSummary == "2 port tidak bisa dibuka" && page.HasPortDetails && !page.ShowPortProblems, "dua masalah: diringkas, rinciannya tertutup");
        page.TogglePortProblemsCommand.Execute(null);
        app.RaiseRefreshed();
        Ok(page.ShowPortProblems && page.PortProblems.Count == 2 && page.PortProblems[1].Contains("6379"), "Lihat membuka rinciannya, dan tetap terbuka saat status diperbarui");
        page.SelectKey("p:Blog");
        page.SelectKey("p:Toko");
        Ok(!page.ShowPortProblems, "memilih proyek lain menutup rinciannya");
        page.TogglePortProblemsCommand.Execute(null);
        app.ShowPorts(new List<PortState> { bad(3307) });
        app.RaiseRefreshed();
        Ok(!page.ShowPortProblems && page.PortSummary.Contains("3307"), "sisa satu masalah: kembali ke kalimatnya");
        app.ShowPorts(new List<PortState>());
        app.ShowStatus(new VmStatus());
        Ok(page.PortSummary == "", "Docker mati: tanpa ringkasan port");
    }

    static void FirstProject(string dir)
    {
        var name = @"Software\VMControlTes-" + Guid.NewGuid().ToString("N");
        using var key = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            var c = AppConfig.Load(Path.Combine(dir, "kosong", "config.json"));
            c.SshPort = 1;
            c.QemuDir = dir;
            c.Projects.Clear();
            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            Stream exe = null;
            var cli = new CliInstaller(Path.Combine(dir, "bin"), key, () => exe);
            var page = new ProjectsViewModel(app, cli);
            app.ShowStatus(new VmStatus());
            Ok(page.NoProjectsYet && page.DockerCommandOff && !page.ShowStartLine, "belum ada proyek dan perintah docker belum aktif: tombol untuk mengaktifkannya");
            page.EnableDockerCommand.Execute(null);
            Ok(!cli.Enabled && page.DockerCommandOff && app.StatusText.StartsWith("Perintah vmc gagal dipasang."), "gagal mengaktifkan: tombolnya tetap ada, sebabnya disebut: " + app.StatusText);
            exe = new MemoryStream(new byte[] { 1 });
            page.EnableDockerCommand.Execute(null);
            Ok(cli.Enabled && !page.DockerCommandOff && page.ShowStartLine, "Aktifkan perintah docker: isinya berganti menjadi perintahnya");
            Ok(app.StatusText.Contains("terminal baru") || app.StatusText.Contains("docker lain"), "langkah berikutnya disebut: " + app.StatusText);
            cli.Enabled = false; // seperti dimatikan lewat Setelan
            page.Select(true);
            Ok(page.DockerCommandOff, "membuka lagi halaman Proyek langsung mengikuti Setelan");
            exe = new MemoryStream(new byte[] { 1 });
            cli.Enabled = true;
            page.Select(true);
            page.CopyStartCommand.Execute(null);
            Ok(ui.Copied == "vmc init" && page.StartLine == ui.Copied, "Salin menyalin perintahnya: " + app.StatusText);
            page.Search = "x";
            Ok(!page.NoProjectsYet && page.EmptyText.Contains("\"x\""), "pencarian tanpa hasil: " + page.EmptyText);
            page.Search = "";
            Ok(page.NoProjectsYet && page.EmptyText == "", "pencarian dikosongkan: bantuannya kembali");
            app.ShowStatus(S(In("lain", "portainer", "running")));
            Ok(!page.NoProjectsYet && page.Rows.Count > 0, "ada container tanpa proyek: daftarnya tampil biasa");
            app.Shutdown();
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name, false); }
    }

    static void ButtonStates(AppState app, ProjectsViewModel page)
    {
        page.SelectKey("p:Toko");
        Ok(!page.RunMainCommand.CanExecute(null), "tombol utama terkunci sebelum status Docker terbaca");
        app.ShowStatus(new VmStatus());
        Ok(page.MainText == "Nyalakan Docker dan jalankan" && page.RunMainCommand.CanExecute(null), "Docker mati: " + page.MainText);
        Ok(page.ReadyTip == "Docker belum siap." && page.TerminalTip == "Docker belum siap.", "tombol redup menyebut alasannya: " + page.ReadyTip);
        app.ShowStatus(S());
        Ok(page.MainText == "Jalankan" && page.ReadyTip == null && page.DownTip == "Belum ada container.", "belum dibuat: " + page.MainText + ", " + page.DownTip);
        app.ShowStatus(S(In("toko", "web", "running"), In("toko", "db", "running")));
        Ok(page.Buttons.Main == MainAction.Open && page.MainText == "Buka localhost:8000" && page.OpenLinks.Single().Url == "http://127.0.0.1:8000/" && page.DownTip == null, "berjalan dengan satu alamat: " + page.MainText);
        Ok(page.ShowMain && !page.ShowOpen && !page.ShowOpenMenu, "satu alamat: tombol Buka saja, tanpa pilihan");
        app.Config.Projects[0].Ports = "8001";
        app.ShowStatus(app.Status);
        Ok(page.OpenLinks.Count == 2 && !page.ShowMain && page.ShowOpenMenu, "dua alamat: Buka dengan pilihan");
        app.Config.Projects[0].Ports = "";
        app.ShowStatus(S(In("toko", "web", "running"), In("toko", "db", "exited")));
        Ok(page.MainText == "Jalankan" && page.ShowMain && page.ShowOpen && page.OpenText == "Buka localhost:8000", "sebagian berjalan: Jalankan dan Buka");
        page.SelectKey("p:Blog");
        Ok(page.Buttons.Main == MainAction.Run && page.OpenLinks.Count == 0, "tombol mengikuti proyek yang dipilih");
        page.SelectKey("c:web");
        Ok(page.ShowStop && !page.ShowStart && !page.ShowMain, "container berjalan: Stop tanpa Start");
        page.SelectKey("c:db");
        Ok(!page.ShowStop && page.ShowStart, "container berhenti: Start tanpa Stop");
        page.SelectKey("p:Toko");
        Lang.Use(Language.English);
        Ok(page.MainText == "Run" && page.OpenText == "Open localhost:8000", "tombol berganti bahasa: " + page.MainText + ", " + page.OpenText);
        Lang.Use(Language.Indonesian);
    }

    static async Task TurnOnAndRun(AppState app, ProjectsViewModel page)
    {
        var calls = new List<string>();
        page.EnsureVm = (info, ct) =>
        {
            calls.Add("nyalakan " + (app.IsIdle ? "saat senggang" : "saat sibuk"));
            app.ShowStatus(S());
            return Task.CompletedTask;
        };
        page.Up = (p, command, ct) => { calls.Add(command + " " + p.Name); return Task.CompletedTask; };
        app.ShowStatus(new VmStatus());
        await page.RunMainCommand.ExecuteAsync(null);
        Ok(string.Join(", ", calls) == "nyalakan saat senggang, Up Toko" && app.Failure == "", "menyalakan Docker sekali, lalu hanya menjalankan proyek ini: " + string.Join(", ", calls));

        calls.Clear();
        page.EnsureVm = (info, ct) => throw new InvalidOperationException("Docker tidak menjawab.");
        app.ShowStatus(new VmStatus());
        await page.RunMainCommand.ExecuteAsync(null);
        Ok(calls.Count == 0 && app.Failure.Contains("Docker tidak menjawab."), "gagal menyalakan: proyek tidak dijalankan, pesannya tampil: " + app.Failure);

        page.EnsureVm = async (info, ct) => { await app.Run("Uji", x => throw new Exception("disk penuh")); throw new InvalidOperationException(app.StatusDetail); };
        app.ShowStatus(new VmStatus());
        await page.RunMainCommand.ExecuteAsync(null);
        Ok(calls.Count == 0 && app.Failure.Contains("disk penuh"), "pesan dari pekerjaannya sendiri tidak ditimpa: " + app.Failure);

        page.EnsureVm = async (info, ct) => { await app.Run("Uji", async x => { app.CancelCommand.Execute(null); await Task.Delay(1000, x); }); throw new InvalidOperationException(app.StatusDetail); };
        app.ShowStatus(new VmStatus());
        await page.RunMainCommand.ExecuteAsync(null);
        Ok(calls.Count == 0 && app.Failure == "", "dibatalkan saat menyalakan: bukan kegagalan, proyek tidak dijalankan");

        page.EnsureVm = (info, ct) => { app.Config.Projects.RemoveAt(0); return Task.CompletedTask; };
        app.ShowStatus(new VmStatus());
        await page.RunMainCommand.ExecuteAsync(null);
        Ok(calls.Count == 0, "proyek yang dilepas selama menunggu tidak dijalankan");
    }
}
