using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using VmControl;

/// <summary>Folder yang dilewati, catatan kiriman, dan kunci Git. Tanpa VM.</summary>
static partial class Tests
{
    static void SyncRules()
    {
        var root = TempDir();
        try
        {
            foreach (var d in new[] { "node_modules", @"web\node_modules\a", "dist", @"web\dist", "build-x", "buildkit", @"api\tmp", "tmp", "vendor" })
                Directory.CreateDirectory(Path.Combine(root, d));
            File.WriteAllText(Path.Combine(root, ".gitignore"), "# catatan\r\nnode_modules/\r\n/dist\r\n.env\r\nbuild*/\r\n!buildkit/\r\n");
            File.WriteAllText(Path.Combine(root, "api", ".gitignore"), "tmp/\n");
            var g = GitIgnore.Load(root);
            Ok(g.SkipsFolder("node_modules") && g.SkipsFolder("web/node_modules") && g.SkipsFolder("dist") && !g.SkipsFolder("web/dist"), "folder .gitignore dilewati");
            Ok(g.SkipsFolder("build-x") && !g.SkipsFolder("buildkit") && g.SkipsFolder("api/tmp") && !g.SkipsFolder("tmp"), "pola, pengecualian, dan .gitignore subfolder");
            Ok(!g.SkipsFolder("vendor"), "vendor disalin jika tidak diabaikan repo");
            Ok(g.SkipsFolder("node_modules/a/b") && !g.SkipsFolder(""), "isi folder yang dilewati ikut dilewati, akar tidak pernah");
            var lit = g.LiteralFolders;
            Ok(lit.Contains("node_modules") && lit.Contains("/dist") && lit.Contains("/build-x") && lit.Contains("/api/tmp") && !lit.Any(x => x.Contains('*') || x.Contains("buildkit")), "folder untuk find: " + string.Join(" ", lit));

            File.WriteAllText(Path.Combine(root, "api", ".gitignore"), "!node_modules/\n");
            Directory.CreateDirectory(Path.Combine(root, "api", "node_modules"));
            g = GitIgnore.Load(root);
            Ok(!g.SkipsFolder("api/node_modules") && g.SkipsFolder("web/node_modules") && !g.LiteralFolders.Contains("node_modules"), "subfolder bisa membatalkan aturan akar");

            File.Delete(Path.Combine(root, ".gitignore"));
            File.Delete(Path.Combine(root, "api", ".gitignore"));
            File.WriteAllText(Path.Combine(root, "node_modules", ".gitignore"), "vendor/\n");
            g = GitIgnore.Load(root);
            Ok(new[] { "node_modules", "a/.venv", "b/__pycache__" }.All(g.SkipsFolder) && !g.SkipsFolder("vendor") && !g.SkipsFolder("dist"), "tanpa .gitignore hanya folder dependensi umum yang dilewati");

            Directory.CreateDirectory(Path.Combine(root, ".git"));
            Ok(ProjectSync.GitLock(root) == null, "Git menganggur");
            File.WriteAllText(Path.Combine(root, ".git", "index.lock"), "");
            Ok(ProjectSync.GitLock(root) == Path.Combine(root, ".git", "index.lock"), "Git sedang bekerja");
            var tree = Path.Combine(root, "worktree");
            Directory.CreateDirectory(tree);
            File.WriteAllText(Path.Combine(tree, ".git"), "gitdir: ../.git\n");
            Ok(ProjectSync.GitLock(tree) != null, "kunci Git pada worktree");
            Ok(ProjectSync.GitLock(Path.Combine(root, "web")) == null, "folder tanpa .git tidak terkunci");

            var match = ProjectFinder.Find(new AppConfig(), root);
            Ok(match.Project.UseGitIgnore && match.Project.TwoWay && !new ProjectConfig().TwoWay && match.Project.FirstCopyOnly == "" && !new ProjectConfig().UseGitIgnore, "proyek baru memakai .gitignore, proyek lama tidak berubah");
            var edit = new ProjectEditViewModel(new AppConfig(), match.Project, new FakeDialogs()) { UseGitIgnore = false };
            edit.SaveCommand.Execute(null);
            Ok(edit.Result != null && !edit.Result.UseGitIgnore && match.Project.UseGitIgnore, "jendela Ubah bisa mematikan aturan .gitignore");

            Record(root);
        }
        finally { Directory.Delete(root, true); }
    }

    static void Record(string root)
    {
        var path = Path.Combine(root, "sync", "a.json");
        var rec = SyncRecord.Load(path);
        Ok(rec.Files.Count == 0, "catatan yang belum ada dianggap kosong");
        foreach (var f in new[] { "a", "b", "c", "vendor/x" })
            rec.Files[f] = E(1, 10);
        rec.Save();
        rec = SyncRecord.Load(path);
        Ok(rec.Files.Count == 4 && rec.Files["vendor/x"].Mtime == 10 && rec.Files["a"].Size == 1, "catatan tersimpan dan terbaca");

        // di VM: a sama dengan catatan, b sudah diubah, c tidak ada, vendor/x sama
        var remote = new Dictionary<string, FileEntry> { ["a"] = E(1, 11), ["b"] = E(1, 99), ["vendor/x"] = E(1, 10), ["asing"] = E(1, 10) };
        var none = new Dictionary<string, FileEntry>();
        var gone = rec.Deleted(none, remote, f => f.StartsWith("vendor/"), out List<string> kept);
        Ok(string.Join(",", gone) == "a" && string.Join(",", kept) == "b", "hanya file yang dihapus di Windows dan utuh di VM yang dihapus");
        Ok(new SyncRecord().Deleted(none, remote, f => false, out kept).Count == 0, "tanpa catatan tidak ada penghapusan");
        Ok(rec.Deleted(new Dictionary<string, FileEntry> { ["a"] = E(1, 10) }, remote, f => false, out kept).Single() == "vendor/x", "file yang masih ada di Windows tidak dihapus");
        File.WriteAllText(path, "{ rusak");
        Ok(SyncRecord.Load(path).Files.Count == 0, "catatan rusak dianggap kosong");

        var script = Path.Combine(root, "mulai.sh");
        File.WriteAllText(script, "#!/bin/sh\r\necho a\r\n");
        var fine = Path.Combine(root, "baik.sh");
        File.WriteAllText(fine, "#!/bin/sh\necho a\r\n");
        var text = Path.Combine(root, "teks.txt");
        File.WriteAllText(text, "a\r\n");
        var tar = new TarWriter(new MemoryStream());
        Ok(tar.Add("mulai.sh", script) && tar.Add("baik.sh", fine) && tar.Add("teks.txt", text) && tar.CrlfScripts.Single() == "mulai.sh", "skrip berakhiran baris Windows dikenali");
    }
}
