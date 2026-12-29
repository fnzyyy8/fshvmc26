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
        CommandLine();
        Environments();
        TerminalInputs();
        SyncRules();
        await Host();
        await SlowVm();
        await Installer();
        Removal();
        await Packaging();
        await Leftovers();
        await Releasing();
        await DockerProgram();
        await VmcProgram();
        await GitBashProgram();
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
            Ok(m.Project.Exclude == ".git, node_modules, .venv, __pycache__" && m.Project.FirstCopyOnly == "", "proyek baru tanpa pengecualian Laravel");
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
            var taken = ProjectFinder.Find(cfg, Path.Combine(root, "lepas"), d => d == "/home/dev/lepas" || d == "/home/dev/lepas-2").Project;
            Ok(taken.Name == "lepas-3" && taken.VmDir == "/home/dev/lepas-3" && taken.NewVmDir, "folder VM yang sudah berisi data lain tidak dipakai: " + taken.VmDir);
            Ok(ProjectFinder.Find(cfg, Path.Combine(root, "日本")).Project.VmDir == "/home/dev/proyek", "nama tanpa huruf latin memakai nama umum");

            cfg.Projects.Add(new ProjectConfig { Name = "api", WindowsDir = Path.Combine(root, "Toko Baru", "api"), VmDir = "/home/dev/api" });
            Ok(ProjectFinder.Find(cfg, Path.Combine(root, "Toko Baru", "api", "src")).VmPath == "/home/dev/api/src", "proyek terdaftar terdalam yang dipakai");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Folder saat ini dianggap C:\kerja\toko, yaitu akar proyek.</summary>
    static string FakeVm(string path)
    {
        const string root = @"C:\kerja\toko";
        if (path.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            return "/home/dev/toko" + path.Substring(root.Length).Replace('\\', '/');
        if (path.Contains(':') || path.StartsWith('/'))
            throw new InvalidOperationException("di luar proyek: " + path);
        return path.Replace('\\', '/');
    }

    static string T(params string[] args) => string.Join(" ", DockerCommandLine.Parse(args).Translate(FakeVm));

    static void CommandLine()
    {
        var table = new (string In, string Out, bool Project)[]
        {
            ("ps -a", null, false),
            ("compose version", null, false),
            ("compose ls", null, false),
            ("compose --help", null, false),
            ("compose up -d", null, true),
            (@"compose -f docker\dev.yml up", "compose -f docker/dev.yml up", true),
            (@"compose --file=docker\dev.yml up", "compose --file=docker/dev.yml up", true),
            (@"compose -p a --env-file .\x.env --profile dev up", "compose -p a --env-file ./x.env --profile dev up", true),
            ("compose -f - up", null, true),
            ("compose -f https://x.id/a.yml up", null, true),
            (@"compose exec app php -v C:\x", null, true),
            (@"compose run -v .\data:/d app sh", "compose run -v ./data:/d app sh", true),
            (@"compose run --rm app php -v .\x:/y", null, true),
            (@"compose cp .\a.txt app:/tmp/", "compose cp ./a.txt app:/tmp/", true),
            ("compose logs -f", null, true),
            (@"build -f docker\Dockerfile .", "build -f docker/Dockerfile .", true),
            (@"build -t a:1 --build-arg A=1 --no-cache C:\kerja\toko\api", "build -t a:1 --build-arg A=1 --no-cache /home/dev/toko/api", true),
            ("build https://github.com/a/b.git", null, true),
            ("build git@github.com:a/b.git", null, true),
            (@"buildx build --secret id=k,src=.\k.txt .", "buildx build --secret id=k,src=./k.txt .", true),
            ("run hello-world", null, false),
            (@"run --rm -v C:\kerja\toko:/app -w /app node:22 node -v", "run --rm -v /home/dev/toko:/app -w /app node:22 node -v", true),
            (@"run -dit -v C:\kerja\toko\a:/app:ro x", "run -dit -v /home/dev/toko/a:/app:ro x", true),
            (@"run --volume=.\a:/app x", "run --volume=./a:/app x", true),
            (@"run -p 80:80 --name n x -v .\a:/b", null, false),
            (@"container run -itv .\a:/b x", "container run -itv ./a:/b x", true),
            ("run -v data:/d x", null, false),
            ("run -v /var/run/docker.sock:/s x", null, false),
            ("run -v /d x", null, false),
            (@"run --mount type=bind,source=C:\kerja\toko,target=/app x", "run --mount type=bind,source=/home/dev/toko,target=/app x", true),
            ("run --mount type=volume,source=data,target=/app x", null, false),
            (@"run --env-file .\a.env x", "run --env-file ./a.env x", true),
            (@"cp .\a.txt app:/tmp/", "cp ./a.txt app:/tmp/", true),
            ("cp app:/tmp/a -", null, false),
            ("save x", null, false),
        };
        foreach (var t in table)
        {
            var args = t.In.Split(' ');
            var got = T(args);
            var project = DockerCommandLine.Parse(args).NeedsProject;
            Ok(got == (t.Out ?? t.In) && project == t.Project, "docker " + t.In + " => " + got + (project ? " (proyek)" : ""));
        }
        Ok(Throws(() => T("run", "-v", @"D:\lain:/app", "x")), "volume di luar proyek ditolak");
        Func<string[], string> outputs = a => string.Join(",", DockerCommandLine.Parse(a).Outputs);
        Ok(outputs(new[] { "cp", "app:/tmp/a", "." }) == "." && outputs(new[] { "save", "-o", "a.tar", "x" }) == "a.tar" && outputs(new[] { "compose", "cp", "app:/a", @"sub\b" }) == @"sub\b"
            && outputs(new[] { "image", "save", "--output=a.tar", "x" }) == "a.tar" && outputs(new[] { "export", "-oa.tar", "x" }) == "a.tar", "keluaran ke Windows dikenali");
        Ok(T("image", "save", @"--output=k\a.tar", "x") == "image save --output=k/a.tar x" && T("load", "-i", @"k\a.tar") == "load -i k/a.tar" && outputs(new[] { "load", "-i", "a.tar" }) == ""
            && outputs(new[] { "cp", "a.txt", "app:/x" }) == "" && outputs(new[] { "cp", "app:/a", "-" }) == "", "path keluaran dan load -i diterjemahkan");
        Ok(Throws(() => T("cp", "app:/a", "/tmp/a")), "keluaran ke path di luar proyek ditolak");
        Ok(DockerCommandLine.Parse(new[] { "compose", "exec", "-T", "app", "touch", "x" }).MayWriteFiles && DockerCommandLine.Parse(new[] { "run", "x" }).MayWriteFiles
            && !DockerCommandLine.Parse(new[] { "compose", "ps" }).MayWriteFiles && !DockerCommandLine.Parse(new[] { "logs", "a" }).MayWriteFiles, "perintah yang bisa menghasilkan file");
        Ok(DockerCommandLine.Parse(new[] { "compose", "down" }).ChangesContainers && !DockerCommandLine.Parse(new[] { "compose", "logs", "-f" }).ChangesContainers, "perintah yang mengubah container");
        Ok(DockerCommandLine.Parse(new[] { "rm", "-f", "a" }).ChangesContainers && DockerCommandLine.Parse(new[] { "container", "stop", "a" }).ChangesContainers && !DockerCommandLine.Parse(new[] { "ps" }).ChangesContainers, "perintah container biasa");
        Ok(DockerCommandLine.Parse(new[] { "run", "-e", "TOKEN", "-e", "A=1", "x" }).EnvNames.Single() == "TOKEN", "variabel tanpa nilai");
        Ok(DockerCommandLine.Parse(new[] { "compose", "exec", "-T", "-e", "TOKEN", "app", "sh", "-e", "X" }).EnvNames.Single() == "TOKEN", "variabel tanpa nilai pada exec");
        Ok(string.Join(",", DockerCommandLine.Parse(new[] { "compose", "-f", @"a\b.yml", "--file=c.yml", "up" }).ComposeFiles) == @"a\b.yml,c.yml", "file compose dicatat seperti diketik");
        Ok(new[] { "-H", "--host", "--context", "-c" }.All(o => Throws(() => T(o, "x", "ps"))) && Throws(() => T("--host=tcp://x", "ps")), "tujuan selain VM ditolak");
        Ok(T() == "" && T("--version") == "--version" && T("run") == "run" && T("run", "-v") == "run -v" && T("compose", "-f") == "compose -f", "argumen kosong atau terpotong diserahkan ke docker");
        Ok(T("run", "-v", @".\a b:/c d", "x", "it's") == "run -v ./a b:/c d x it's" && DockerCommandLine.Parse(new[] { "run", "-v", @".\a b:/c", "x" }).Translate(FakeVm).Count == 4, "spasi di dalam argumen tidak memecah argumen");
    }
}
