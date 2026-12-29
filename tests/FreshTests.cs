using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text;
using VmControl;

static partial class Tests
{
    /// <summary>Aplikasi yang baru dipasang tidak membawa setelan khusus, dan setelan lama tetap dibaca seperti dulu.</summary>
    static void FreshSuite()
    {
        var dir = TempDir();
        try
        {
            var path = Path.Combine(dir, "baru", "config.json");
            var c = AppConfig.Load(path);
            Ok(c.Projects.Count == 0 && !c.DockerTunnel && !c.Extras && c.StartAtLogin && !File.Exists(path), "aplikasi baru: tanpa proyek, akses Docker tertutup, tanpa layanan tambahan");
            c.Save();
            c = AppConfig.Load(path);
            Ok(!c.DockerTunnel && !c.Extras && c.Projects.Count == 0, "aplikasi baru: tetap begitu setelah disimpan dan dibuka lagi");
            var ui = new FakeDialogs();
            var app = new AppState(c, ui);
            Ok(!new VmViewModel(app).HasExtras, "aplikasi baru: tombol Portainer dan desktop Ubuntu tersembunyi");

            // Isian yang belum ada di versi lama diartikan seperti saat versi itu dibuat.
            var old = Path.Combine(dir, "lama.json");
            File.WriteAllText(old, "{\"User\":\"dev\",\"Projects\":[{\"Name\":\"A\",\"WindowsDir\":\"C:\\\\a\",\"VmDir\":\"/home/dev/a\"}]}");
            for (int i = 0; i < 2; i++)
            {
                var o = AppConfig.Load(old);
                var p = o.Projects.Single();
                Ok(o.Extras && !o.DockerTunnel && !o.StartAtLogin && p.Exclude == ProjectConfig.DefaultExclude && p.FirstCopyOnly == "/storage" && !p.UseGitIgnore && !p.NewVmDir && p.AutoSync, "setelan lama terbaca, dan akses Docker tanpa password tertutup" + (i == 0 ? "" : ", juga setelah disimpan"));
                o.Save();
            }

            var root = Directory.CreateDirectory(Path.Combine(dir, "Toko")).FullName;
            File.WriteAllText(Path.Combine(root, "compose.yaml"), "");
            var found = ProjectFinder.Find(c, root).Project;
            var add = new ProjectEditViewModel(c, null, ui);
            ui.Folder = root;
            add.BrowseCommand.Execute(null);
            add.SaveCommand.Execute(null);
            var wrong = typeof(ProjectConfig).GetProperties().Where(x => JsonSerializer.Serialize(x.GetValue(add.Result)) != JsonSerializer.Serialize(x.GetValue(found))).Select(x => x.Name).ToList();
            Ok(add.Result != null && wrong.Count == 0, "tombol Tambah memakai aturan yang sama dengan pengenalan otomatis: " + string.Join(", ", wrong) + add.Error);

            var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            foreach (var broad in new[] { profile, Path.GetDirectoryName(profile), Path.GetPathRoot(profile), Path.Combine(profile, "Documents") })
            {
                var e = new ProjectEditViewModel(c, null, ui) { Name = "Luas", WindowsDir = broad, VmDir = "/home/dev/luas" };
                e.SaveCommand.Execute(null);
                Ok(e.Result == null && e.Error.Contains("terlalu luas") && !e.ShowMore, "tombol Tambah menolak folder yang terlalu luas: " + e.Error);
            }
            var mine = new ProjectConfig { Name = "Lama", WindowsDir = profile, VmDir = "/home/dev/lama" };
            var edit = new ProjectEditViewModel(c, mine, ui) { Name = "Lama 2" };
            edit.SaveCommand.Execute(null);
            Ok(edit.Result != null, "proyek lama tetap bisa diubah " + edit.Error);
            app.Shutdown();
        }
        finally { Directory.Delete(dir, true); }

        var bytes = Encoding.Latin1.GetString(File.ReadAllBytes(typeof(AppConfig).Assembly.Location));
        Ok(!bytes.Contains(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase), "program tidak memuat path folder akun yang membangunnya");
    }
}
