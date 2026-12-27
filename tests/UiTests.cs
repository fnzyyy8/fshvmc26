using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using VmControl;
using Page = VmControl.Page;

static partial class Tests
{
    // Image dipinjam dari container yang punya shell, supaya tombol Shell bisa diuji tanpa mengunduh apa pun.
    const string UiSetup = """
        for c in $(docker ps -q); do docker exec $c sh -c true 2>/dev/null && IMG=$(docker inspect -f '{{.Image}}' $c) && break; done
        mkdir -p ~/NAME || exit 1
        printf 'services:\n  uji:\n    image: portainer/portainer-ce:latest\n    pull_policy: never\n' > ~/NAME/compose.yml
        docker run -d --name NAME --pull never --network none --entrypoint sh $IMG -c 'trap exit TERM; echo satu; echo dua; while :; do sleep 1 & wait; done' || exit 1
        printf '[Unit]\nDescription=NAME\n[Service]\nExecStart=/bin/sleep infinity\n[Install]\nWantedBy=multi-user.target\n' | sudo tee /run/systemd/system/NAME.service >/dev/null
        sudo systemctl enable --runtime --now NAME
        """;

    const string UiClean = """
        sudo systemctl disable --runtime --now NAME; sudo rm -f /run/systemd/system/NAME.service; sudo systemctl daemon-reload
        docker rm -f -v NAME; cd ~/NAME && docker compose down -v; cd ~; rm -f NAME/compose.yml; rmdir NAME
        ! { docker ps -a --format '{{.Names}}'; ls; } | grep NAME
        """;

    /// <summary>
    /// Membuka aplikasi sungguhan terhadap VM yang menyala, menekan tombolnya, dan menyimpan gambar tiap halaman.
    /// Tombol yang mengubah sesuatu hanya ditekan pada proyek, container, dan layanan sementara.
    /// </summary>
    static void RunUi(string dir)
    {
        Directory.CreateDirectory(dir);
        var name = "vmc-ui-" + Guid.NewGuid().ToString("N").Substring(0, 8);
        var config = UiConfig(dir, name);
        var ssh = new SshClient(config);
        Func<string, CmdResult> remote = script => ssh.Run(script.Replace("\r", "").Replace("NAME", name), 90).GetAwaiter().GetResult();
        var ready = remote(UiSetup);
        try
        {
            Ok(ready.Ok, "VM menyala dan proyek sementara siap" + (ready.Ok ? "" : ": " + ready.Message));
            if (ready.Ok)
                OnUiThread(8, () => OpenApp(config, dir, name, t => t.Run()));
        }
        finally { Ok(remote(UiClean).Ok, "proyek sementara dihapus lagi dari VM"); }
    }

    /// <summary>Tombol snapshot, pada disk kecil sementara. VM sungguhan tidak disentuh.</summary>
    static void RunSnapshot(string dir)
    {
        var work = Path.Combine(dir, "snapshot-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var link = Path.Combine(work, "qemu");
        Directory.CreateDirectory(Path.Combine(work, "vm"));
        try
        {
            var c = AppConfig.Load(Path.Combine(work, "config.json"));
            var tools = Path.Combine(c.QemuDir, "qemu");
            Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + tools + "\"") { CreateNoWindow = true }).WaitForExit();
            c.QemuDir = work;
            c.SshPort = 1; // tidak dipakai siapa pun
            c.Save();
            string old = Path.Combine(work, "lama.raw"), fresh = Path.Combine(work, "baru.raw");
            File.WriteAllBytes(old, Enumerable.Repeat((byte)1, 1048576).ToArray());
            File.WriteAllBytes(fresh, Enumerable.Repeat((byte)2, 1048576).ToArray());
            var qemu = new QemuService(c, new SshClient(c));
            var r = ProcessRunner.Exec(qemu.QemuImg, "convert -f raw -O qcow2 \"" + old + "\" \"" + qemu.Disk + "\"", 60000, null, CancellationToken.None).GetAwaiter().GetResult();
            Ok(r.Ok, "disk sementara siap");
            if (r.Ok)
                OnUiThread(3, () => OpenApp(c, work, "", t => t.RunSnapshot()));
        }
        finally
        {
            // Tautannya dulu, tanpa isinya: isinya adalah program QEMU yang asli.
            if (Directory.Exists(link))
                Directory.Delete(link, false);
            Directory.Delete(work, true);
        }
    }

    /// <summary>Tombol menu, juga sebelum jendelanya digambar.</summary>
    static IEnumerable<DependencyObject> LogicalButtons(FrameworkElement x) =>
        LogicalTreeHelper.GetChildren(x).OfType<FrameworkElement>().SelectMany(c => LogicalButtons(c).Prepend(c));

    static IEnumerable<DependencyObject> Descendants(DependencyObject x) =>
        Enumerable.Range(0, VisualTreeHelper.GetChildrenCount(x)).Select(i => VisualTreeHelper.GetChild(x, i)).SelectMany(c => Descendants(c).Prepend(c));

    /// <summary>Tulisan tombol yang tidak muat, atau tombol yang keluar dari sisi kanan gambar.</summary>
    static IEnumerable<string> Cut(FrameworkElement page)
    {
        foreach (var b in Shown(page).OfType<Wpf.Ui.Controls.Button>().Where(b => b.ActualWidth > 0))
            foreach (var t in Shown(b).OfType<TextBlock>().Where(t => t.ActualWidth > 0 && t.Text.Any(char.IsLetter)))
            {
                var full = new TextBlock { Text = t.Text, FontFamily = t.FontFamily, FontSize = t.FontSize, FontWeight = t.FontWeight, FontStretch = t.FontStretch };
                full.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double right = b.TransformToAncestor(page).Transform(new Point(b.ActualWidth, 0)).X;
                if (full.DesiredSize.Width > t.ActualWidth + 1 || right > page.ActualWidth + 1)
                    yield return t.Text;
            }
    }

    /// <summary>Menggambar jendela dan halaman ke file, tanpa menampilkannya dan tanpa VM.</summary>
    static void RunPictures(string dir)
    {
        Directory.CreateDirectory(dir);
        OnUiThread(1, () =>
        {
            Program.CreateApplication();
            var bindings = new BindingErrors();
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(bindings);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            var theme = "";
            var cut = new List<string>();
            var dark = new List<string>();
            var nameless = new List<string>();
            var faint = new List<string>();
            int read = 0;
            Action<string, FrameworkElement, double> draw = (name, page, width) =>
            {
                // Warna tulisan dan latar biasanya berasal dari jendelanya.
                var x = new Border { Child = page, Padding = new Thickness(16) };
                x.SetResourceReference(Border.BackgroundProperty, "SolidBackgroundFillColorBaseBrush");
                x.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
                foreach (var e in Descendants(x).OfType<UIElement>()) // yang berubah selama lepas dari jendela belum diukur ulang
                    e.InvalidateMeasure();
                x.Measure(new Size(width, double.PositiveInfinity));
                x.Arrange(new Rect(0, 0, width, Math.Max(60, x.DesiredSize.Height)));
                x.UpdateLayout();
                x.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); // lebar kolom tabel dihitung setelah tata letak pertama
                x.UpdateLayout();
                cut.AddRange(Cut(x).Select(t => theme + name + ": " + t));
                nameless.AddRange(Nameless(x).Concat(Unread(x)));
                faint.AddRange(Faint(x, () => read++).Select(t => t + " (" + theme + name + ")"));
                if (theme.Contains("gelap"))
                    dark.AddRange(Descendants(x).OfType<TextBlock>().Where(t => t.IsVisible || t.ActualWidth > 0).Where(t => t.Text.Any(char.IsLetterOrDigit) && t.Foreground is SolidColorBrush b && b.Color.R + b.Color.G + b.Color.B < 200 && b.Color.A > 100 && !Above(t).OfType<Button>().Any())
                        .Select(t => theme + name + ": " + t.Text));
                var visual = new DrawingVisual();
                using (var c = visual.RenderOpen())
                {
                    c.DrawRectangle(Brushes.White, null, new Rect(x.RenderSize));
                    c.DrawRectangle(new VisualBrush(x) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(x.RenderSize) }, null, new Rect(x.RenderSize)); // tanpa Viewbox, isi yang tergulir ikut dihitung dan gambarnya gepeng
                }
                var bitmap = new RenderTargetBitmap((int)x.RenderSize.Width, (int)x.RenderSize.Height, 96, 96, PixelFormats.Pbgra32);
                bitmap.Render(visual);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(dir, theme + name));
                png.Save(file);
                x.Child = null;
            };
            var config = AppConfig.Load(Path.Combine(dir, "gambar.json"));
            config.SshPort = 1; // pekerjaan contoh di bawah tidak boleh menyentuh VM sungguhan
            config.QemuDir = dir;
            FakeDisk(dir);
            config.Extras = true;
            config.Projects.Clear();
            var p = new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko", TwoWay = true };
            config.Projects.Add(p);
            var app = new AppState(config, new FakeDialogs());
            var page = new ProjectsViewModel(app, ReadOnlyCli(app));
            page.SelectKey(NavRow.KeyOf(p));
            draw("halaman-vm.png", new VmPage { DataContext = new VmViewModel(app) }, 1000);
            config.Extras = false;
            var fresh = new VmPage { DataContext = new VmViewModel(app) };
            draw("halaman-vm-baru.png", fresh, 1000);
            var hidden = Descendants(fresh).OfType<Button>().Where(b => b.Visibility != Visibility.Visible).Select(b => b.Content).ToArray();
            Ok(hidden.SequenceEqual(new object[] { "Portainer", "Desktop Ubuntu" }), "VM baru: tombol layanan yang tidak ada disembunyikan");
            draw("halaman-proyek.png", new ProjectsPage { DataContext = page }, 1000);
            foreach (var (name, w) in new (string, Window)[] { ("ubah-proyek.png", new ProjectWindow(new ProjectEditViewModel(config, p, app.Dialogs))), ("pilih-folder.png", new PickWindow("Pilih yang disalin sekali ke Windows.", new[] { "node_modules  (310 MB)", "vendor  (120 MB, sudah ada di Windows)" })) })
            {
                var body = (FrameworkElement)w.Content;
                w.Content = null;
                body.DataContext = w.DataContext;
                draw(name, body, 560);
            }
            foreach (var look in new[] { Wpf.Ui.Appearance.ApplicationTheme.Light, Wpf.Ui.Appearance.ApplicationTheme.Dark })
            {
                Look.Use(look);
                var color = look == Wpf.Ui.Appearance.ApplicationTheme.Dark ? "gelap-" : "terang-";
                var main = new MainViewModel(new AppState(config, new FakeDialogs()), new Autostart(Path.Combine(dir, "uji.lnk")));
                var window = new MainWindow(main);
                Look.Use(look); // jendelanya sendiri mengikuti Windows
                ThemeContrast(color.TrimEnd('-'));
                var body = (FrameworkElement)window.Content;
                window.Content = null;
                body.DataContext = main;
                var tabs = window.Tabs;
                main.App.ShowStatus(S(new ContainerInfo { Name = "toko-web", Image = "nginx", State = "running", Status = "Up 2 hours", WorkingDir = p.VmDir }, new ContainerInfo { Name = "toko-db", Image = "mysql:8", State = "exited", Status = "Exited (1) 5 minutes ago", WorkingDir = p.VmDir }));
                main.Settings.Load().GetAwaiter();
                Action idle = () => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                Func<string> header = () => (string)LogicalButtons(window.Menu).OfType<RadioButton>().First(b => (string)b.Content != VmControl.T.SetupMenu).Content;
                main.SelectedPage = Page.Settings;
                theme = "";
                draw("dipakai.png", body, 1180);
                var combo = (ComboBox)((FrameworkElement)((TabItem)tabs.Items[(int)Page.Settings]).Content).FindName("LanguageBox");
                var before = header();
                combo.SelectedItem = LanguageChoice.All[1];
                idle();
                Ok(before == "Proyek" && header() == "Projects" && AppConfig.Load(config.FilePath).Language == "en", "Setelan: pilihan bahasa mengganti menu di jendela yang sama: " + header());
                var path = config.FilePath;
                config.FilePath = Path.Combine(dir, "tidak-ada", "x.json");
                combo.SelectedItem = LanguageChoice.All[0];
                idle();
                Ok(header() == "Projects" && Equals(combo.SelectedItem, LanguageChoice.All[1]), "Setelan: bahasa yang gagal disimpan kembali di layar");
                main.Settings.Notify = true;
                idle();
                var notify = Descendants(body).OfType<CheckBox>().First(b => Equals(b.Content, VmControl.T.NotifyLabel));
                notify.IsChecked = false;
                idle();
                Ok(notify.IsChecked == true && config.Notify, "Setelan: pilihan yang gagal disimpan kembali di layar");
                config.FilePath = path;
                main.App.StatusText = VmControl.T.Ready;
                File.Delete(Path.Combine(dir, "dipakai.png"));
                foreach (var language in new[] { Language.English, Language.Indonesian })
                {
                    main.Settings.Language = LanguageChoice.All[(int)language];
                    idle();
                    theme = Lang.Code(language) + "-" + color;
                    foreach (var (width, height) in new[] { (1180, 760), (980, 560) })
                    {
                        body.Height = height - 32;
                        main.SelectedPage = Page.Vm;
                        main.ToggleAdvancedCommand.Execute(null); // kembali ke Proyek dengan Lanjutan tertutup
                        foreach (var at in Enum.GetValues<Page>().Where(x => x != Page.Setup))
                        {
                            main.SelectedPage = at;
                            idle();
                            var chosen = Descendants(window.Menu).OfType<RadioButton>().Where(b => b.IsChecked == true).Select(b => b.ToolTip ?? b.Content).ToList();
                            if (tabs.SelectedIndex != (int)at || chosen.Count != 1)
                                Ok(false, "menu menandai halaman " + at + ": " + string.Join(", ", chosen));
                            draw(new[] { "proyek", "setelan", "vm", "konsol", "sistem", "panduan" }[(int)at] + "-" + width + "x" + height + ".png", body, width);
                            if (at == Page.Projects && width == 1180) // isinya baru ada setelah halamannya digambar
                                ProjectMenus(main, body, idle, Path.Combine(dir, theme));
                        }
                    }
                    main.Settings.Update.Read = _ => System.Threading.Tasks.Task.FromResult(new Version(9, 0, 0));
                    main.Settings.Update.CheckNow().GetAwaiter().GetResult();
                    main.SelectedPage = Page.Settings;
                    idle();
                    draw("pengingat.png", body, 980);
                    var row = (FrameworkElement)window.FindName("UpdateRow");
                    bool seen = row.Visibility == Visibility.Visible;
                    main.Settings.Update.LaterCommand.Execute(null);
                    idle();
                    if (!seen || row.Visibility == Visibility.Visible)
                        Ok(false, theme + "baris pengingat mengikuti tombol Nanti");
                    File.Delete(Path.Combine(dir, "pembaruan.json"));
                    main.Settings.Update.Forget();
                    main.SelectedPage = Page.Guide;
                    foreach (var section in main.Guide.Sections.ToList())
                    {
                        main.Guide.Open(section.Key);
                        idle();
                        draw("panduan-" + section.Key + ".png", body, 980);
                        var copies = Shown(body).OfType<Wpf.Ui.Controls.Button>().Count(b => Equals(b.Content, VmControl.T.Copy) && b.CommandParameter is string);
                        if (copies != section.Blocks.Count(b => b.Command != null))
                            Ok(false, "Panduan, " + section.Key + ": tiap perintah punya tombol Salin, " + copies);
                    }
                    main.Guide.Open("mulai");
                    main.SelectedPage = Page.Settings;
                    main.Settings.ShowAdvanced = true;
                    main.Settings.ReleasesUrl = "https://contoh.id/rilis";
                    draw("setelan-lanjutan.png", body, 1180); // menyusun isinya, supaya bisa digulir
                    for (var opened = System.Diagnostics.Stopwatch.StartNew(); opened.ElapsedMilliseconds < 600;) // sampai animasinya selesai
                        idle();
                    var scroll = (ScrollViewer)((UserControl)((TabItem)tabs.Items[(int)Page.Settings]).Content).Content;
                    scroll.ScrollToEnd();
                    idle();
                    draw("setelan-lanjutan.png", body, 1180);
                    main.Settings.ReleasesUrl = null;
                    idle();
                    scroll.ScrollToEnd();
                    idle();
                    draw("setelan-tanpa-rilis.png", body, 1180);
                    scroll.ScrollToHome();
                    main.Settings.ShowAdvanced = false;
                    main.SelectedPage = Page.Projects;
                    var status = main.App.Status;
                    var end = new TaskCompletionSource();
                    var job = main.App.Run("Toko", async ct => { main.App.LogOutput("Container toko-web  Starting"); await end.Task; });
                    main.App.ToggleDetailsCommand.Execute(null);
                    idle();
                    draw("sibuk.png", body, 980);
                    ProjectMenus(main, body, idle, null);
                    main.App.ToggleDetailsCommand.Execute(null);
                    end.SetException(new Exception("service \"toko-db\" didn\u0027t complete successfully: exit 1"));
                    while (!job.IsCompleted)
                        idle();
                    main.App.ShowStatus(status);
                    idle();
                    draw("gagal.png", body, 980);
                    main.App.DismissFailureCommand.Execute(null);
                    ProjectStates(main, p, (name) => { idle(); draw(name, body, 980); });
                    var ask = new AskWindow(VmControl.T.AskDeleteContainers("Toko"), VmControl.T.DeleteContainers, null, true);
                    var question = (FrameworkElement)ask.Content;
                    ask.Content = null;
                    draw("tanya.png", question, 480);
                    var choices = Descendants(question).OfType<Wpf.Ui.Controls.Button>().Where(b => b.Content is string).ToList();
                    Ok(choices.Count == 2 && Equals(choices[0].Content, VmControl.T.DeleteContainers) && !choices[0].IsDefault && !choices[0].IsCancel && Equals(choices[1].Content, VmControl.T.Cancel) && choices[1].IsDefault && choices[1].IsCancel,
                        "dialog: Enter dan Esc berarti Batal: " + string.Join(", ", choices.Select(b => b.Content)));
                    var many = new AskWindow(VmControl.T.AskDeleteInWindows(12, "Toko", "a.php, b.php, c.php"), VmControl.T.DeleteInWindows, VmControl.T.SendBackToVm, true);
                    var long2 = (FrameworkElement)many.Content;
                    many.Content = null;
                    draw("tanya-hapus-windows.png", long2, 480);
                    ConnectPictures(main, draw, idle);
                    var edit = new ProjectWindow(new ProjectEditViewModel(config, p, app.Dialogs));
                    var form = (FrameworkElement)edit.Content;
                    edit.Content = null;
                    form.DataContext = edit.DataContext;
                    draw("ubah.png", form, 640);
                    var edited = (ProjectEditViewModel)edit.DataContext;
                    edited.Ports = "80";
                    edited.SaveCommand.Execute(null);
                    for (var opened = System.Diagnostics.Stopwatch.StartNew(); opened.ElapsedMilliseconds < 600;) // sampai animasinya selesai
                        idle();
                    draw("ubah-lain.png", form, 640);
                    Ok(edited.ShowMore && Shown(form).OfType<TextBox>().Any(b => b.Text == "80"), "Ubah proyek: port yang salah langsung terlihat");
                    if (window.Tabs.Items.OfType<TabItem>().Any(t => t.Content is SetupViewModel) || Descendants(body).OfType<SetupPage>().Any())
                        Ok(false, "VM sudah ada: halaman Siapkan tidak dibuat");
                }
            }
            foreach (var look in new[] { Wpf.Ui.Appearance.ApplicationTheme.Light, Wpf.Ui.Appearance.ApplicationTheme.Dark })
                foreach (var language in new[] { Language.English, Language.Indonesian })
                {
                    Look.Use(look);
                    Lang.Use(language);
                    theme = Lang.Code(language) + "-" + (look == Wpf.Ui.Appearance.ApplicationTheme.Dark ? "gelap-" : "terang-");
                    SetupPictures(dir, look, draw);
                }
            TabOrder(config, true, (Page.Projects, VmControl.T.Run), (Page.Settings, VmControl.T.Save), (Page.Vm, VmControl.T.VmTerminal), (Page.Console, VmControl.T.Run), (Page.System, VmControl.T.ReloadList), (Page.Guide, VmControl.T.Copy));
            TabOrder(EmptyLaptop(Path.Combine(dir, "kosong-" + Guid.NewGuid().ToString("N").Substring(0, 8))), false, (Page.Setup, VmControl.T.SetUp), (Page.Guide, VmControl.T.Copy));
            Ok(nameless.Count == 0, "semua tombol tanpa tulisan dan isi daftar punya nama untuk pembaca layar" + string.Concat(nameless.Distinct().Select(t => "\n        " + t)));
            Ok(faint.Count == 0 && read > 1000, "kontras " + read + " tulisan minimal 4,5 : 1" + string.Concat(faint.GroupBy(t => t.Split(" di ")[0] + t.Split(": ")[0][^9..]).Select(g => "\n        " + g.Count() + "x " + g.First())));
            Ok(dark.Count == 0, "tidak ada tulisan gelap di tema gelap" + string.Concat(dark.Distinct().Select(t => "\n        " + t)));
            Ok(cut.Count == 0, "tidak ada tulisan tombol yang terpotong" + string.Concat(cut.Distinct().Select(t => "\n        " + t)));
            Ok(bindings.Text.Length == 0, "jendela dan halaman tergambar, semua binding menemukan datanya " + bindings.Text);
        });
    }

    /// <summary>Jendela Hubungkan: kosong, siap dijalankan, dan bermasalah.</summary>
    static void ConnectPictures(MainViewModel main, Action<string, FrameworkElement, double> draw, Action idle)
    {
        var root = TempDir(); // di luar folder Toko
        void folder(string name, string compose)
        {
            Directory.CreateDirectory(Path.Combine(root, name));
            File.WriteAllText(Path.Combine(root, name, "compose.yaml"), compose);
            File.WriteAllText(Path.Combine(root, name, ".env.example"), "");
        }
        folder("Gudang", "services:\n  web:\n    ports: [\"28000:80\", \"28002:81\"]\n  db:\n    image: a\n");
        folder("Rusak", "web:\n");
        var owner = new ProjectConfig { Name = "Kantor", VmDir = "/home/dev/kantor", WindowsDir = Path.Combine(root, "Kantor"), PortSets = [new PortSet { Files = "x", Asked = [28000] }] };
        main.App.Config.Projects.Add(owner);
        foreach (var (name, pick) in new[] { ("hubungkan.png", null), ("hubungkan-siap.png", "Gudang"), ("hubungkan-rusak.png", "Rusak"), ("hubungkan-cari.png", "") })
        {
            var connect = new ConnectViewModel(main.App);
            var w = new ConnectWindow(connect);
            var body = (FrameworkElement)w.Content;
            w.Content = null;
            body.DataContext = connect;
            if (pick == "")
            {
                ((FakeDialogs)main.App.Dialogs).Folder = root;
                connect.ScanCommand.Execute(null);
            }
            else if (pick != null)
                _ = connect.Choose(Path.Combine(root, pick));
            while (connect.Loading?.IsCompleted == false)
                idle();
            if (connect.HasFound)
                connect.Found[0].IsChecked = true;
            idle();
            draw(name, body, 640);
        }
        main.App.Config.Projects.Remove(owner);
        Directory.Delete(root, true);
    }

    /// <summary>Kelima keadaan halaman Siapkan, di jendela terkecil.</summary>
    static void SetupPictures(string dir, Wpf.Ui.Appearance.ApplicationTheme look, Action<string, FrameworkElement, double> draw)
    {
        var work = Path.Combine(dir, "siapkan-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        var config = EmptyLaptop(work);
        var main = new MainViewModel(new AppState(config, new FakeDialogs()), new Autostart(Path.Combine(dir, "uji.lnk")));
        var window = new MainWindow(main);
        Look.Use(look);
        var body = (FrameworkElement)window.Content;
        window.Content = null;
        body.DataContext = main;
        body.Height = 560 - 32;
        Action idle = () => window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        void picture(string name)
        {
            idle();
            draw(name, body, 980);
        }
        picture("siapkan-awal.png");
        var menu = Shown(window.Menu).OfType<RadioButton>().Select(b => b.Content).ToList();
        Ok(menu.SequenceEqual(new object[] { VmControl.T.SetupMenu, VmControl.T.GuideMenu }) && Shown(body).OfType<SetupPage>().Count() == 1, "menu hanya berisi Siapkan dan Panduan: " + string.Join(", ", menu));
        config.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko" });
        main.App.RaiseRefreshed();
        picture("siapkan-disk-hilang.png");
        config.Projects.Clear();
        void job(Action<IProgress<(SetupStep Step, string Text)>> steps, string during, string after)
        {
            var end = new TaskCompletionSource();
            Exception error = null;
            main.Setup.Work = async (p, ct) =>
            {
                steps(p);
                using (ct.Register(() => end.TrySetCanceled()))
                    await end.Task;
                if (error != null)
                    throw error;
            };
            var run = main.Setup.RunCommand.ExecuteAsync(null);
            picture(during);
            if (after == "siapkan-gagal.png")
                error = new Exception(VmControl.T.DockerNotInstalled("E: Failed to fetch https://download.docker.com/linux/ubuntu"));
            if (after == "siapkan-berhenti.png")
                main.App.CancelCommand.Execute(null);
            end.TrySetResult();
            while (!run.IsCompleted)
                idle();
            picture(after);
            if (after == "siapkan-gagal.png")
            {
                var again = (FrameworkElement)Shown(body).OfType<FrameworkElement>().First(x => x.Name == "BtnSetup");
                var view = Above(again).OfType<ScrollViewer>().First();
                Ok(again.TransformToAncestor(view).Transform(new Point(0, again.ActualHeight)).Y <= view.ActualHeight, "Coba lagi terlihat di jendela terkecil dengan rincian terbuka");
            }
        }
        job(p => { p.Report((SetupStep.Check, "x")); p.Report((SetupStep.Check, VmControl.T.MemoryLow(7.8, 16))); p.Report((SetupStep.Download, VmControl.T.DownloadedPart(37, 222, 600))); }, "siapkan-unduh.png", "siapkan-berhenti.png");
        main.App.ToggleDetailsCommand.Execute(null);
        job(p => { p.Report((SetupStep.Install, VmControl.T.InstallingDocker)); main.Setup.Now = () => DateTime.UtcNow.AddMinutes(4); main.Setup.Tick(); }, "siapkan-pasang.png", "siapkan-gagal.png");
        main.App.ToggleDetailsCommand.Execute(null);
        job(p => p.Report((SetupStep.Verify, "x")), "siapkan-coba.png", "siapkan-selesai.png");
        main.App.Shutdown();
        Directory.Delete(work, true);
    }

    /// <summary>Halaman Proyek pada keadaan lain, supaya tombolnya ikut diperiksa muat atau tidak.</summary>
    static void ProjectStates(MainViewModel main, ProjectConfig p, Action<string> draw)
    {
        var status = main.App.Status;
        p.Url = "http://127.0.0.1:8000";
        main.App.ShowStatus(S(In("toko", "toko-web", "running"), In("toko", "toko-db", "running")));
        draw("satu-alamat.png");
        p.Ports = "8001";
        main.App.ShowStatus(main.App.Status);
        draw("dua-alamat.png");
        main.App.ShowStatus(S(In("toko", "toko-web", "running"), In("toko", "toko-db", "exited")));
        draw("sebagian.png");
        main.Projects.SelectKey("c:toko-web");
        draw("container.png");
        main.Projects.SelectKey("p:Toko");
        PortState bad(int port, string by) => new PortState(port, false, VmControl.T.PortTaken(port, by));
        var web = In("toko", "toko-web", "running");
        web.Ports = "0.0.0.0:8000->80/tcp";
        var db = In("toko", "toko-db", "running");
        db.Ports = "0.0.0.0:3307->3306/tcp, 0.0.0.0:6379->6379/tcp, 0.0.0.0:5432->5432/tcp";
        p.Ports = "";
        main.App.ShowPorts(new List<PortState> { bad(3307, "mysqld") });
        main.App.ShowStatus(S(web, db));
        draw("satu-port.png");
        main.App.ShowPorts(new List<PortState> { bad(3307, "mysqld"), bad(6379, "redis-server") });
        main.App.ShowStatus(main.App.Status);
        draw("dua-port.png");
        main.Projects.TogglePortProblemsCommand.Execute(null);
        draw("dua-port-rinci.png");
        main.App.ShowPorts(new List<PortState> { new PortState(8000, true, null, 8001) { Holder = "httpd" }, new PortState(3307, true, null, 3308) });
        main.App.ShowStatus(main.App.Status);
        draw("port-beralih.png");
        p.PortMap = new();
        main.App.ShowPorts(new List<PortState>());
        main.App.ShowStatus(new VmStatus());
        draw("docker-mati.png");
        main.App.ShowStatus(new VmStatus { VmRunning = true, SshOk = true });
        draw("docker-bermasalah.png");
        main.App.Config.Projects.Remove(p);
        main.App.ShowStatus(new VmStatus());
        draw("kosong.png");
        main.App.Config.Projects.Add(p);
        p.Url = p.Ports = "";
        main.App.ShowStatus(status);
    }

    static ContextMenu MenuOf(FrameworkElement body, string button)
    {
        var b = Descendants(body).OfType<Button>().First(x => x.Name == button);
        b.ContextMenu.DataContext = b.DataContext; // sama seperti DropDown saat ditekan
        return b.ContextMenu;
    }

    /// <summary>Isi menu proyek dan container.</summary>
    /// <param name="file">Awal nama gambarnya, atau null saat ada pekerjaan berjalan.</param>
    static void ProjectMenus(MainViewModel main, FrameworkElement body, Action idle, string file)
    {
        var menu = MenuOf(body, "ProjectMore");
        idle();
        var items = menu.Items.OfType<MenuItem>().ToList();
        string text(IEnumerable<MenuItem> list) => string.Join(", ", list.Select(i => i.Header));
        if (file == null)
        {
            var open = items.Where(i => i.IsEnabled).ToList();
            if (text(open) != VmControl.T.Terminal + ", " + VmControl.T.OpenRecovery || items.Any(i => !i.IsEnabled && !VmControl.T.WaitForJob.Equals(i.ToolTip)))
                Ok(false, "menu proyek saat sibuk: hanya yang membaca yang bisa dipakai, sisanya menyebut alasannya: " + text(open) + " | " + string.Join(", ", items.Select(i => i.ToolTip)));
            return;
        }
        var groups = new List<List<MenuItem>> { new List<MenuItem>() };
        foreach (var i in menu.Items)
            if (i is MenuItem m)
                groups[^1].Add(m);
            else
                groups.Add(new List<MenuItem>());
        var got = string.Join(" | ", groups.Select(text));
        var want = Lang.Current == Language.Indonesian
            ? "Terminal, Build ulang, Sinkronkan sekarang, Ubah proyek | Ambil folder dependensi, Buka folder cadangan | Ganti file di VM dengan versi Windows, Hapus container, Lepas dari daftar"
            : "Terminal, Rebuild, Sync now, Edit project | " + VmControl.T.CopyDependencies + ", " + VmControl.T.OpenRecovery + " | Replace files in the VM with the Windows version, " + VmControl.T.DeleteContainers + ", " + VmControl.T.RemoveFromList;
        Ok(got == want, "menu proyek: " + got);
        var red = ((SolidColorBrush)Application.Current.FindResource("SystemFillColorCriticalBrush")).Color;
        bool isRed(MenuItem i) => i.Foreground is SolidColorBrush b && b.Color == red;
        Ok(groups[^1].All(isRed) && !groups.SkipLast(1).SelectMany(g => g).Any(isRed), "hanya kelompok terakhir yang merah");
        Ok(items.All(i => i.IsEnabled && i.Command != null && ToolTipService.GetShowOnDisabled(i)), "semua isi menu proyek bisa dipakai");
        Picture(menu, file + "menu-proyek.png");
        main.Projects.SelectKey("c:toko-web");
        idle();
        var one = MenuOf(body, "ContainerMore");
        idle();
        Ok(text(one.Items.OfType<MenuItem>()) == VmControl.T.Delete && isRed((MenuItem)one.Items[0]), "menu container: " + text(one.Items.OfType<MenuItem>()));
        main.Projects.SelectKey("p:Toko");
        idle();
    }

    static void Picture(FrameworkElement x, string file)
    {
        x.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        x.Arrange(new Rect(x.DesiredSize));
        x.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)x.ActualWidth + 40, (int)x.ActualHeight + 40, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(x);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(file);
        png.Save(output);
    }

    /// <summary>Tanpa yang tersembunyi: ukurannya bisa sisa dari saat terakhir tampil.</summary>
    static IEnumerable<DependencyObject> Shown(DependencyObject d) =>
        Descendants(d).Where(x => Above(x).Prepend(x).OfType<UIElement>().All(e => e.Visibility == Visibility.Visible));

    static IEnumerable<DependencyObject> Above(DependencyObject d)
    {
        while ((d = VisualTreeHelper.GetParent(d)) != null)
            yield return d;
    }

    /// <summary>Tombol yang membuka browser dan Remote Desktop.</summary>
    static void RunLinks(string dir)
    {
        Directory.CreateDirectory(dir);
        OnUiThread(3, () => OpenApp(UiConfig(dir, "vmc-ui"), dir, "", t => t.RunLinks()));
    }

    /// <summary>Stop, Start, dan Restart VM sungguhan.</summary>
    static void RunPower(string dir)
    {
        Directory.CreateDirectory(dir);
        var autoStart = AppConfig.Load(AppConfig.DefaultPath()).Projects.ToDictionary(p => p.Name, p => p.AutoStart);
        var c = UiConfig(dir, "vmc-ui");
        c.Projects.RemoveAll(p => !autoStart.ContainsKey(p.Name));
        foreach (var p in c.Projects)
            p.AutoStart = autoStart[p.Name];
        OnUiThread(40, () => OpenApp(c, dir, "", t => t.RunPower()));
    }

    static void OnUiThread(int minutes, Action action)
    {
        var thread = new Thread(() => action()) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Ok(thread.Join(TimeSpan.FromMinutes(minutes)), "uji tampilan selesai sebelum " + minutes + " menit");
    }

    /// <summary>Salinan pengaturan pengguna. Sinkronisasi dimatikan supaya file proyek asli di VM tidak berubah.</summary>
    static AppConfig UiConfig(string dir, string name)
    {
        var user = AppConfig.DefaultPath();
        var path = Path.Combine(dir, "config.json");
        File.Delete(path);
        File.Delete(Path.Combine(dir, "app.log"));
        if (File.Exists(user))
            File.Copy(user, path);
        var c = AppConfig.Load(path);
        c.DockerTunnel = false;
        c.Notify = false;
        foreach (var p in c.Projects)
        {
            p.AutoSync = false;
            p.AutoStart = false;
        }
        c.Projects.Add(new ProjectConfig { Name = name, WindowsDir = dir, VmDir = "/home/" + c.User + "/" + name, AutoSync = false });
        c.Save();
        return c;
    }

    static void OpenApp(AppConfig config, string dir, string trial, Action<UiTest> run)
    {
        try
        {
            var app = Program.CreateApplication();
            var bindings = new BindingErrors();
            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(bindings);
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
            var parts = Program.Open(app, config, false);
            run(new UiTest(parts, dir, trial));
            app.Run();
            var errors = bindings.Text.ToString();
            Ok(errors.Length == 0, "semua binding XAML menemukan datanya " + errors);
        }
        catch (Exception e) { Ok(false, "aplikasi terbuka: " + e); }
    }

    class BindingErrors : TraceListener
    {
        public readonly StringBuilder Text = new StringBuilder();
        public override void Write(string message) => Text.Append(message);
        public override void WriteLine(string message) => Text.AppendLine(message);
    }

    partial class UiTest
    {
        readonly MainWindow w;
        readonly MainViewModel main;
        readonly AppState app;
        readonly Action quit;
        readonly string dir, trial;

        public UiTest(Program.Parts parts, string dir, string trial)
        {
            w = parts.Window;
            main = parts.Main;
            app = main.App;
            quit = parts.Quit;
            this.dir = dir;
            this.trial = trial;
        }

        public async void Run()
        {
            try
            {
                Ok(await Until(40, () => app.Loaded && app.Status.DockerOk), "status VM terbaca");
                var project = app.Config.Projects.FirstOrDefault(p => app.ContainersOf(p).Any(c => c.Running));
                Ok(project != null, "ada proyek yang sedang berjalan");
                Ok(await Until(10, () => main.Projects.SelectedKey == NavRow.KeyOf(app.Config.Projects[0])), "proyek pertama terpilih otomatis");
                if (project != null)
                    await Projects(project);
                await TrialProject();
                await TrialContainer();
                await AllTerminals();
                await Open(Page.Projects);
                await RemoveContainers();
                await SaveProject();
                await EditWindow();
                Autostart();
                await VmPage();
                await ConsolePage();
                await DockerMenu();
                await SystemPage();
                await ServiceButtons();
                await SettingsPage();
                await SnapshotWhileRunning();
                await Locking();
                Ok(!app.Activity.Text.Contains("Kesalahan:"), "tidak ada kesalahan yang tercatat di Aktivitas");
            }
            catch (Exception e) { Ok(false, "uji tampilan berhenti: " + e); }
            finally { await Finish(); }
        }

        async Task Finish()
        {
            if (app.IsBusy)
                app.CancelCommand.Execute(null);
            await Until(60, () => !app.IsBusy);
            quit();
        }

        // ---------- alat bantu ----------

        static async Task<bool> Until(int seconds, Func<bool> ok)
        {
            for (int i = 0; i < seconds * 5 && !ok(); i++)
                await Task.Delay(200);
            return ok();
        }

        static IEnumerable<T> Find<T>(DependencyObject d) where T : DependencyObject
        {
            if (d is T)
                yield return (T)d;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
                foreach (var x in Find<T>(VisualTreeHelper.GetChild(d, i)))
                    yield return x;
        }

        static bool Clickable(Button b) => b.IsEnabled && b.IsVisible;

        /// <summary>Menekan tombol seperti pengguna, termasuk Command-nya.</summary>
        static async Task Press(Button b)
        {
            ((IInvokeProvider)new ButtonAutomationPeer(b)).Invoke();
            await Task.Delay(300);
        }

        UIElement Body(Page page) => (UIElement)((TabItem)w.Tabs.Items[(int)page]).Content;

        /// <summary>Tombol di dalam satu halaman. Beberapa halaman punya tombol dengan tulisan yang sama.</summary>
        Button ButtonOn(Page page, string label) => Find<Button>(Body(page)).First(b => b.IsVisible && label.Equals(b.Content));

        async Task PressAndWait(Page page, string label)
        {
            await Task.Delay(300);
            await Press(ButtonOn(page, label));
            await Until(60, () => !app.IsBusy);
        }

        /// <summary>Memilih isi menu ⋯ proyek atau container seperti pengguna.</summary>
        async Task ChooseFrom(string button, string label)
        {
            var b = Find<Button>(Body(Page.Projects)).First(x => x.Name == button);
            Ok(Clickable(b), "menu " + button + " bisa dibuka");
            await Press(b);
            var item = b.ContextMenu.Items.OfType<MenuItem>().First(i => label.Equals(i.Header));
            if (!item.IsEnabled || !b.ContextMenu.IsOpen)
                Ok(false, label + " di menu bisa dipilih: " + item.ToolTip);
            ((IInvokeProvider)new MenuItemAutomationPeer(item)).Invoke();
            b.ContextMenu.IsOpen = false;
            await Task.Delay(300);
        }

        async Task ChooseAndWait(string label)
        {
            await Task.Delay(300);
            await ChooseFrom("ProjectMore", label);
            await Until(60, () => !app.IsBusy);
        }

        bool Visible(string label) => Find<Button>(Body(Page.Projects)).Any(b => b.IsVisible && label.Equals(b.Content));

        async Task Open(Page page)
        {
            main.SelectedPage = page;
            await Task.Delay(300);
        }

        async Task Shot(string file)
        {
            await Task.Delay(500);
            var root = (FrameworkElement)w.Content;
            var area = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            var visual = new DrawingVisual();
            using (var c = visual.RenderOpen())
            {
                c.DrawRectangle((Brush)w.FindResource("SolidBackgroundFillColorBaseBrush"), null, area); // latar jendelanya tembus pandang (Mica)
                c.DrawRectangle(new VisualBrush(root), null, area);
            }
            var bitmap = new RenderTargetBitmap((int)area.Width, (int)area.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var f = File.Create(Path.Combine(dir, file)))
                png.Save(f);
        }

        // ---------- halaman Proyek ----------

        async Task Projects(ProjectConfig project)
        {
            var page = main.Projects;
            var log = page.Log;
            var list = Find<ListBox>(w).First(l => l.Name == "LogList");
            var containers = app.ContainersOf(project);

            page.SelectKey(NavRow.KeyOf(project));
            Ok(await Until(30, () => log.Lines.Count > 5), "log gabungan proyek: " + log.Lines.Count + " baris");
            // Port bisa sedang dipegang VM Control milik pengguna; maka yang tampil penjelasannya.
            Func<PortRow, bool> drawn = p => p.Url != null ? Find<Button>(w).Any(x => x.IsVisible && Equals(x.Content, p.Text)) : Find<TextBox>(w).Any(x => x.IsVisible && x.Text == p.Text);
            Ok(page.Ports.Count > 0 && await Until(10, () => page.ShownPorts.All(drawn)) && (page.PortSummary == "" || Find<TextBlock>(w).Any(x => x.IsVisible && x.Text == page.PortSummary)) && (page.OpenLinks.Count == 0 || Find<Button>(Body(Page.Projects)).Any(b => b.IsVisible && b.Content is string t && t.StartsWith("Buka"))), "port proyek tampil: " + string.Join(", ", page.Ports.Select(p => p.Problem ?? p.Url ?? p.Text)));
            await Shot("project-log.png");

            var container = containers.First(c => c.Running);
            page.SelectKey(NavRow.KeyOf(container));
            Ok(await Until(30, () => log.Lines.Count > 5), "log container " + container.Name + ": " + log.Lines.Count + " baris");
            await Shot("container-log.png");
            await LogScrolling(log, list);

            page.SelectedTab = ProjectsViewModel.InfoTab;
            Ok(await Until(30, () => page.Info != null && page.Info.Count > 8), "info container");
            Ok(!log.Streaming, "log dihentikan saat tidak dilihat");
            await Shot("container-info.png");

            // Port yang tidak bentrok dengan VM Control milik pengguna, misalnya Portainer.
            var web = app.Status.Containers.FirstOrDefault(c => c.Running && DockerPorts.Parse(c.Ports).Any(p => app.Web.Of(p.Port) is WebKind.Http or WebKind.Https));
            if (web != null)
            {
                page.SelectKey(NavRow.KeyOf(web));
                Ok(await Until(10, () => page.Ports.Any(p => p.Url != null) && page.ShownPorts.All(drawn)), "tombol port web: " + string.Join(", ", page.Ports.Select(p => p.Url ?? p.Text)));
                await Shot("port-button.png");
            }

            page.SelectKey(NavRow.KeyOf(project));
            page.SelectedTab = ProjectsViewModel.UsageTab;
            Ok(await Until(30, () => page.Usage != null && page.Usage.Count == containers.Count(c => c.Running)), "pemakaian tiap container");
            await Shot("project-stats.png");

            page.Search = trial;
            bool found = page.Rows.Any(r => r.Key == "c:" + trial) && page.Rows.All(r => r.Key != NavRow.KeyOf(project));
            page.Search = "";
            Ok(found, "pencarian container");
            var row = page.Rows.First(r => r.Key == NavRow.KeyOf(project));
            page.ToggleCommand.Execute(row);
            int closed = page.Rows.Count;
            page.ToggleCommand.Execute(row);
            Ok(page.Rows.Count - closed == containers.Count && page.SelectedRow == row, "melipat proyek, pilihan tetap");
        }

        static async Task LogScrolling(LogViewModel log, ListBox list)
        {
            var sv = (ScrollViewer)list.Template.FindName("sv", list);
            Ok(sv.VerticalOffset + sv.ViewportHeight >= sv.ExtentHeight - 2, "log berada di baris terakhir");
            log.Follow = false;
            sv.ScrollToVerticalOffset(0);
            await Task.Delay(300);
            log.Receive(log.Generation, "\x1b[31mERROR contoh-uji baris merah");
            log.Receive(log.Generation - 1, "log lama yang harus diabaikan");
            await Task.Delay(700);
            Ok(sv.VerticalOffset < 5, "log tidak melompat saat dibaca");
            Ok(!log.Lines.Any(l => l.Text.StartsWith("log lama")), "baris dari log sebelumnya diabaikan");
            sv.ScrollToEnd();
            await Task.Delay(300);
            Ok(log.Follow, "mengikuti lagi setelah digulir ke bawah");
            log.Search = "contoh-uji";
            await Task.Delay(300);
            Ok(log.Lines.Count == 1 && log.Lines[0].Level == LogLevel.Error && list.Items.Count == 1, "pencarian log");
            log.Search = "";
        }

        async Task TrialProject()
        {
            var project = app.Config.Projects.First(p => p.Name == trial);
            Func<int> running = () => app.ContainersOf(project).Count(c => c.Running);
            main.Projects.SelectKey(NavRow.KeyOf(project));
            main.Projects.SelectedTab = ProjectsViewModel.LogTab;
            await PressAndWait(Page.Projects, "Jalankan");
            Ok(running() == 1, "proyek, Jalankan: " + app.StatusText);
            await PressAndWait(Page.Projects, "Stop");
            Ok(running() == 0, "proyek, Stop: " + app.StatusText);
            await Task.Delay(300);
            Ok(Visible("Jalankan") && !Visible("Restart") && !Visible("Stop"), "proyek berhenti: hanya Jalankan");
            await ChooseAndWait("Build ulang");
            Ok(running() == 1, "proyek, Build ulang: " + app.StatusText);
            await PressAndWait(Page.Projects, "Restart");
            Ok(running() == 1 && app.StatusText.EndsWith("selesai"), "proyek, Restart: " + app.StatusText);
        }

        async Task TrialContainer()
        {
            var log = main.Projects.Log;
            Func<bool> running = () => app.Status.Containers.Any(c => c.Name == trial && c.Running);
            main.Projects.SelectKey("c:" + trial);
            Ok(await Until(30, () => log.Total > 0), "log container sementara");
            await PressAndWait(Page.Projects, "Stop");
            Ok(!running() && !log.Streaming && log.Total > 0, "container, Stop: log selesai dan tetap tampil");
            Ok(Visible("Start") && !Visible("Stop"), "container berhenti: Start menggantikan Stop");
            foreach (var label in new[] { "Start", "Restart" })
            {
                await PressAndWait(Page.Projects, label);
                Ok(running() && await Until(30, () => log.Streaming && log.Total > 0), "container, " + label + ": log tersambung lagi");
            }
        }

        /// <summary>Membuka jendela Tambah/Ubah tanpa menyimpan.</summary>
        async Task EditWindow()
        {
            var p = app.Config.Projects[0];
            var edit = new ProjectEditViewModel(app.Config, p, app.Dialogs);
            var d = new ProjectWindow(edit) { Owner = w, Icon = w.Icon };
            d.Show();
            await Task.Delay(400);
            var texts = Find<TextBox>(d).Select(b => b.Text).ToList();
            Ok(d.Title == "Ubah " + p.Name && texts.Contains(p.Name) && texts.Contains(p.WindowsDir) && !Find<TextBox>(d).Any(b => b.IsVisible && b.Text == p.VmDir), "jendela Ubah terisi, Pengaturan lain tertutup");
            edit.ShowMore = true;
            Ok(await Until(5, () => Find<TextBox>(d).Any(b => b.IsVisible && b.Text == p.VmDir)), "Pengaturan lain memperlihatkan sisanya");
            Ok(await Until(5, () => d.Top + d.ActualHeight <= SystemParameters.WorkArea.Bottom + 1), "tombol Simpan tetap di dalam layar");
            var before = Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme();
            Look.Use(Wpf.Ui.Appearance.ApplicationTheme.Dark);
            await Task.Delay(300);
            var marks = Descendants(d).OfType<Wpf.Ui.Controls.TitleBarButton>().Where(b => b.IsVisible).Select(b => (b.RenderButtonsForeground as System.Windows.Media.SolidColorBrush)?.Color).ToList();
            Look.Use(before);
            Ok(marks.Count > 0 && marks.All(c => c?.R > 200), "tema gelap: tombol tutup jendela terlihat: " + string.Join(", ", marks));
            edit.Name = "";
            await Press(Find<Button>(d).First(b => "Simpan".Equals(b.Content)));
            Ok(edit.Result == null && !string.IsNullOrEmpty(edit.Error), "jendela Ubah menolak nama kosong");
            d.Close();
        }

        // ---------- halaman lain ----------

        void Autostart()
        {
            var lnk = Path.Combine(dir, "uji.lnk");
            File.Delete(lnk);
            var a = new Autostart(lnk) { Enabled = true };
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            Ok((string)shell.CreateShortcut(lnk).TargetPath == Environment.ProcessPath, "shortcut autostart menunjuk aplikasi ini");
            a.Enabled = false;
            Ok(!File.Exists(lnk), "shortcut autostart bisa dilepas");
        }

        async Task VmPage()
        {
            await Open(Page.Vm);
            main.Vm.SelectedTab = 1;
            Ok(await Until(15, () => main.Vm.SystemLog.Text.Length > 100), "log booting terbaca");
            await Shot("vm-log.png");
            main.Vm.SelectedTab = 0;
            await Shot("vm.png");
        }

        async Task ConsolePage()
        {
            await Open(Page.Console);
            main.Console.Input = "id; uname -r";
            main.Console.AsRoot = true;
            await PressAndWait(Page.Console, "Jalankan");
            Ok(main.Console.Output.Text.Contains("uid=0"), "konsol sebagai root");
            await Shot("console.png");
        }

        /// <summary>Hanya dibuka dan dibaca. Yang benar-benar mematikan VM diuji oleh RunPower.</summary>
        async Task DockerMenu()
        {
            await Press(w.BtnMore);
            var items = w.BtnMore.ContextMenu.Items.OfType<MenuItem>().Where(i => i.IsVisible).ToList();
            Ok(w.BtnMore.ContextMenu.IsOpen && string.Join(", ", items.Select(i => i.Header)) == "Matikan, Nyalakan ulang" && items.All(i => i.IsEnabled), "menu Docker saat menyala: " + string.Join(", ", items.Select(i => i.Header)));
            w.BtnMore.ContextMenu.IsOpen = false;
            Ok(app.Status.DockerOk && main.Head.State is DockerState.Ready or DockerState.Attention, "judul di atas: " + main.Head);
        }

        async Task SystemPage()
        {
            await Open(Page.System);
            var page = main.System;
            Ok(await Until(20, () => page.Services != null && page.Services.Count > 5), "daftar layanan");
            var buttons = Find<Button>(Body(Page.System)).Where(b => b.Content is string).ToList();
            Ok(buttons.Count == 8 && buttons.Count(b => b.IsEnabled) == 4, "tombol layanan menunggu pilihan");
            // Layanan yang dipakai aplikasi ini harus ditolak, jadi aman ditekan.
            page.Selected = page.Services.First(s => s.Name == "ssh");
            Ok(await Until(5, () => buttons.All(b => b.IsEnabled)), "tombol layanan aktif setelah dipilih");
            if (SystemService.ControlsVm("ssh"))
                await Press(ButtonOn(Page.System, "Stop"));
            Ok(!app.IsBusy && app.StatusText.StartsWith("Layanan ini dipakai"), "Stop pada layanan SSH ditolak");
            await Shot("system.png");
        }

        async Task SettingsPage()
        {
            await Open(Page.Settings);
            Ok(main.Settings.Cpus == app.Config.Cpus.ToString() && main.Settings.MemoryGb == (app.Config.MemoryMb / 1024.0).ToString("0.##", Lang.Culture), "setelan terisi");
            await Shot("settings.png");
        }

        // ---------- penguncian ----------

        async Task Locking()
        {
            var tabs = w.Tabs;
            await Open(Page.Projects);
            await Task.Delay(1200);
            var job = app.Run("Uji kunci", ct => app.Ssh.Stream("sleep 40", false, 60, app.LogOutput, ct));
            await Task.Delay(5000);
            var window = Find<Button>(w.Bar).ToHashSet(); // kecilkan, besarkan, tutup: milik jendelanya
            Ok(Find<RadioButton>(w.Menu).All(b => b.IsEnabled), "menu tetap bisa dipakai selama proses berjalan");
            // Yang mengubah sesuatu terkunci di tiap halaman; membaca, terminal, dan pencarian tetap bisa.
            var reads = new[] { "Terminal", "Shell", "Terminal VM", "Terminal root", "Portainer", "Desktop Ubuntu", "Salin", "Muat ulang", "Lihat", "Pelajari", "Buka halaman rilis", "Periksa sekarang", "Buat laporan diagnosa", "Buka" };
            Ok(main.Setup == null && !Find<SetupPage>(w).Any(), "VM sudah ada: halaman Siapkan tidak dibuat");
            for (int i = 0; i < (int)Page.Setup; i++)
            {
                main.SelectedPage = (Page)i;
                await Task.Delay(150);
                var open = Find<Wpf.Ui.Controls.Button>(Body((Page)i)).Where(b => Clickable(b) && b.Content is string t && !reads.Contains(t) && !t.Contains(':')).Select(b => b.Content);
                Ok(!open.Any(), "halaman " + (Page)i + ": yang mengubah sesuatu terkunci " + string.Join(", ", open));
            }
            await Open(Page.Projects);
            Ok(Clickable(w.BtnCancel) && Clickable(w.BtnDetails) && !w.BusyPanel.IsVisible, "Batal dan Rincian tampil, keluarannya tertutup");
            await Press(w.BtnDetails);
            Ok(w.BusyPanel.IsVisible, "Rincian membuka keluaran");
            Ok(await Until(10, () => main.Projects.Log.Streaming && main.Projects.Log.Total > 0), "log proyek tetap mengalir selama proses berjalan");
            await Shot("lock.png");
            var start = DateTime.UtcNow;
            var pressing = Press(w.BtnCancel);
            for (int i = 0; i < 200 && app.CancelCommand.CanExecute(null); i++) // penekanannya baru diproses setelah ini
                await Task.Delay(10);
            Ok(!app.CancelCommand.CanExecute(null) && !Clickable(w.BtnCancel), "Batal tidak bisa ditekan dua kali");
            await pressing;
            await job;
            await Task.Delay(100);
            Ok((DateTime.UtcNow - start).TotalSeconds < 25, "pembatalan menghentikan proses");
            Ok(ButtonOn(Page.Projects, "Tambah").IsEnabled && !w.BtnCancel.IsVisible && !w.BusyPanel.IsVisible, "semua terbuka lagi setelah dibatalkan");
        }
    }
}
