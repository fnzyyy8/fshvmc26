using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>Tidak ada .git, file compose, atau Dockerfile di folder itu maupun induknya.</summary>
public class UnknownProjectException(string message) : InvalidOperationException(message);

/// <param name="Known">Foldernya pernah terdaftar: setelan dan folder VM lamanya dipakai lagi.</param>
public record ProjectMatch(ProjectConfig Project, bool IsNew, string VmPath, bool Known = false);

/// <summary>Mengenali proyek dari folder tempat perintah diketik.</summary>
public static class ProjectFinder
{
    static readonly string[] Markers = { "compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml", "Dockerfile" };

    /// <summary>Folder ini, atau induknya, terdaftar di VM Control. Selain itu melempar pesan yang menjelaskan cara mendaftarkannya.</summary>
    public static ProjectMatch Registered(AppConfig config, string cwd)
    {
        // Diperiksa lebih dulu, supaya folder yang terlalu luas pun mendapat pesan yang sama.
        if (string.IsNullOrEmpty(cwd) || !config.Projects.Any(p => ToVm(p, Clean(cwd)) != null))
            throw new InvalidOperationException(T.VmcNoProject(cwd));
        return Find(config, cwd);
    }

    /// <summary>Melempar InvalidOperationException dengan pesan untuk pengguna. Proyek baru belum dimasukkan ke config.</summary>
    /// <param name="taken">Folder VM yang tidak boleh dipakai proyek baru, karena sudah berisi data lain.</param>
    /// <param name="plain">Folder tanpa penanda juga diterima, dan menjadi proyek sendiri.</param>
    /// <param name="past">false: folder yang pernah terdaftar diperlakukan sebagai proyek yang sama sekali baru.</param>
    public static ProjectMatch Find(AppConfig config, string cwd, Func<string, bool> taken = null, bool plain = false, bool past = true)
    {
        if (string.IsNullOrEmpty(cwd) || cwd.StartsWith(@"\\") || !Directory.Exists(cwd))
            throw new InvalidOperationException(T.FolderUnusable(cwd));
        var dir = RealPath(Clean(cwd));

        var known = config.Projects.Where(p => !string.IsNullOrWhiteSpace(p.WindowsDir) && Relative(p.WindowsDir, dir) != null)
            .OrderByDescending(p => Clean(p.WindowsDir).Length).FirstOrDefault();
        if (known != null)
            return new ProjectMatch(known, false, ToVm(known, dir));

        var marked = Up(dir, d => Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git")))
            ?? Up(dir, d => Markers.Any(m => File.Exists(Path.Combine(d, m))));
        var root = marked ?? (plain ? dir : throw new UnknownProjectException(T.ProjectUnknown(dir)));
        if (TooBroad(root))
            throw new InvalidOperationException(T.FolderTooBroad(root));
        if (marked == null && config.Projects.FirstOrDefault(p => !string.IsNullOrWhiteSpace(p.WindowsDir) && Relative(root, p.WindowsDir) != null) is ProjectConfig inner)
            throw new InvalidOperationException(T.VmcFolderHasProjects(root, inner.Name));

        if (past && PastProjects.Of(config, root) is ProjectConfig old)
        {
            var name = old.Name.Length > 0 ? old.Name : Path.GetFileName(root);
            old.Name = name;
            for (int n = 2; config.Projects.Any(x => x.Name.Equals(old.Name, StringComparison.OrdinalIgnoreCase)); n++)
                old.Name = name + "-" + n;
            return new ProjectMatch(old, true, ToVm(old, dir), true);
        }
        var project = ProjectConfig.New();
        project.WindowsDir = root;
        Name(config, project, Path.GetFileName(root), taken ?? (_ => false));
        return new ProjectMatch(project, true, ToVm(project, dir));
    }

    /// <summary>Proyek ini memakai Docker Compose: ada file compose di folder ini, atau di folder induknya sampai akar proyek.</summary>
    public static bool HasCompose(ProjectConfig p, string cwd)
    {
        if (ProjectConfig.Split(p.ComposeFiles).Count > 0)
            return true;
        for (var d = Clean(cwd); d != null && Relative(p.WindowsDir, d) != null; d = Path.GetDirectoryName(d))
            if (ComposeLook.FilesIn(d).Count > 0)
                return true;
        return false;
    }

    /// <summary>Path Windows absolut di dalam proyek menjadi path VM. null jika di luar proyek.</summary>
    public static string ToVm(ProjectConfig p, string windowsPath)
    {
        var rel = Relative(p.WindowsDir, windowsPath);
        if (rel == null)
            return null;
        if (rel.Length == 0)
            return p.VmDir;
        var root = Clean(p.WindowsDir);
        return p.VmDir + "/" + RealPath(Path.Combine(root, rel)).Substring(root.TrimEnd('\\').Length + 1).Replace('\\', '/');
    }

    /// <summary>Folder VM untuk nama proyek, tanpa memeriksa apakah sudah dipakai.</summary>
    public static string VmDirFor(string user, string name)
    {
        var safe = Regex.Replace(name.ToLowerInvariant(), "[^a-z0-9._-]+", "-").Trim('-', '.');
        return "/home/" + user + "/" + (safe.Length > 0 ? safe : "proyek");
    }

    /// <summary>Salah satu folder memuat yang lain, atau keduanya sama.</summary>
    public static bool Overlaps(string a, string b) => (a + "/").StartsWith(b + "/", StringComparison.Ordinal) || (b + "/").StartsWith(a + "/", StringComparison.Ordinal);

    static void Name(AppConfig config, ProjectConfig p, string name, Func<string, bool> taken)
    {
        for (int n = 1; ; n++)
        {
            var tail = n == 1 ? "" : "-" + n;
            p.Name = name + tail;
            p.VmDir = VmDirFor(config.User, name) + tail;
            if (!config.Projects.Any(x => x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase) || Overlaps(x.VmDir, p.VmDir)) && !taken(p.VmDir))
                return;
        }
    }

    static string Clean(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>"" untuk folder itu sendiri, null jika di luar.</summary>
    static string Relative(string root, string path)
    {
        var r = Clean(root);
        var p = Clean(path);
        if (p.Equals(r, StringComparison.OrdinalIgnoreCase))
            return "";
        r = r.TrimEnd('\\') + "\\";
        return p.StartsWith(r, StringComparison.OrdinalIgnoreCase) ? p.Substring(r.Length) : null;
    }

    static string Up(string dir, Func<string, bool> found)
    {
        for (; dir != null; dir = Path.GetDirectoryName(dir))
            if (found(dir))
                return dir;
        return null;
    }

    /// <summary>Drive, folder akun, dan folder sistem: bukan satu proyek, dan menyalinnya bisa membawa data pribadi ke VM.</summary>
    public static bool TooBroad(string root)
    {
        root = Clean(root);
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Func<Environment.SpecialFolder, string> special = Environment.GetFolderPath;
        // Drive, C:\Users, dan profil sendiri: semuanya memuat folder profil atau tidak punya induk.
        if (Path.GetDirectoryName(root) == null || Relative(root, profile) != null)
            return true;
        if (new[] { special(Environment.SpecialFolder.DesktopDirectory), special(Environment.SpecialFolder.MyDocuments), Path.Combine(profile, "Desktop"), Path.Combine(profile, "Documents"), Path.Combine(profile, "Downloads") }
            .Any(d => d.Length > 0 && Relative(d, root) == ""))
            return true;
        return new[] { special(Environment.SpecialFolder.Windows), special(Environment.SpecialFolder.ProgramFiles), special(Environment.SpecialFolder.ProgramFilesX86) }
            .Any(d => d.Length > 0 && Relative(d, root) != null);
    }

    /// <summary>Huruf besar-kecil diambil dari disk, karena Linux membedakannya. Bagian yang belum ada dibiarkan.</summary>
    internal static string RealPath(string full)
    {
        var parts = new Stack<string>();
        var d = full;
        for (string up; (up = Path.GetDirectoryName(d)) != null; d = up)
            parts.Push(Path.GetFileName(d));
        var real = d.ToUpperInvariant();
        foreach (var part in parts)
        {
            string match = null;
            try
            {
                foreach (var e in Directory.EnumerateFileSystemEntries(real).Select(Path.GetFileName))
                {
                    if (e == part)
                    {
                        match = e;
                        break;
                    }
                    if (e.Equals(part, StringComparison.OrdinalIgnoreCase))
                        match = e;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            real = Path.Combine(real, match ?? part);
        }
        return real;
    }
}
