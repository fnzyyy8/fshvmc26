using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace VmControl;

/// <summary>Perintah docker yang sudah diterjemahkan ke VM. Dibuat tanpa menghubungi VM, supaya kesalahan ketik langsung terlihat.</summary>
public class CliPlan
{
    /// <summary>null jika perintahnya tidak memakai folder proyek.</summary>
    public ProjectMatch Match;
    public DockerCommandLine Command;
    public List<string> Args;
    public Dictionary<string, string> Env;
    public string VmPath;
    /// <summary>Folder yang harus ada di VM sebelum perintahnya menulis ke sana.</summary>
    public List<string> Folders = new List<string>();

    /// <summary>Argumennya dijalankan langsung di VM, bukan oleh docker.</summary>
    public bool OnVm;
    /// <summary>Dijalankan di VM sebelum perintahnya, atau null.</summary>
    public string Before;
    List<string> windowsFiles;

    public static CliPlan Create(AppConfig config, IReadOnlyList<string> args, string cwd, IReadOnlyDictionary<string, string> windowsEnv,
        Func<string, bool> taken = null)
    {
        var c = new CliPlan { Command = DockerCommandLine.Parse(args), VmPath = "/home/" + config.User };
        if (!c.Command.NeedsProject)
        {
            c.Args = args.ToList();
            c.Env = ComposeEnvironment.Select(new string[0], c.Command.EnvNames, windowsEnv);
            return c;
        }
        c.Match = ProjectFinder.Find(config, cwd, taken);
        c.VmPath = c.Match.VmPath;
        var p = c.Match.Project;
        foreach (var o in c.Command.Outputs)
            c.Folders.Add(OutputFolder(p, cwd, o));
        c.Args = c.Command.Translate(path => ToVm(p, cwd, path));

        var files = Files(p, c.Command, cwd, windowsEnv, out bool fromSettings);
        c.windowsFiles = files;
        c.Env = ComposeEnvironment.Select(files.Where(File.Exists).Select(File.ReadAllText), c.Command.EnvNames, windowsEnv);
        if (fromSettings && c.Command.ComposeFiles.Count == 0 || c.Env.ContainsKey("COMPOSE_FILE"))
        {
            c.Env["COMPOSE_FILE"] = string.Join(":", files.Select(f => ToVm(p, cwd, f)));
            c.Env["COMPOSE_PATH_SEPARATOR"] = ":";
        }
        return c;
    }

    /// <summary>File compose perintah ini. null jika tidak bisa dipastikan, sehingga portnya tidak dialihkan.</summary>
    public ComposeSet ReadSet()
    {
        // Perintah ini memperlihatkan isi file pengguna, jadi tidak boleh tercampur file tambahan.
        if (Match == null || Command.ComposeAt == 0 || Args[Command.ComposeAt] is "config" or "convert" or "publish")
            return null;
        var global = Args.Take(Command.ComposeAt).ToList();
        if (global.Any(a => a.StartsWith("--project-directory")) || Command.ComposeFiles.Count > 0 && windowsFiles.Count != Command.ComposeFiles.Count)
            return null;
        return SetOf(Match.Project, windowsFiles, VmPath, global, Env);
    }

    /// <summary>File compose yang dipakai tombol di aplikasi.</summary>
    public static ComposeSet SetOf(ProjectConfig p)
    {
        if (!Directory.Exists(p.WindowsDir))
            return null;
        try
        {
            var files = Files(p, DockerCommandLine.Parse(new[] { "compose", "up" }), p.WindowsDir, new Dictionary<string, string>(), out _);
            return SetOf(p, files, p.VmDir, ProjectConfig.Split(p.ComposeFiles).SelectMany(f => new[] { "-f", f }).Prepend("compose").ToList(), new Dictionary<string, string>());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } // sedang dikunci program lain
    }

    static ComposeSet SetOf(ProjectConfig p, List<string> files, string dir, List<string> global, IReadOnlyDictionary<string, string> env)
    {
        if (files.Count == 0 || !files.All(File.Exists))
            return null;
        var root = p.WindowsDir;
        var vm = files.Select(f => ProjectFinder.ToVm(p, f)).ToList();
        if (vm.Contains(null))
            return null;
        // .env dibaca docker dari folder terminal, atau dari folder file compose yang pertama.
        var dotenv = new[] { Path.Combine(root, dir.Substring(p.VmDir.Length).TrimStart('/'), ".env"), Path.Combine(Path.GetDirectoryName(files[0]), ".env") }.Distinct().Where(File.Exists);
        var texts = files.Concat(dotenv).Select(File.ReadAllText).ToList();
        // File yang disertakan bisa berubah tanpa mengubah file utamanya, dan tanpa sinkronisasi isi di VM tidak diketahui.
        bool unsure = !p.AutoSync || global.Any(a => a.StartsWith("--env-file")) || files.Select(File.ReadAllText).Any(t => Regex.IsMatch(t, @"^\s*(include|extends)\s*:", RegexOptions.Multiline));
        var key = unsure ? "" : PortKeeper.Hash(string.Join("\0", texts.Concat(global.Skip(1)).Concat(env.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => e.Key + "=" + e.Value))));
        return new ComposeSet(dir, vm, key, global, env);
    }

    /// <summary>Menyertakan file tambahan dari PortKeeper.</summary>
    public void Attach(ComposeSet set, PortFile extra)
    {
        if (extra == null)
            return;
        Before = extra.Script;
        if (extra.Before.Length > 0 && Args[Command.ComposeAt] == "run")
            Args.InsertRange(Command.ComposeAt + 1, new[] { "-e", StartGuard.Off });
        if (Command.ComposeFiles.Count > 0)
            Args.InsertRange(Command.ComposeAt, new[] { "-f", extra.Path });
        else
        {
            Env["COMPOSE_FILE"] = string.Join(":", set.Files.Append(extra.Path));
            Env["COMPOSE_PATH_SEPARATOR"] = ":";
        }
    }

    /// <summary>File compose yang akan dibaca docker, sebagai path Windows.</summary>
    static List<string> Files(ProjectConfig p, DockerCommandLine command, string cwd, IReadOnlyDictionary<string, string> env, out bool fromSettings)
    {
        fromSettings = false;
        Func<string, string> value = name => env.FirstOrDefault(e => e.Key.Equals(name, StringComparison.OrdinalIgnoreCase)).Value;
        if (command.ComposeFiles.Count > 0)
            return command.ComposeFiles.Where(f => f != "-" && !f.Contains("://") && !f.StartsWith("git@")).Select(f => Path.GetFullPath(f, cwd)).ToList();
        var listed = value("COMPOSE_FILE");
        if (!string.IsNullOrWhiteSpace(listed))
            return listed.Split(value("COMPOSE_PATH_SEPARATOR") ?? ";", StringSplitOptions.RemoveEmptyEntries).Select(f => Path.GetFullPath(f, cwd)).ToList();
        var chosen = ProjectConfig.Split(p.ComposeFiles);
        if (chosen.Count > 0)
        {
            fromSettings = true;
            return chosen.Select(f => Path.GetFullPath(f, p.WindowsDir)).ToList();
        }
        var dotenv = FromDotEnv(cwd);
        if (dotenv != null)
            return dotenv;
        // Seperti docker: cari di folder ini, lalu ke folder induknya.
        for (var d = cwd; d != null; d = Path.GetDirectoryName(d))
        {
            var here = ComposeLook.FilesIn(d);
            if (here.Count > 0 && d != cwd && FromDotEnv(d) != null)
                return new List<string>(); // tidak jelas file mana yang dipakai docker
            if (here.Count > 0)
                return here;
        }
        return new List<string>();
    }

    /// <summary>COMPOSE_FILE di .env ditulis untuk Linux. null jika tidak ada.</summary>
    static List<string> FromDotEnv(string dir)
    {
        var path = Path.Combine(dir, ".env");
        if (!File.Exists(path))
            return null;
        var text = File.ReadAllText(path);
        Func<string, string> value = name => Regex.Match(text, @"^[ \t]*(?:export[ \t]+)?" + name + @"[ \t]*=[ \t]*[""']?([^""'#\r\n]*)", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim() : "";
        var listed = value("COMPOSE_FILE");
        if (listed.Length == 0)
            return null;
        var separator = value("COMPOSE_PATH_SEPARATOR");
        return listed.Split(separator.Length > 0 ? separator : ":", StringSplitOptions.RemoveEmptyEntries).Select(f => Path.GetFullPath(f, dir)).ToList();
    }

    static string OutputFolder(ProjectConfig p, string cwd, string typed)
    {
        if (!p.TwoWay || !p.AutoSync)
            throw new InvalidOperationException(T.ResultStaysInVm(typed, p.Name));
        var full = Path.GetFullPath(typed, cwd);
        var vm = ToVm(p, cwd, full);
        if (vm != p.VmDir && ProjectSync.NotSynced(p, vm.Substring(p.VmDir.Length + 1).TrimEnd('/')))
            throw new InvalidOperationException(T.TargetNotSynced(typed));
        return Directory.Exists(full) ? vm.TrimEnd('/') : ToVm(p, cwd, Path.GetDirectoryName(full));
    }

    static string ToVm(ProjectConfig p, string cwd, string typed)
    {
        var vm = ProjectFinder.ToVm(p, Path.GetFullPath(typed, cwd))
            ?? throw new InvalidOperationException(T.OutsideProject(typed, p.WindowsDir));
        // "folder\." pada docker cp berarti isi foldernya, bukan foldernya.
        var last = typed.Replace('\\', '/');
        return last == "." || last.EndsWith("/.") ? vm + "/." : last.EndsWith('/') ? vm + "/" : vm;
    }
}
