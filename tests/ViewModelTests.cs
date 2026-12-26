using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Logika halaman, diuji tanpa jendela dan tanpa VM.</summary>
static partial class Tests
{
    class FakeDialogs : IDialogs
    {
        public bool Answer; public string Folder, Copied; public List<string> Asked = new List<string>(), Notified = new List<string>();
        /// <summary>"ya | tidak", ditambah "bahaya".</summary>
        public readonly List<string> Buttons = new List<string>();
        public bool Ask(string q, string yes, string no = null, bool danger = false)
        {
            Buttons.Add(yes + " | " + (no ?? VmControl.T.Cancel) + (danger ? " | bahaya" : ""));
            Asked.Add(q);
            return Answer;
        }
        public void Notify(string m, bool good = false) => Notified.Add(m);
        public string PickFolder(string start) => Folder;
        public bool EditProject(ProjectEditViewModel p) => false;
        public int[] Picks; public string[] Offered;
        public int[] PickMany(string title, string[] items)
        {
            Offered = items;
            return Picks;
        }
        public bool Copy(string t)
        {
            Copied = t;
            return true;
        }
    }

    /// <summary>Model, service, dan ViewModel tidak boleh bergantung pada tampilan.</summary>
    static void Layers([System.Runtime.CompilerServices.CallerFilePath] string here = null)
    {
        var src = Path.Combine(Path.GetDirectoryName(here), "..", "src");
        var files = new[] { "Models", "Services", "ViewModels", "Texts" }.SelectMany(d => Directory.GetFiles(Path.Combine(src, d), "*.cs")).ToList();
        var bad = files.Where(f => File.ReadAllText(f).Contains("System.Windows")).Select(Path.GetFileName);
        Ok(files.Count > 20 && !bad.Any(), "Models, Services, dan ViewModels bebas dari kode tampilan " + string.Join(", ", bad));
    }

    static async Task ViewModels()
    {
        Layers();
        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-tes-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "config.json");
            // Port yang tidak dipakai siapa pun, supaya tes ini tidak pernah menyentuh VM sungguhan.
            var c = AppConfig.Load(path);
            c.SshPort = 1;
            c.QemuDir = dir;
            FakeDisk(dir);
            c.Projects.Clear();
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", Url = "http://127.0.0.1:8000", AutoSync = false });
            c.Projects.Add(new ProjectConfig { Name = "Blog", WindowsDir = dir, VmDir = "/home/dev/blog", Url = "http://127.0.0.1:9000", AutoSync = false });
            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            Settings(app, path, dir);
            Edit(c, ui);
            Projects(app, ui);
            Log(app, ui);
            await PortView(app);
            await TwoWayView(app, ui, dir);
            await Jobs(app);
            SwitchLive(app);
            await PickLanguage(app, path);
            app.Shutdown();
        }
        finally { Directory.Delete(dir, true); }
    }

    static void Settings(AppState app, string path, string dir)
    {
        var regName = @"Software\VMControlTes-" + Guid.NewGuid().ToString("N");
        using var reg = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(regName);
        Stream exe = null;
        var cli = new CliInstaller(Path.Combine(dir, "bin"), reg, () => exe);
        var s = new SettingsViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")), cli) { Cpus = "0", Memory = "4096" };
        Ok(Desktop.MemoryMb > 1024, "RAM Windows terbaca: " + Desktop.MemoryMb + " MB");
        s.SaveCommand.Execute(null);
        Ok(app.StatusText.StartsWith("Jumlah CPU harus"), "setelan: CPU 0 ditolak");
        s.Cpus = "1";
        s.Memory = "abc";
        s.SaveCommand.Execute(null);
        Ok(app.StatusText.StartsWith("RAM harus"), "setelan: RAM bukan angka ditolak");
        s.Memory = "2048";
        s.Notify = true;
        s.SaveCommand.Execute(null);
        Ok(app.StatusText == "Pengaturan disimpan." && AppConfig.Load(path).MemoryMb == 2048, "setelan: tersimpan ke file");
        s.DockerCommand = true;
        s.SaveCommand.Execute(null);
        Ok(!s.DockerCommand && !cli.Enabled && app.StatusText.StartsWith("Perintah docker gagal dipasang."), "setelan: aplikasi tanpa docker.exe dijelaskan");
        exe = new MemoryStream(new byte[] { 1 });
        s.DockerCommand = true;
        s.SaveCommand.Execute(null);
        Ok(cli.Enabled && app.StatusText.Contains("Buka terminal baru"), "setelan: perintah docker diaktifkan");
        Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(regName);
        s.CreateSnapshotCommand.Execute(null);
        Ok(app.StatusText == "Isi nama snapshot dulu.", "setelan: snapshot tanpa nama ditolak");
    }

    static void Edit(AppConfig c, FakeDialogs ui)
    {
        Func<Action<ProjectEditViewModel>, ProjectEditViewModel> save = set =>
        {
            var e = new ProjectEditViewModel(c, null, ui) { Name = "Baru", WindowsDir = c.Projects[0].WindowsDir, VmDir = "/home/dev/baru" };
            set(e);
            e.SaveCommand.Execute(null);
            return e;
        };
        Ok(save(e => { }).Result.NewVmDir, "proyek baru diterima, folder VM-nya diperiksa sebelum salinan pertama");
        Ok(save(e => e.Name = "tOkO").Error == "Nama proyek sudah dipakai.", "nama proyek ganda ditolak");
        Ok(save(e => e.VmDir = "/home/dev/toko/api").Error == "Folder VM bertumpuk dengan proyek lain.", "folder VM bertumpuk ditolak");
        Ok(save(e => e.VmDir = "/etc").Result == null, "folder VM berbahaya ditolak");
        var own = new ProjectEditViewModel(c, c.Projects[0], ui) { Url = "http://127.0.0.1:8001" };
        own.SaveCommand.Execute(null);
        Ok(own.Result != null && own.Result.Url.EndsWith("8001") && c.Projects[0].Url.EndsWith("8000"), "ubah proyek: nama sendiri boleh, aslinya belum berubah");
        Ok(!own.Result.NewVmDir, "proyek lama tidak diperiksa ulang");
        own.VmDir = "/home/dev/toko-lain";
        own.SaveCommand.Execute(null);
        Ok(own.Result.NewVmDir, "folder VM yang diganti diperiksa lagi");
        own.TwoWay = true;
        own.SaveCommand.Execute(null);
        Ok(own.Result.TwoWay && !new ProjectConfig().TwoWay, "sinkronisasi dua arah hanya menyala jika dipilih");
        ui.Folder = @"C:\Kode\Toko Saya";
        var b = new ProjectEditViewModel(c, null, ui);
        b.BrowseCommand.Execute(null);
        Ok(b.Name == "Toko Saya" && b.VmDir == "/home/dev/toko-saya", "pilih folder mengisi nama dan folder VM");
    }

    static async Task PickLanguage(AppState app, string path)
    {
        using var reg = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\VMControlTes-bahasa");
        try
        {
            var projects = new ProjectsViewModel(app, ReadOnlyCli(app));
            var settings = new SettingsViewModel(app, new Autostart(Path.Combine(app.Config.DataDir, "uji.lnk")), new CliInstaller(Path.Combine(app.Config.DataDir, "bin2"), reg, () => null));
            projects.SelectKey("p:Blog");
            projects.SelectedTab = ProjectsViewModel.InfoTab;
            projects.Log.Clear(() => VmControl.T.VmNotReady);
            foreach (var line in new[] { "satu", "dua" })
                projects.Log.Receive(projects.Log.Generation, line);
            projects.Log.Flush();
            LanguageChoice pick(string name) => settings.Languages.Single(x => x.Name == name);
            Ok(settings.Languages.Select(x => x.Name).SequenceEqual(new[] { "Indonesia", "English" }) && settings.Language == pick("Indonesia"), "nama bahasa ditulis dalam bahasanya sendiri");

            settings.Language = pick("English");
            Ok(AppConfig.Load(path).Language == "en" && Lang.Current == Language.English && settings.Language == pick("English"), "bahasa langsung tersimpan dan dipakai");
            Ok(projects.SelectedKey == "p:Blog" && projects.SelectedTab == ProjectsViewModel.InfoTab && projects.Log.Lines.Count == 2 && projects.Log.Note == "2 lines", "pilihan proyek, tab, dan log tidak berubah: " + projects.Log.Note);
            settings.Language = null; // ComboBox mengirim null saat daftarnya disusun ulang
            Ok(Lang.Current == Language.English, "pilihan kosong diabaikan");

            var told = new List<string>();
            settings.PropertyChanged += (s, e) => told.Add(e.PropertyName);
            app.Config.FilePath = Path.Combine(path + "-tidak-ada", "config.json");
            settings.Language = pick("Indonesia");
            Ok(Lang.Current == Language.English && app.Config.Language == "en" && settings.Language == pick("English") && told.Contains("Language") && app.StatusText.StartsWith("Couldn't save the language."), "gagal disimpan: bahasa tetap yang lama: " + app.StatusText);
            app.Config.FilePath = path;

            var gate = new TaskCompletionSource();
            var job = app.Run("uji", _ => gate.Task);
            settings.Language = pick("Indonesia");
            Ok(Lang.Current == Language.English && AppConfig.Load(path).Language == "en", "bahasa terkunci selama ada pekerjaan");
            gate.SetResult();
            await job;
            settings.Language = pick("Indonesia");
            Ok(Lang.Current == Language.Indonesian && AppConfig.Load(path).Language == "id" && app.StatusText == "Siap", "kembali ke Indonesia setelah pekerjaan selesai");
        }
        finally
        {
            app.Config.FilePath = path;
            Lang.Use(Language.Indonesian);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\VMControlTes-bahasa", false);
        }
    }

    /// <summary>Semua yang sudah tampil berganti bahasa tanpa menunggu pengecekan status berikutnya.</summary>
    static void SwitchLive(AppState app)
    {
        using var reg = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\VMControlTes-bahasa");
        try
        {
            var projects = new ProjectsViewModel(app, ReadOnlyCli(app));
            var vm = new VmViewModel(app);
            var settings = new SettingsViewModel(app, new Autostart(Path.Combine(app.Config.DataDir, "uji.lnk")), new CliInstaller(Path.Combine(app.Config.DataDir, "bin2"), reg, () => null));
            app.ShowStatus(S(In("toko", "toko-web", "running"), In("toko", "toko-db", "exited"), In("lain", "portainer", "running")));
            projects.SelectKey("p:Toko");
            projects.Log.Clear(() => VmControl.T.VmNotReady);
            var row = projects.SelectedRow;
            vm.LogSource = vm.LogSources[1];
            var source = vm.LogSource;
            var changed = new List<string>();
            settings.PropertyChanged += (s, e) => changed.Add(e.PropertyName);
            Func<string> all = () => string.Join(" | ", projects.Subtitle, projects.Rows.Last(r => r.Key == NavRow.Other).Text, projects.Log.Note, vm.Tiles[0].Value, vm.LogSource.Name, settings.CpuHint, app.StatusText);
            app.StatusText = "sesuatu";
            Lang.Use(Language.English);
            Ok(all() == "1 of 2 containers running | Other | The VM isn't ready. | On | Ubuntu system | 1 to " + Environment.ProcessorCount + " | Ready", "semua yang tampil berganti bahasa: " + all());
            Ok(projects.SelectedRow == row && projects.SelectedKey == "p:Toko" && vm.LogSource == source && changed.Contains("CpuHint") && changed.Contains("MemoryHint"), "pilihan tidak berubah saat bahasa berganti");
            Lang.Use(Language.Indonesian);
            Ok(all() == "1 dari 2 container berjalan | Lainnya | VM belum siap. | Menyala | Sistem Ubuntu | 1 sampai " + Environment.ProcessorCount + " | Siap", "kembali ke Indonesia: " + all());
        }
        finally
        {
            Lang.Use(Language.Indonesian);
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\VMControlTes-bahasa", false);
        }
    }

    static ContainerInfo In(string project, string name, string state)
    {
        var c = C(name, state, state == "running" ? "Up" : "Exited (0)");
        c.WorkingDir = "/home/dev/" + project;
        return c;
    }

    static void Projects(AppState app, FakeDialogs ui)
    {
        var p = new ProjectsViewModel(app, ReadOnlyCli(app)); // halaman belum dipilih, jadi tidak membuka koneksi log
        app.ShowStatus(S(In("toko", "toko-web", "running"), In("toko", "toko-db", "running"), In("blog", "blog-web", "exited"), In("lain", "portainer", "running")));
        Func<string> keys = () => string.Join(" ", p.Rows.Select(r => r.Key));
        Ok(keys() == "p:Toko c:toko-db c:toko-web p:Blog c:blog-web g: c:portainer", "daftar proyek dan container: " + keys());
        Ok(p.SelectedKey == "p:Toko" && p.SelectedRow == p.Rows[0] && p.HasProject, "proyek pertama terpilih");
        Ok(p.Rows[0].Links.Single().Url.Contains("8000") && p.Rows[3].Links.Count == 0, "tombol port hanya di proyek yang berjalan");
        Ok(p.RunComposeCommand.CanExecute(ComposeCommand.Stop) && p.RunComposeCommand.CanExecute(ComposeCommand.Up), "proyek berjalan: Stop dan Jalankan aktif");
        p.SelectKey("p:Blog");
        Ok(!p.RunComposeCommand.CanExecute(ComposeCommand.Stop) && !p.RunComposeCommand.CanExecute(ComposeCommand.Restart) && p.RunComposeCommand.CanExecute(ComposeCommand.Down), "proyek berhenti: Stop dan Restart terkunci");
        p.SelectKey("c:toko-web");
        Ok(p.HasContainer && !p.HasProject && !p.RunContainerCommand.CanExecute(ContainerCommand.Start) && p.OpenShellCommand.CanExecute(null), "container berjalan: Start terkunci, Shell aktif");
        var row = p.SelectedRow;
        app.ShowStatus(S(In("toko", "toko-web", "exited"), In("toko", "toko-db", "running")));
        Ok(p.SelectedRow == row && keys() == "p:Toko c:toko-db c:toko-web p:Blog", "pilihan bertahan saat daftar diperbarui");
        Ok(p.RunContainerCommand.CanExecute(ContainerCommand.Start) && !p.RunContainerCommand.CanExecute(ContainerCommand.Stop), "container berhenti: Start aktif, Stop terkunci");
        p.ToggleCommand.Execute(p.Rows[0]);
        Ok(keys() == "p:Toko p:Blog" && p.SelectedKey == "c:toko-web", "melipat proyek tidak menghilangkan pilihan");
        p.Search = "db";
        Ok(keys() == "p:Toko c:toko-db", "pencarian menemukan container yang dilipat");
        p.Search = "";
        app.ShowStatus(S(In("toko", "toko-db", "running")));
        Ok(p.SelectedKey == "p:Toko", "container hilang: pilihan kembali ke proyek");
        app.ShowStatus(new VmStatus());
        Ok(!p.RunComposeCommand.CanExecute(ComposeCommand.Up), "VM mati: tombol proyek terkunci");
        ui.Answer = false;
        int before = app.Config.Projects.Count;
        p.RemoveCommand.Execute(null);
        Ok(app.Config.Projects.Count == before && ui.Asked.Last().StartsWith("Lepas Toko"), "lepas proyek bertanya dulu");
    }

    /// <summary>Pertanyaan penghapusan besar, dan tombol folder dependensi.</summary>
    static async Task TwoWayView(AppState app, FakeDialogs ui, string dir)
    {
        var src = Path.Combine(dir, "dua");
        Directory.CreateDirectory(src);
        for (int i = 0; i < 4; i++)
            File.WriteAllText(Path.Combine(src, "f" + i), "isi");
        var p = new ProjectConfig { Name = "Dua", WindowsDir = src, VmDir = "/home/dev/dua", Exclude = ".git", FirstCopyOnly = "", UseGitIgnore = true, TwoWay = true };
        var vm = new global::FakeVm();
        app.Sync.Files = _ => vm;
        app.Config.Projects.Add(p);
        await app.Sync.Full(p, false);
        vm.Files.Clear();
        await app.Sync.Full(p, false);
        ui.Asked.Clear();
        ui.Notified.Clear();
        app.WindowVisible = false;
        app.ReviewDeletes(p);
        app.ReviewDeletes(p);
        Ok(ui.Asked.Count == 0 && ui.Notified.Count == 1 && File.Exists(Path.Combine(src, "f0")), "penghapusan besar saat jendela tersembunyi: satu pemberitahuan, belum ada yang dihapus");
        app.WindowVisible = true;
        ui.Answer = false;
        app.ReviewDeletes(p);
        await app.Sync.Full(p, false);
        Ok(ui.Buttons[^1] == "Hapus di Windows | Kirim kembali ke VM | bahaya", "penghapusan besar: " + ui.Buttons[^1] + "  <  " + ui.Asked[^1].Replace("\n", " "));
        Ok(ui.Asked.Count == 1 && vm.Files.Count == 4, "dijawab tidak: file dikirim kembali ke VM");
        vm.Files.Clear();
        await app.Sync.Full(p, false);
        ui.Answer = true;
        app.ReviewDeletes(p);
        await app.Sync.Full(p, false);
        app.ReviewDeletes(p);
        Ok(ui.Asked.Count == 2 && !File.Exists(Path.Combine(src, "f0")) && Directory.Exists(new RecoveryStore(app.Config.DataDir).FolderOf(p)), "dijawab ya: file dipindahkan ke cadangan, tidak ditanyakan lagi");

        vm.Put("node_modules/a/i.js", "x");
        app.ShowStatus(S());
        var page = new ProjectsViewModel(app, ReadOnlyCli(app));
        page.SelectKey(NavRow.KeyOf(p));
        ui.Picks = null;
        await page.CopyDependenciesCommand.ExecuteAsync(null);
        Ok(ui.Offered.Single().StartsWith("node_modules") && !Directory.Exists(Path.Combine(src, "node_modules")), "folder dependensi ditawarkan, batal berarti tidak ada yang disalin: " + ui.Offered.Single());
        ui.Picks = new[] { 0 };
        app.ShowStatus(S()); // pekerjaan sebelumnya memeriksa VM yang sebenarnya
        await page.CopyDependenciesCommand.ExecuteAsync(null);
        Ok(File.Exists(Path.Combine(src, "node_modules", "a", "i.js")), "folder dependensi yang dipilih disalin: " + app.StatusText);
        app.Config.Projects.Remove(p);
        app.Sync.Drop(p);
        app.Sync.Files = _ => null;
        app.WindowVisible = false;
        ui.Answer = false;
        ui.Asked.Clear();
        ui.Notified.Clear();
    }

    static async Task PortView(AppState app)
    {
        using var web = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n"));
        using var other = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n"));
        var api = new ProjectConfig { Name = "Api", VmDir = "/home/dev/api", AutoSync = false };
        app.Config.Projects.Add(api);
        var p = new ProjectsViewModel(app, ReadOnlyCli(app));
        var s = S(Publishing("api", "api-web", (web.Port, 80)), Publishing("api", "api-db", (other.Port, 3306)));
        app.ShowStatus(s);
        app.ShowPorts(new List<PortState> { new PortState(web.Port, true, null), new PortState(other.Port, true, null) });
        p.SelectKey("p:Api");
        Func<NavRow> row = () => p.Rows.Single(r => r.Key == "p:Api");
        Ok(row().Links.Count == 0 && p.Ports.Count == 2 && p.Ports.All(x => x.Url == null), "port yang belum dikenali tampil sebagai teks");
        await app.FindWeb();
        Ok(row().Links.Single() == new WebLink(":" + web.Port, "http://localhost:" + web.Port + "/"), "port web mendapat tombol tanpa diisi manual");
        Ok(p.Ports.Single(x => x.Url != null).Text == "localhost:" + web.Port && p.Ports.Single(x => x.Url == null).Text == "localhost:" + other.Port, "port database tampil sebagai teks, tanpa tombol browser");
        api.Ports = other.Port + ", " + web.Port;
        app.RaiseRefreshed();
        Ok(row().Links.Single().Text == ":" + web.Port, "port database yang diisi manual juga tidak mendapat tombol");
        api.Ports = "";
        api.Url = "http://localhost:" + web.Port + "/masuk";
        app.RaiseRefreshed();
        Ok(p.OpenLinks.Single().Url == api.Url && row().Links.Single().Url == api.Url, "Buka memakai alamat yang diisi pengguna: " + p.OpenLinks.Single().Url);
        api.Url = "";
        app.RaiseRefreshed();
        Ok(p.OpenLinks.Single().Url == "http://localhost:" + web.Port + "/", "tanpa alamat: halaman pertama port web-nya");
        var same = p.Ports;
        app.RaiseRefreshed();
        Ok(ReferenceEquals(same, p.Ports), "daftar port yang sama tidak dibuat ulang, supaya teks yang dipilih tidak hilang");
        app.ShowPorts(new List<PortState> { new PortState(web.Port, true, null), new PortState(other.Port, false, "Port " + other.Port + " sudah dipakai mysqld.") });
        app.RaiseRefreshed();
        Ok(row().Problem.Contains("mysqld") && p.Ports.Single(x => x.Problem != null).Problem.Contains("mysqld"), "masalah port tampil di samping proyeknya");
        p.SelectKey("c:api-web");
        Ok(p.Ports.Single().Text == "localhost:" + web.Port, "container hanya menampilkan portnya sendiri");
        s.Containers.ForEach(c => c.State = "exited");
        app.ShowStatus(s);
        Ok(p.Ports.Count == 0 && row().Links.Count == 0 && row().Problem == null, "container berhenti: tanpa port");
        app.Config.Projects.Remove(api);
        app.ShowPorts(new List<PortState>());
    }

    static void Log(AppState app, FakeDialogs ui)
    {
        var log = new LogViewModel(app);
        for (int i = 0; i < 3; i++)
            log.Receive(log.Generation, "baris " + i);
        log.Receive(log.Generation - 1, "dari log lama");
        log.Receive(log.Generation, "ERROR gagal");
        log.Flush();
        Ok(log.Lines.Count == 4 && log.Note == "4 baris", "log: baris dari log sebelumnya diabaikan");
        log.Search = "error";
        Ok(log.Lines.Single().Level == LogLevel.Error && log.Note == "1 dari 4 baris cocok", "log: pencarian");
        log.CopyCommand.Execute(null);
        Ok(ui.Copied == "ERROR gagal", "log: menyalin yang tampil saja");
        log.Search = "";
        for (int i = 0; i < 7000; i++)
            log.Receive(log.Generation, "x" + i);
        for (int i = 0; i < 6; i++)
            log.Flush();
        Ok(log.Total <= 6000 && log.Lines.Last().Text == "x6999", "log: jumlah baris dibatasi");
        var t = new TextLog();
        for (int i = 0; i < 30000; i++)
            t.Append("0123456789");
        Ok(t.Text.Length <= 210000, "log teks dibatasi");
    }

    static async Task Jobs(AppState app)
    {
        var done = new TaskCompletionSource();
        var job = app.Run("Uji", async ct => { using (ct.Register(() => done.TrySetResult())) await done.Task; });
        Ok(app.IsBusy && !app.IsIdle && app.CanCancel && app.HasDetails, "pekerjaan mengunci tombol, menampilkan Batal dan Rincian");
        bool second = false;
        await app.Run("Kedua", ct => { second = true; return Task.CompletedTask; });
        Ok(!second && app.IsBusy, "pekerjaan kedua ditolak");
        app.CancelCommand.Execute(null);
        Ok(!app.CancelCommand.CanExecute(null), "Batalkan hanya bisa sekali");
        await job;
        Ok(app.IsIdle && !app.CanCancel && app.StatusText == "Uji: dibatalkan", "setelah dibatalkan terbuka lagi");
        await app.Run("Gagal", ct => { throw new Exception("sebab"); });
        Ok(app.IsIdle && app.StatusText == "Gagal: gagal. sebab", "kesalahan ditampilkan dan tombol terbuka lagi");
    }
}
