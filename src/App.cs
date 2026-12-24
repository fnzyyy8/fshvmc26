using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Markup;

[assembly: AssemblyTitle("VM Control")]
[assembly: AssemblyVersion("1.0.0.0")]

namespace VmControl
{
    static class App
    {
        public static object Xaml(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name)) return XamlReader.Load(s);
        }

        static string Arg(string[] a, string name)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        [STAThread]
        static void Main(string[] args)
        {
            var path = Path.GetFullPath(Arg(args, "--config") ?? AppConfig.DefaultPath());
            string id;
            using (var h = SHA256.Create()) id = "VMControl-" + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(path.ToLowerInvariant())), 0, 8);
            bool first;
            using (var mutex = new Mutex(true, "Local\\" + id, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + id + "-show"))
            {
                if (!first) { show.Set(); return; }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    app.Resources.MergedDictionaries.Add((ResourceDictionary)Xaml("Theme.xaml"));
                    var ui = new MainUi(AppConfig.Load(path));
                    app.DispatcherUnhandledException += (s, e) => { e.Handled = true; ui.Log("Kesalahan: " + e.Exception.Message); };
                    ThreadPool.RegisterWaitForSingleObject(show, (o, t) => app.Dispatcher.BeginInvoke(new Action(ui.Show)), null, -1, false);
                    ui.Begin(args.Contains("--tray"), Arg(args, "--shots"));
                    app.Run();
                    GC.KeepAlive(mutex);
                }
                catch (Exception e) { MessageBox.Show(e.Message, "VM Control", MessageBoxButton.OK, MessageBoxImage.Error); }
            }
        }
    }
}
