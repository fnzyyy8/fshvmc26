using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VmControl;

/// <summary>Perintah docker yang sudah diterjemahkan ke VM. Dibuat tanpa menghubungi VM, supaya kesalahan ketik langsung terlihat.</summary>
public class CliPlan
{
    static readonly string[] ComposeNames = { "compose.yaml", "compose.yml", "docker-compose.yaml", "docker-compose.yml" };
    static readonly string[] OverrideNames = { "compose.override.yaml", "compose.override.yml", "docker-compose.override.yaml", "docker-compose.override.yml" };

    /// <summary>null jika perintahnya tidak memakai folder proyek.</summary>
    public ProjectMatch Match;
    public DockerCommandLine Command;
    public List<string> Args;
    public Dictionary<string, string> Env;
    public string VmPath;
    /// <summary>Folder yang harus ada di VM sebelum perintahnya menulis ke sana.</summary>
    public List<string> Folders = new List<string>();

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
        c.Env = ComposeEnvironment.Select(files.Where(File.Exists).Select(File.ReadAllText), c.Command.EnvNames, windowsEnv);
        if (fromSettings && c.Command.ComposeFiles.Count == 0 || c.Env.ContainsKey("COMPOSE_FILE"))
        {
            c.Env["COMPOSE_FILE"] = string.Join(":", files.Select(f => ToVm(p, cwd, f)));
            c.Env["COMPOSE_PATH_SEPARATOR"] = ":";
        }
        return c;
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
        // Seperti docker: cari di folder ini, lalu ke folder induknya.
        for (var d = cwd; d != null; d = Path.GetDirectoryName(d))
        {
            var main = ComposeNames.Select(n => Path.Combine(d, n)).FirstOrDefault(File.Exists);
            if (main != null)
                return OverrideNames.Select(n => Path.Combine(d, n)).Where(File.Exists).Prepend(main).ToList();
        }
        return new List<string>();
    }

    static string OutputFolder(ProjectConfig p, string cwd, string typed)
    {
        if (!p.TwoWay || !p.AutoSync)
            throw new InvalidOperationException("Hasil perintah ini (" + typed + ") akan berada di VM, bukan di Windows. Nyalakan \"Ambil juga perubahan dari VM\" pada proyek " + p.Name +
                " lewat tombol Ubah di VM Control, lalu ulangi.");
        var full = Path.GetFullPath(typed, cwd);
        var vm = ToVm(p, cwd, full);
        if (vm != p.VmDir && ProjectSync.NotSynced(p, vm.Substring(p.VmDir.Length + 1).TrimEnd('/')))
            throw new InvalidOperationException("Folder tujuan " + typed + " tidak disamakan dengan VM (.gitignore atau daftar Jangan disalin), jadi hasilnya tidak akan muncul di Windows. Pilih folder lain di dalam proyek.");
        return Directory.Exists(full) ? vm.TrimEnd('/') : ToVm(p, cwd, Path.GetDirectoryName(full));
    }

    static string ToVm(ProjectConfig p, string cwd, string typed)
    {
        var vm = ProjectFinder.ToVm(p, Path.GetFullPath(typed, cwd))
            ?? throw new InvalidOperationException("Path " + typed + " berada di luar proyek " + p.WindowsDir + ", sehingga tidak ada di VM. Pindahkan ke dalam folder proyek, lalu ulangi.");
        // "folder\." pada docker cp berarti isi foldernya, bukan foldernya.
        var last = typed.Replace('\\', '/');
        return last == "." || last.EndsWith("/.") ? vm + "/." : last.EndsWith('/') ? vm + "/" : vm;
    }
}
