using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;
using VmControl;

/// <summary>Kerangka jendela: status di atas, menu, dan bilah bawah.</summary>
static partial class Tests
{
    static async Task ShellSuite()
    {
        AllReachable();
        StatusHeads();
        var dir = Path.Combine(Path.GetTempPath(), "vmcontrol-kerangka-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // Port yang tidak dipakai siapa pun, supaya tes ini tidak pernah menyentuh VM sungguhan.
            var c = AppConfig.Load(Path.Combine(dir, "config.json"));
            c.SshPort = 1;
            c.QemuDir = dir;
            FakeDisk(dir);
            c.Projects.Clear();
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", AutoSync = false });
            c.Projects.Add(new ProjectConfig { Name = "BUKU", WindowsDir = dir, VmDir = "/home/dev/buku", AutoSync = false });
            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            var main = new MainViewModel(app, new Autostart(Path.Combine(dir, "uji.lnk")));
            MenuPages(app, main);
            await PowerButtons(app, main, ui);
            await ReadWhileBusy(app, main);
            await Failures(app, main);
            app.Shutdown();
        }
        finally { await DeleteSoon(dir); }
    }

    /// <summary>Catatan aplikasi masih bisa ditulis di latar sesaat setelah tesnya selesai.</summary>
    static async Task DeleteSoon(string dir)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                Directory.Delete(dir, true);
                return;
            }
            catch (Exception e) when (i < 50 && e is IOException or UnauthorizedAccessException) { await Task.Delay(100).ConfigureAwait(false); } // pemindai Windows
        }
    }

    /// <summary>
    /// Setiap perintah punya tombol atau menu, dan setiap tombol menunjuk perintah yang ada. Yang diperiksa pemiliknya juga,
    /// karena beberapa halaman punya perintah bernama sama.
    /// </summary>
    static void AllReachable()
    {
        var starts = new Dictionary<string, Type>
        {
            ["MainWindow"] = typeof(MainViewModel), ["ProjectsPage"] = typeof(ProjectsViewModel), ["SettingsPage"] = typeof(SettingsViewModel), ["VmPage"] = typeof(VmViewModel), ["ConsolePage"] = typeof(ConsoleViewModel),
            ["SystemPage"] = typeof(SystemViewModel), ["GuidePage"] = typeof(GuideViewModel), ["SetupPage"] = typeof(SetupViewModel), ["ProjectWindow"] = typeof(ProjectEditViewModel), ["ConnectWindow"] = typeof(ConnectViewModel)
        };
        var used = new HashSet<string>();
        var wrong = new List<string>();
        var values = new HashSet<string>();
        foreach (var f in Xaml())
        {
            var xaml = Regex.Replace(File.ReadAllText(f), "<!--.*?-->", "", RegexOptions.Singleline);
            foreach (Match m in Regex.Matches(xaml, @"\{x:Static v:(\w+Command\.\w+)\}"))
                values.Add(m.Groups[1].Value);
            foreach (Match m in Regex.Matches(xaml, @"\{Binding (?:Path=)?([\w.]+Command)\b"))
            {
                var parts = m.Groups[1].Value.Split('.').Where(x => x != "DataContext").ToArray();
                var owner = parts.SkipLast(1).Aggregate(starts.GetValueOrDefault(Path.GetFileNameWithoutExtension(f)), (t, x) => t?.GetProperty(x)?.PropertyType);
                if (owner?.GetProperty(parts[^1]) == null)
                    wrong.Add(Path.GetFileName(f) + ": " + m.Groups[1].Value);
                else
                    used.Add(owner.Name + "." + parts[^1]);
            }
        }
        var all = typeof(MainViewModel).Assembly.GetTypes().SelectMany(t => t.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(p => typeof(IRelayCommand).IsAssignableFrom(p.PropertyType)).Select(p => p.DeclaringType.Name + "." + p.Name).ToList();
        Ok(wrong.Count == 0, "setiap tombol menunjuk perintah yang ada " + string.Join(", ", wrong));
        var lost = all.Where(c => !used.Contains(c)).ToList();
        Ok(lost.Count == 0 && all.Count > 45, all.Count + " perintah, semuanya punya tombol atau menu " + string.Join(", ", lost));
        // Build ulang, Hapus, dan sejenisnya berbagi satu perintah, jadi pilihannya diperiksa satu per satu.
        var choices = new[] { typeof(ComposeCommand), typeof(ContainerCommand), typeof(UnitCommand) }.SelectMany(t => Enum.GetNames(t).Select(n => t.Name + "." + n));
        var absent = choices.Where(c => c != "ComposeCommand.Up" && !values.Contains(c)).ToList(); // Up dijalankan RunMain, tombol utama proyek
        Ok(absent.Count == 0, "semua pilihan proyek, container, dan layanan punya tombol " + string.Join(", ", absent));
    }

    static void StatusHeads()
    {
        var projects = new[] { new ProjectConfig { Name = "Toko", VmDir = "/home/dev/toko" }, new ProjectConfig { Name = "BUKU", VmDir = "/home/dev/buku" } };
        StatusHead of(VmStatus s, bool loaded = true, bool wasOk = true, PowerPhase power = PowerPhase.None) => StatusHead.Of(s, loaded, wasOk, power, projects);
        void check(string name, StatusHead h, DockerState state, Health health, string title, string detail, HeadAction action, string key = null) =>
            Ok(h == new StatusHead(state, health, title, detail, action, key), "status " + name + ": " + h);
        const string soon = "Biasanya sekitar satu menit.";

        check("belum terbaca", of(new VmStatus(), loaded: false), DockerState.Unknown, Health.Off, "Memeriksa...", "", HeadAction.None);
        check("mati", of(new VmStatus()), DockerState.Off, Health.Off, "Docker mati", "Proyek tidak bisa dibuka sebelum Docker dinyalakan.", HeadAction.TurnOn);
        check("mati, sedang dinyalakan", of(new VmStatus(), power: PowerPhase.Starting), DockerState.Starting, Health.Warn, "Docker sedang dinyalakan", soon, HeadAction.None);
        check("mati, disk dipakai snapshot", of(new VmStatus(), power: PowerPhase.Stopping), DockerState.Off, Health.Off, "Docker mati", "Proyek tidak bisa dibuka sebelum Docker dinyalakan.", HeadAction.TurnOn);
        check("booting", of(new VmStatus { VmRunning = true }, wasOk: false), DockerState.Starting, Health.Warn, "Docker sedang dinyalakan", soon, HeadAction.None);
        check("Docker belum siap", of(new VmStatus { VmRunning = true, SshOk = true }, power: PowerPhase.Starting), DockerState.Starting, Health.Warn, "Docker sedang dinyalakan", soon, HeadAction.None);
        check("dimatikan", of(S(), power: PowerPhase.Stopping), DockerState.Stopping, Health.Warn, "Docker sedang dimatikan", "Tunggu sampai selesai.", HeadAction.None);
        check("terputus", of(new VmStatus { VmRunning = true }), DockerState.Lost, Health.Warn, "Koneksi ke Docker terputus", "Mencoba menyambung lagi...", HeadAction.None);
        check("panic", of(new VmStatus { VmRunning = true, Panic = true }), DockerState.Crashed, Health.Bad, "Docker berhenti mendadak", "Nyalakan ulang untuk mencoba lagi.", HeadAction.Restart);
        check("Docker rusak", of(new VmStatus { VmRunning = true, SshOk = true }), DockerState.DockerDown, Health.Warn, "Docker bermasalah", "Coba nyalakan ulang.", HeadAction.Restart);

        var good = S(In("buku", "buku-app", "running"), In("buku", "buku-db", "running"), In("toko", "toko-web", "exited"));
        check("semua baik", of(good), DockerState.Ready, Health.Ok, "Docker siap", "1 proyek berjalan", HeadAction.None);
        check("tanpa container", of(S()), DockerState.Ready, Health.Ok, "Docker siap", "Tidak ada proyek yang berjalan.", HeadAction.None);
        check("sudah siap, Nyalakan ditekan lagi", of(good, power: PowerPhase.Starting), DockerState.Ready, Health.Ok, "Docker siap", "1 proyek berjalan", HeadAction.None);

        var free = In("", "portainer", "running");
        free.WorkingDir = "";
        var toko = new[] { "app", "db", "db-test", "gotenberg" }.Select(n => In("toko", "toko-" + n, "running")).ToList();
        string detail(params ContainerInfo[] c) => of(S(c)).Detail;
        string names(params ContainerInfo[] c) => string.Join(",", StatusHead.RunningProjects(S(c), projects));
        Ok(detail([.. toko, free]) == "1 proyek berjalan" && names([.. toko, free]) == "Toko", "empat container Toko dan Portainer: satu proyek");
        Ok(detail([.. toko, In("buku", "buku-app", "running")]) == "2 proyek berjalan", "Toko dan BUKU: dua proyek");
        Ok(detail(free) == "Tidak ada proyek yang berjalan." && names(free) == "", "hanya Portainer: tidak ada proyek");
        Ok(names(In("buku", "buku-app", "exited"), In("buku", "buku-db", "running")) == "BUKU", "satu container berjalan sudah cukup");
        Ok(names(In("gudang", "gudang-app", "running"), In("gudang", "gudang-db", "running"), toko[0]) == "Toko,gudang", "proyek compose yang belum terdaftar dihitung satu: " + names(In("gudang", "gudang-app", "running"), In("gudang", "gudang-db", "running"), toko[0]));
        Lang.Use(Language.English);
        Ok(detail(toko[0]) == "1 project running" && detail(toko[0], In("buku", "buku-app", "running")) == "2 projects running" && detail() == "No projects are running.", "bahasa Inggris: tunggal dan jamak");
        Lang.Use(Language.Indonesian);

        const string look = "Docker siap, ada yang perlu dicek";
        var closed = S(In("buku", "buku-app", "running"));
        closed.Urls["BUKU"] = false;
        check("alamat gagal", of(closed), DockerState.Attention, Health.Warn, look, "BUKU belum bisa dibuka", HeadAction.Look, "p:BUKU");
        closed.Starting.Add("BUKU");
        check("alamat masih disiapkan", of(closed), DockerState.Ready, Health.Ok, "Docker siap", "1 proyek berjalan", HeadAction.None);
        var broken = S(In("buku", "buku-app", "exited"), In("toko", "toko-web", "running"));
        broken.Containers[0].Status = "Exited (1) 5 minutes ago";
        broken.Containers[1].Status = "Up 2 hours (unhealthy)";
        check("dua proyek bermasalah", of(broken), DockerState.Attention, Health.Warn, look, "Toko: toko-web bermasalah, dan 1 lainnya", HeadAction.Look, "p:Toko");
        var other = S(In("lain", "portainer", "running"));
        other.Containers[0].Status = "Up 2 hours (unhealthy)";
        check("container di luar proyek", of(other), DockerState.Attention, Health.Warn, look, "portainer bermasalah", HeadAction.Look, "c:portainer");
        // Container yang dihentikan docker stop bukan masalah.
        var stopped = S(In("buku", "buku-app", "exited"));
        stopped.Containers[0].Status = "Exited (137) 2 minutes ago";
        check("sengaja dihentikan", of(stopped), DockerState.Ready, Health.Ok, "Docker siap", "Tidak ada proyek yang berjalan.", HeadAction.None);
    }

    static void MenuPages(AppState app, MainViewModel main)
    {
        Ok(!main.AdvancedOpen && main.SelectedPage == Page.Projects && main.Projects.IsSelected, "Lanjutan tertutup saat aplikasi dibuka");
        main.SelectedPage = Page.Settings;
        Ok(!main.AdvancedOpen && main.Settings.IsSelected && !main.Projects.IsSelected, "Setelan dipilih, Lanjutan tetap tertutup");
        main.ToggleAdvancedCommand.Execute(null);
        Ok(main.AdvancedOpen && main.SelectedPage == Page.Settings, "membuka Lanjutan tidak mengganti halaman");
        main.ToggleAdvancedCommand.Execute(null);
        Ok(!main.AdvancedOpen && main.SelectedPage == Page.Settings, "menutup Lanjutan dari halaman lain tidak mengganti halaman");
        foreach (var (page, model) in new (Page, PageViewModel)[] { (Page.Vm, main.Vm), (Page.Console, main.Console), (Page.System, main.System) })
        {
            main.SelectedPage = page;
            Ok(main.AdvancedOpen && model.IsSelected, page + ": Lanjutan ikut terbuka");
            main.ToggleAdvancedCommand.Execute(null);
            Ok(!main.AdvancedOpen && main.SelectedPage == Page.Projects && main.Projects.IsSelected && !model.IsSelected, page + ": menutup Lanjutan kembali ke Proyek");
        }
        app.ShowStatus(S(In("buku", "buku-app", "running")));
        main.SelectedPage = Page.Settings;
        _ = main.Console.Run(ConsoleCommand.In("/home/dev", "true", false));
        Ok(main.AdvancedOpen && main.SelectedPage == Page.Console, "halaman lain yang menjalankan perintah membuka Lanjutan dan Konsol");
    }

    static async Task PowerButtons(AppState app, MainViewModel main, FakeDialogs ui)
    {
        await Eventually(() => app.IsIdle);
        app.ShowStatus(S(In("toko", "toko-web", "running"), In("buku", "buku-app", "running")));
        Ok(main.Head.State == DockerState.Ready && main.Head.Detail == "2 proyek berjalan" && main.HeadTip == "Toko\nBUKU" && !main.HasHeadAction && !main.RunHeadCommand.CanExecute(null) && main.CanTurnOff, "Docker siap: tidak ada tombol di atas, menu berisi Matikan");
        app.Power = PowerPhase.Stopping;
        Ok(main.Head.State == DockerState.Stopping, "judul langsung berganti saat Docker dimatikan");
        app.Power = PowerPhase.None;
        Ok(main.Head.State == DockerState.Ready, "judul langsung kembali");

        var bad = S(In("toko", "toko-web", "running"), In("buku", "buku-app", "running"));
        bad.Urls["BUKU"] = false;
        app.ShowStatus(bad);
        main.SelectedPage = Page.Settings;
        main.Projects.SelectKey("p:Toko");
        Ok(main.HasHeadAction && main.HeadText == "Lihat" && main.RunHeadCommand.CanExecute(null), "ada masalah: tombol Lihat");
        await main.RunHeadCommand.ExecuteAsync(null);
        Ok(main.SelectedPage == Page.Projects && main.Projects.SelectedKey == "p:BUKU", "Lihat memilih proyek yang bermasalah");

        ui.Asked.Clear();
        ui.Answer = false;
        app.ShowStatus(new VmStatus { VmRunning = true, SshOk = true });
        Ok(main.HeadText == "Nyalakan ulang", "Docker bermasalah: tombol Nyalakan ulang");
        await main.RunHeadCommand.ExecuteAsync(null);
        await main.StopCommand.ExecuteAsync(null);
        Ok(ui.Asked.Count == 2 && ui.Asked.All(q => q.Contains("Docker") && q.Contains("emua proyek") && !q.Contains("VM")) && app.IsIdle && app.Power == PowerPhase.None,
            "Nyalakan ulang dan Matikan bertanya dulu dan menyebut semua proyek: " + string.Join(" / ", ui.Asked).Replace("\n", " "));
        app.ShowStatus(new VmStatus());
        Ok(main.HeadText == "Nyalakan" && !main.CanTurnOff && main.StartCommand.CanExecute(null) && !main.RestartCommand.CanExecute(null), "Docker mati: tombol Nyalakan, Nyalakan ulang terkunci");
        Lang.Use(Language.English);
        Ok(main.Head.Title == "Docker is off" && main.HeadText == "Turn on", "judul dan tombol berganti bahasa: " + main.Head.Title + ", " + main.HeadText);
        Lang.Use(Language.Indonesian);
    }

    /// <summary>Yang boleh dipakai selama pekerjaan berjalan: tidak ada yang mengubah VM, Docker, file, atau setelan.</summary>
    static readonly string[] AlwaysAllowed = { "MakeReport", "CheckNow", "Later", "OpenLink", "Toggle", "Copy", "LoadLog", "OpenRecovery", "Terminal", "RootTerminal", "OpenShell", "Portainer", "RemoteDesktop", "Cancel", "ToggleDetails", "ToggleAdvanced", "DismissFailure", "TogglePortProblems", "CopyStart", "Learn", "OpenReleases" };

    static List<(string Name, IRelayCommand Command)> AllCommands(params object[] owners) =>
        owners.SelectMany(o => o.GetType().GetProperties().Where(p => typeof(IRelayCommand).IsAssignableFrom(p.PropertyType))
            .Select(p => (o.GetType().Name + "." + p.Name[..^"Command".Length], (IRelayCommand)p.GetValue(o)))).ToList();

    /// <summary>Bisa ditekan dengan salah satu isian yang mungkin, misalnya Stop walaupun Start terkunci.</summary>
    static bool Usable(IRelayCommand command)
    {
        var type = command.GetType().GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IRelayCommand<>))?.GetGenericArguments()[0];
        var values = type == null || !type.IsValueType ? new object[] { null } : type == typeof(bool) ? new object[] { false, true } : Enum.GetValues(type).Cast<object>();
        return values.Any(command.CanExecute);
    }

    static async Task ReadWhileBusy(AppState app, MainViewModel main)
    {
        VmStatus vm(bool ssh, bool docker, bool running = true, bool panic = false) => new VmStatus { VmRunning = running, SshOk = ssh, DockerOk = docker, Panic = panic };
        Ok(AppState.StillGood(vm(true, true), vm(true, false)) && AppState.StillGood(vm(true, true), vm(false, false)), "satu jawaban yang terlambat, dari VM atau Docker, tidak mengosongkan daftar");
        Ok(!AppState.StillGood(vm(true, false), vm(true, false)) && !AppState.StillGood(vm(false, false), vm(false, false)) && !AppState.StillGood(vm(true, true), vm(false, false, panic: true)) && !AppState.StillGood(vm(true, true), vm(false, false, false)), "masalah yang nyata tetap langsung tampil");
        var status = S(In("toko", "toko-web", "running"), In("toko", "toko-db", "exited"), In("buku", "buku-app", "running")); // toko sebagian berjalan, supaya Jalankan tampil
        status.Urls["BUKU"] = false; // supaya tombol Lihat juga ikut diperiksa
        app.ShowStatus(status);
        app.WindowVisible = true;
        main.SelectedPage = Page.Projects;
        main.System.Selected = new ServiceRow { Name = "cron" }; // tombol layanan menunggu pilihan
        var all = AllCommands(app, main, main.Projects, main.Projects.Log, main.Settings, main.Settings.Update, main.Vm, main.Console, main.System, main.Guide);
        bool allowed(string name) => AlwaysAllowed.Contains(name.Split('.')[1]);
        List<string> usable()
        {
            var found = new List<string>();
            foreach (var key in new[] { "p:Toko", "c:toko-web" })
            {
                main.Projects.SelectKey(key);
                found.AddRange(all.Where(c => Usable(c.Command)).Select(c => c.Name));
            }
            return found.Distinct().Order().ToList();
        }
        var idle = usable();
        var never = all.Select(c => c.Name).Where(n => !allowed(n) && !idle.Contains(n)).ToList();
        Ok(never.Count == 0 && all.Count > 30, all.Count + " perintah, semua yang mengubah sesuatu bisa dipakai saat tidak ada pekerjaan " + string.Join(", ", never));

        var told = new HashSet<string>();
        foreach (var (name, command) in all)
            command.CanExecuteChanged += (s, e) => told.Add(name);
        var done = new TaskCompletionSource();
        var job = app.Run("Uji", async ct => { using (ct.Register(() => done.TrySetResult())) await done.Task; });
        var silent = all.Select(c => c.Name).Where(n => !allowed(n) && !told.Contains(n)).ToList();
        Ok(silent.Count == 0, "tombol langsung tahu bahwa pekerjaan dimulai " + string.Join(", ", silent));
        var busy = usable();
        Ok(busy.All(allowed), "selama pekerjaan berjalan, yang mengubah sesuatu terkunci: " + string.Join(", ", busy.Where(n => !allowed(n))));
        var lost = AlwaysAllowed.Except(new[] { "DismissFailure", "TogglePortProblems", "CopyStart" }).Where(a => busy.All(n => n.Split('.')[1] != a)).ToList();
        Ok(lost.Count == 0, "yang hanya membaca tetap bisa dipakai " + string.Join(", ", lost));
        Ok(!main.Settings.IsIdle, "pilihan bahasa ikut terkunci");

        foreach (var page in Enum.GetValues<Page>().Where(p => p != Page.Setup))
        {
            main.SelectedPage = page;
            Ok(main.SelectedPage == page, "halaman " + page + " bisa dibuka selama pekerjaan berjalan");
        }
        main.SelectedPage = Page.Projects;
        main.Projects.SelectKey("p:BUKU");
        var log = main.Projects.Log;
        Ok(log.Key == "p:BUKU", "log mengikuti proyek yang dipilih selama pekerjaan berjalan");
        log.Receive(log.Generation, "baris baru");
        log.Flush();
        Ok(log.Lines.Any(l => l.Text == "baris baru"), "log tetap mengalir");

        Ok(app.HasDetails && !app.DetailsVisible, "panel keluaran tertutup sampai Rincian ditekan");
        app.Log("keluaran");
        app.ToggleDetailsCommand.Execute(null);
        Ok(app.DetailsVisible && app.JobLog.Text.Contains("keluaran"), "Rincian membuka keluarannya");
        app.StatusText = "2 baris disalin.";
        Ok(app.BarText.Contains("Uji") && app.BarText.EndsWith("2 baris disalin."), "nama pekerjaan tidak hilang karena pesan lain: " + app.BarText);
        app.ShowStatus(new VmStatus());
        var before = app.StatusText;
        main.SelectedPage = Page.System;
        Ok(app.StatusText == before, "membuka halaman Sistem saat Docker mati tidak menimpa pesan pekerjaan");
        app.CancelCommand.Execute(null);
        await job;
        Ok(app.Failure == "" && !app.DetailsVisible && !app.HasDetails, "pembatalan bukan kegagalan: " + app.Failure);
        await app.Run("Uji", async ct => { app.CancelCommand.Execute(null); await Task.Delay(1000, ct); });
        Ok(app.Failure == "" && app.StatusText == "Uji: dibatalkan", "pekerjaan yang melempar karena dibatalkan juga bukan kegagalan: " + app.StatusText);
        app.WindowVisible = false;
        log.Stop();
        app.ShowStatus(status);
        main.System.Selected = new ServiceRow { Name = "cron" }; // daftar layanan baru saja dimuat ulang
        Ok(main.Settings.IsIdle && usable().SequenceEqual(idle), "semua terbuka lagi setelah pekerjaan selesai");
    }

    static async Task Failures(AppState app, MainViewModel main)
    {
        app.ToggleDetailsCommand.Execute(null);
        await app.Run("Uji", ct => { app.Log("keluaran terakhir"); throw new Exception("rusak\nbaris kedua"); });
        Ok(app.Failure.Contains("rusak") && app.DismissFailureCommand.CanExecute(null), "kegagalan ditampilkan: " + app.Failure);
        main.SelectedPage = Page.Settings;
        app.StatusText = "Tersimpan.";
        await app.Refresh(true);
        app.ShowStatus(S());
        Ok(app.Failure.Contains("rusak"), "kegagalan bertahan setelah ganti halaman dan pengecekan status");
        Ok(app.HasDetails && !app.DetailsVisible && app.JobLog.Text.Contains("keluaran terakhir"), "keluaran pekerjaan yang gagal masih bisa dibuka lewat Rincian");
        await app.Run("Uji", ct => throw new Exception("rusak"));
        Ok(app.BarText == "", "kegagalan tidak ditulis dua kali di bilah bawah: " + app.BarText);
        app.DismissFailureCommand.Execute(null);
        Ok(app.Failure == "" && !app.HasDetails && app.BarText == "Siap", "kegagalan bisa ditutup: " + app.BarText);
        await app.Run("Uji", ct => throw new Exception("rusak"));
        bool cleared = false;
        await app.Run("Uji", ct => { cleared = app.Failure == ""; return Task.CompletedTask; });
        Ok(cleared && app.Failure == "", "kegagalan hilang saat pekerjaan berikutnya dimulai");
        await app.Run("Uji", ct => Task.CompletedTask, true, true);
        Ok(!app.HasDetails, "tidak ada Rincian setelah selesai");
    }
}
