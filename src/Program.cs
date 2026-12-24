using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace VmControl;

/// <summary>Titik masuk aplikasi: memastikan hanya satu yang terbuka, lalu merangkai ViewModel, jendela, dan ikon tray.</summary>
static class Program
{
    static string Arg(string[] a, string name)
    {
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
    }

    public static Stream Logo() { return Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"); }

    [STAThread]
    static void Main(string[] args)
    {
        var path = Path.GetFullPath(Arg(args, "--config") ?? AppConfig.DefaultPath());
        var id = "VMControl-" + BitConverter.ToString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())), 0, 8);
        bool first;
        using (var mutex = new Mutex(true, "Local\\" + id, out first))
        using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + id + "-show"))
        {
            if (!first) { show.Set(); return; }
            try
            {
                // Supaya kelanjutan await kembali ke thread tampilan, termasuk yang dimulai sebelum app.Run().
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/VMControl;component/Views/Theme.xaml") });
                Start(app, show, AppConfig.Load(path), args.Contains("--tray"), Arg(args, "--shots"));
                app.Run();
                GC.KeepAlive(mutex);
            }
            catch (Exception e) { MessageBox.Show(e.Message, "VM Control", MessageBoxButton.OK, MessageBoxImage.Error); }
        }
    }

    static void Start(Application app, WaitHandle show, AppConfig config, bool hidden, string shots)
    {
        var dialogs = new Dialogs();
        var main = new MainViewModel(new AppState(config, dialogs), new Autostart());
        app.DispatcherUnhandledException += (s, e) => { e.Handled = true; main.App.Log("Kesalahan: " + e.Exception.Message); };

        var window = new MainWindow(main);
        using (var s = Logo()) window.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        TrayIcon tray = null;
        Action quit = () => { if (main.Quit()) { tray.Dispose(); app.Shutdown(); } };
        tray = new TrayIcon(window, main, quit);
        dialogs.Owner = window; dialogs.OnNotify = tray.Warn;

        ThreadPool.RegisterWaitForSingleObject(show, (o, t) => app.Dispatcher.BeginInvoke(new Action(window.Open)), null, -1, false);
        if (!hidden) window.Open();
        main.Begin();
        if (shots != null) new SelfTest(window, main, quit).Run(shots);
    }
}
