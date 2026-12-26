using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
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
            var page = new ProjectsViewModel(app);
            ButtonStates(app, page);
            await TurnOnAndRun(app, page);
            app.Shutdown();
        }
        finally { await DeleteSoon(dir); }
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
