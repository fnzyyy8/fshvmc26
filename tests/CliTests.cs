using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Perintah docker dari terminal Windows.</summary>
static partial class Tests
{
    static async Task Cli()
    {
        var toko = new ProjectConfig { VmDir = "/home/dev/toko" };
        Ok(toko.Owns("/home/dev/toko") && toko.Owns("/home/dev/toko/docker"), "container dari subfolder milik proyek");
        Ok(!toko.Owns("/home/dev/toko-2") && !toko.Owns("") && !toko.Owns(null), "folder bernama mirip bukan milik proyek");
        Finder();
        await Task.CompletedTask;
    }

    static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "vmc-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    static void Finder()
    {
        var root = TempDir();
        try
        {
            foreach (var d in new[] { @"Toko Baru\.git", @"Toko Baru\api\src", "lepas", "kosong", @"lain\toko-baru\.git", @"日本\.git" })
                Directory.CreateDirectory(Path.Combine(root, d));
            File.WriteAllText(Path.Combine(root, "lepas", "compose.yaml"), "");

            var cfg = new AppConfig();
            var m = ProjectFinder.Find(cfg, Path.Combine(root, "TOKO BARU", "API", "SRC"));
            Ok(m.IsNew && m.Project.Name == "Toko Baru" && m.Project.VmDir == "/home/dev/toko-baru" && m.VmPath == "/home/dev/toko-baru/api/src", "akar dari .git, huruf sesuai disk");
            Ok(m.Project.Url == "" && m.Project.Ports == "" && m.Project.AutoSync, "proyek baru tanpa setelan khusus");
            Ok(m.Project.Exclude == ".git" && m.Project.FirstCopyOnly == "", "proyek baru tanpa pengecualian Laravel");
            cfg.Projects.Add(m.Project);
            Ok(!ProjectFinder.Find(cfg, Path.Combine(root, "Toko Baru")).IsNew, "proyek terdaftar didahulukan");
            Ok(ProjectFinder.Find(cfg, Path.Combine(root, "lepas")).Project.Name == "lepas", "akar dari file compose");
            Ok(Throws(() => ProjectFinder.Find(cfg, Path.Combine(root, "kosong"))), "folder tanpa penanda ditolak");
            Ok(Throws(() => ProjectFinder.Find(cfg, @"C:\")) && Throws(() => ProjectFinder.Find(cfg, @"\\server\bagi"))
                && Throws(() => ProjectFinder.Find(cfg, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))), "folder terlalu luas ditolak");
            Ok(ProjectFinder.ToVm(m.Project, Path.Combine(root, "lepas")) == null, "path di luar proyek tidak diterjemahkan");
            Ok(ProjectFinder.ToVm(m.Project, Path.Combine(root, "toko baru", "API", "baru.txt")) == "/home/dev/toko-baru/api/baru.txt", "bagian yang belum ada di disk memakai huruf yang diketik");
            Ok(ProjectFinder.ToVm(m.Project, Path.Combine(root, "Toko Baru") + "-2") == null, "folder berawalan sama bukan isi proyek");

            var two = ProjectFinder.Find(cfg, Path.Combine(root, "lain", "toko-baru")).Project;
            Ok(two.Name == "toko-baru-2" && two.VmDir == "/home/dev/toko-baru-2", "nama dan folder VM kembar dibuat unik: " + two.Name + " " + two.VmDir);
            Ok(ProjectFinder.Find(cfg, Path.Combine(root, "日本")).Project.VmDir == "/home/dev/proyek", "nama tanpa huruf latin memakai nama umum");

            cfg.Projects.Add(new ProjectConfig { Name = "api", WindowsDir = Path.Combine(root, "Toko Baru", "api"), VmDir = "/home/dev/api" });
            Ok(ProjectFinder.Find(cfg, Path.Combine(root, "Toko Baru", "api", "src")).VmPath == "/home/dev/api/src", "proyek terdaftar terdalam yang dipakai");
        }
        finally { Directory.Delete(root, true); }
    }
}
