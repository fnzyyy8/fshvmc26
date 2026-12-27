using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Mencari proyek di dalam satu folder.</summary>
static partial class Tests
{
    static async Task Scanning()
    {
        var root = TempDir();
        var closed = Path.Combine(root, "terkunci");
        FileSystemAccessRule deny = null;
        try
        {
            string folder(string path, string file = "compose.yaml")
            {
                var d = Directory.CreateDirectory(Path.Combine(root, path)).FullName;
                if (file != null)
                    File.WriteAllText(Path.Combine(d, file), "services:\n  web:\n    image: a\n");
                return d;
            }
            string found(string at) => string.Join(" ", ProjectScan.Find(at, default).Select(d => Path.GetRelativePath(at, d).Replace('\\', '/')));
            folder("a");
            folder("b/c/d", "docker-compose.yml");
            folder("b/c/e/f");
            folder("a/contoh");
            folder("x/node_modules/y");
            folder("x/vendor/y");
            folder("x/.git/y");
            folder("dockerfile", "Dockerfile");
            Ok(found(root) == "a b/c/d", "tiga tingkat, tanpa node_modules, vendor, .git, dan isi proyek lain: " + found(root));
            Ok(found(Path.Combine(root, "a")) == ".", "foldernya sendiri adalah proyek");

            var link = Path.Combine(root, "b", "putar");
            using (var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + root + "\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true }))
                p.WaitForExit();
            Ok(Directory.Exists(Path.Combine(link, "a")) && found(root) == "a b/c/d", "tautan yang berputar tidak diikuti");

            folder("terkunci/rahasia");
            deny = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.ListDirectory, AccessControlType.Deny);
            var info = new DirectoryInfo(closed);
            var rules = info.GetAccessControl();
            rules.AddAccessRule(deny);
            info.SetAccessControl(rules);
            Ok(found(root) == "a b/c/d", "folder tanpa izin baca dilewati");

            using (var stop = new CancellationTokenSource())
            {
                stop.Cancel();
                bool cancelled = false;
                try
                {
                    ProjectScan.Find(root, stop.Token);
                }
                catch (OperationCanceledException) { cancelled = true; }
                Ok(cancelled, "pencarian bisa dibatalkan");
            }

            var c = AppConfig.Load(Path.Combine(root, "data", "config.json"));
            c.SshPort = 1;
            c.QemuDir = root;
            c.Extras = false;
            FakeDisk(root);
            c.Projects.Add(new ProjectConfig { Name = "a", WindowsDir = Path.Combine(root, "a"), VmDir = "/home/dev/a" });
            // Dua file compose dalam satu repositori adalah satu proyek.
            Directory.CreateDirectory(Path.Combine(root, "mono", ".git"));
            folder("mono/satu");
            folder("mono/dua");
            var dialogs = new FakeDialogs { Folder = root };
            var app = new AppState(c, dialogs);
            var v = new ConnectViewModel(app);
            v.ScanCommand.Execute(null);
            await v.Loading;
            Ok(string.Join(" ", v.Found.Select(x => x.Name)) == "d mono" && v.HasFound && !v.HasProject && !v.IsEmpty && v.Found.All(x => !x.IsChecked), "yang terdaftar tidak ditampilkan, satu baris untuk satu repositori: " + string.Join(" ", v.Found.Select(x => x.Name)));
            Ok(!v.ConnectFoundCommand.CanExecute(null), "belum ada yang dicentang");
            v.Found[0].IsChecked = v.Found[1].IsChecked = true;
            Ok(v.ConnectFoundCommand.CanExecute(null), "ada yang dicentang");
            var page = new ProjectsViewModel(app, ReadOnlyCli(app));
            dialogs.Connecting = x =>
            {
                foreach (var f in v.Found)
                    x.Found.Add(f);
                x.ConnectFoundCommand.Execute(null);
                return Task.FromResult(true);
            };
            await page.AddFrom(null);
            Ok(string.Join(" ", AppConfig.Load(c.FilePath).Projects.Select(p => p.Name)) == "a d mono" && c.Projects.Last().ComposeFiles == "dua/compose.yaml", "semua yang dicentang dihubungkan, tanpa dijalankan");

            dialogs.Folder = Path.Combine(root, "a");
            v.ScanCommand.Execute(null);
            await v.Loading;
            Ok(!v.HasFound && v.Problem != null && v.Found.Count == 0, "tidak ada proyek baru: " + v.Problem);
            dialogs.Folder = root;
            c.Projects.RemoveAll(p => p.Name == "mono");
            v.ScanCommand.Execute(null);
            var scan = v.Loading;
            v.Stop();
            await scan;
            Ok(v.Found.Count == 0 && !v.IsChecking && v.Problem == null, "jendela ditutup: pencarian berhenti tanpa pesan");
        }
        finally
        {
            if (deny != null)
            {
                var info = new DirectoryInfo(closed);
                var rules = info.GetAccessControl();
                rules.RemoveAccessRule(deny);
                info.SetAccessControl(rules);
            }
            var link = Path.Combine(root, "b", "putar");
            if (Directory.Exists(link))
                Directory.Delete(link); // tautannya saja
            await DeleteSoon(root);
        }
    }
}
