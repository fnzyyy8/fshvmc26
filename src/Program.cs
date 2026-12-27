using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Velopack;

namespace VmControl;

/// <summary>Titik masuk aplikasi: memastikan hanya satu yang terbuka, lalu merangkai ViewModel, jendela, dan ikon tray.</summary>
static class Program
{
    static string Arg(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    public static Stream Logo() => Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico");

    [STAThread]
    static void Main(string[] args)
    {
        // Harus yang pertama: saat dipasang atau dicopot, installer menjalankan program ini sebentar tanpa jendela.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => Detach()).Run();
        var path = Path.GetFullPath(Arg(args, "--config") ?? AppConfig.DefaultPath());
        if (args.Contains(Farewell.Argument))
        {
            AskAboutData(path);
            return;
        }
        var id = CliProtocol.InstanceId(path);
        using (var mutex = new Mutex(true, "Local\\" + id, out bool first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + id + "-show"))
        {
            if (!first)
            {
                // docker.exe membuka aplikasi dengan --tray. Jika sudah terbuka, jangan mengganggu dengan menampilkan jendelanya.
                if (!args.Contains("--tray"))
                    show.Set();
                return;
            }
            try
            {
                var app = CreateApplication();
                var parts = Open(app, AppConfig.Load(path), args.Contains("--tray"), args.Contains(Autostart.LoginArgument));
                ThreadPool.RegisterWaitForSingleObject(show, (o, t) => app.Dispatcher.BeginInvoke(new Action(parts.Window.Open)), null, -1, false);
                app.Run();
                GC.KeepAlive(mutex);
            }
            catch (Exception e) { MessageBox.Show(e.Message, "VM Control", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    static void Detach()
    {
        try
        {
            // Variabelnya hanya untuk menguji installer tanpa menyentuh setelan pengguna.
            var trial = Environment.GetEnvironmentVariable("VMCONTROL_CONFIG");
            var path = trial ?? AppConfig.DefaultPath();
            var removal = new Removal(new CliInstaller(Path.GetDirectoryName(path)), trial == null ? new Autostart() : new Autostart(trial + ".lnk"));
            bool ask = removal.OwnsData(Environment.ProcessPath);
            removal.Detach(Environment.ProcessPath);
            if (ask)
                Farewell.Launch(Environment.ProcessPath, path);
        }
        catch (Exception) { } // pencopotan tetap dilanjutkan
    }

    /// <summary>Kuncinya sama dengan aplikasi, jadi VM Control lain tidak bisa dibuka selama datanya dihapus.</summary>
    static void AskAboutData(string path)
    {
        using var mutex = new Mutex(false, "Local\\" + CliProtocol.InstanceId(path));
        try
        {
            bool mine;
            try
            {
                mine = mutex.WaitOne(TimeSpan.FromSeconds(20));
            }
            catch (AbandonedMutexException) { mine = true; } // aplikasi yang dicopot dihentikan paksa oleh installer
            if (!mine || !File.Exists(path))
                return; // masih dipakai VM Control lain, atau memang belum pernah dipakai
            var config = AppConfig.Load(path);
            Lang.Use(Lang.Parse(config.Language));
            var app = CreateApplication();
            var dialogs = new Dialogs { OnNotify = (text, good) => MessageBox.Show(text, "VM Control", MessageBoxButton.OK, good ? MessageBoxImage.Information : MessageBoxImage.Warning) };
            app.Startup += async (o, e) =>
            {
                try
                {
                    await new Farewell(config, dialogs).Run();
                }
                catch (Exception x) { MessageBox.Show(x.Message, "VM Control", MessageBoxButton.OK, MessageBoxImage.Error); }
                app.Shutdown();
            };
            app.Run();
        }
        catch (Exception) { } // setelannya rusak: datanya dibiarkan
        finally { Farewell.RemoveCopy(Environment.ProcessPath); }
    }

    internal static Application CreateApplication()
    {
        // Supaya kelanjutan await kembali ke thread tampilan, termasuk yang dimulai sebelum app.Run().
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        Look.AddTo(app);
        return app;
    }

    internal record Parts(MainWindow Window, MainViewModel Main, Action Quit);

    /// <summary>Dipakai juga oleh uji tampilan di proyek tes.</summary>
    internal static Parts Open(Application app, AppConfig config, bool hidden, bool login = false)
    {
        Lang.Use(Lang.Parse(config.Language));
        var dialogs = new Dialogs();
        var main = new MainViewModel(new AppState(config, dialogs), new Autostart());
        app.DispatcherUnhandledException += (s, e) => { e.Handled = true; main.App.Log(T.Error(e.Exception.Message)); };

        var window = new MainWindow(main);
        using (var s = Logo())
            window.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        window.Bar.Icon = new Wpf.Ui.Controls.ImageIcon { Source = window.Icon, Width = 16, Height = 16 };
        TrayIcon tray = null;
        Action quit = () => { if (main.Quit()) { tray.Dispose(); app.Shutdown(); } };
        tray = new TrayIcon(window, main, quit);
        dialogs.Owner = window;
        dialogs.OnNotify = tray.Tell;

        if (!hidden)
            window.Open();
        main.Begin();
        if (login)
            _ = main.StartAtLogin();
        return new Parts(window, main, quit);
    }
}
