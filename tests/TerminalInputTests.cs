using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Path dan variabel dari terminal Windows, termasuk Git Bash.</summary>
static partial class Tests
{
    static void TerminalInputs()
    {
        var root = TempDir();
        try
        {
            var src = Directory.CreateDirectory(Path.Combine(root, "toko", "Src")).FullName;
            var dir = Path.GetDirectoryName(src);
            File.WriteAllText(Path.Combine(src, "A.php"), "");
            var p = new ProjectConfig { Name = "Toko", WindowsDir = dir, VmDir = "/home/dev/toko" };
            var app = new ServiceContainer("a", "app", "running", "", [("/home/dev/toko", "/var/www")]);
            string to(string typed, bool bash = false) => TerminalInput.Argument(typed, p, app.Inside, bash);
            var slash = dir.Replace('\\', '/');
            var posix = "/" + char.ToLowerInvariant(slash[0]) + slash.Substring(2);

            Ok(to(dir + @"\src\a.php") == "/var/www/Src/A.php" && to(slash + "/Src/A.php") == "/var/www/Src/A.php" && to(dir) == "/var/www" && to(dir + @"\Src\") == "/var/www/Src/", "path absolut menjadi path container, huruf sesuai disk");
            Ok(to("--file=" + dir + @"\Src\A.php") == "--file=/var/www/Src/A.php" && to("LETAK=" + src) == "LETAK=/var/www/Src", "path di belakang tanda sama dengan");
            Ok(to(dir + @"\src\a.php::App\Uji") == @"/var/www/Src/A.php::App\Uji" && to(dir + @"\src\a.php:12") == "/var/www/Src/A.php:12", "nama tes dan nomor baris di belakang path tetap");
            foreach (var same in new[] { @"D:\lain\a.php", dir + @"-2\a.php", @"App\Models\User", "/etc/hosts", "http://localhost:8000/x", "a:b", "", "echo 'C:\\x';", posix + "/Src" })
                Ok(to(same) == same, "dibiarkan: " + same);
            Ok(to(@".\artisan") == "./artisan", "path relatif tetap diterjemahkan");
            Ok(TerminalInput.Argument(dir + @"\a", p, _ => null, false) == dir + @"\a", "folder yang tidak dipasang ke container dibiarkan");
            Ok(to(posix + "/src/a.php", true) == "/var/www/Src/A.php" && to("--file=" + posix + "/Src", true) == "--file=/var/www/Src" && to("/etc/hosts", true) == "/etc/hosts" && to("/c", true) == "/c", "Git Bash: /c/folder dikenali, path Linux dibiarkan");

            var docker = DockerCommandLine.Parse(["run", "-v", "/c/toko:/app", "x", "ls", "/c/toko"], true);
            Ok(string.Join(" ", docker.Translate(x => "<" + x + ">")) == "run -v <C:/toko>:/app x ls /c/toko" && docker.NeedsProject, "Git Bash: volume docker, perintah di container dibiarkan");
            Ok(!DockerCommandLine.Parse(["run", "-v", "/c/toko:/app", "x"]).NeedsProject, "di luar Git Bash: /c/toko adalah path Linux");
            Ok(DockerCommandLine.Parse(["compose", "-f", "/c/toko/a.yml", "up"], true).ComposeFiles.Single() == "C:/toko/a.yml", "Git Bash: file compose");

            File.WriteAllText(Path.Combine(dir, ".env"), "APP_KEY=x\r\nDB_HOST=\"127.0.0.1\"\r\n# LAIN=1\r\nHOSTNAME=a\r\nexport MODE=a\r\n");
            File.WriteAllText(Path.Combine(dir, ".env.example"), "APP_KEY=\nDARI_CONTOH=\n");
            var env = new Dictionary<string, string> { ["app_env"] = "testing", ["DB_HOST"] = "127.0.0.1", ["MODE"] = "b c", ["LAIN"] = "1", ["HOSTNAME"] = "laptop", ["PATH"] = "x", ["DARI_CONTOH"] = "1" };
            var got = string.Join("|", TerminalInput.Variables(p, src, env, []));
            Ok(got == "APP_ENV=testing|DARI_CONTOH=1|MODE=b c", "variabel yang dikenal proyek ikut, yang sama dengan .env dan milik terminal tidak: " + got);
            Ok(TerminalInput.Variables(p, src, env, ["MODE=z"]).All(v => !v.StartsWith("MODE=")), "yang ditulis lewat -e tidak ditimpa");
            Ok(TerminalInput.Variable("lain", env) == "lain=1" && TerminalInput.Variable("A=b=c", env) == "A=b=c" && TerminalInput.Variable("A=", env) == "A=", "-e NAMA dan -e NAMA=nilai");
            Ok(Throws(() => TerminalInput.Variable("TIDAK_ADA", env)) && Throws(() => TerminalInput.Variable("a b=c", env)) && Throws(() => TerminalInput.Variable("=c", env)), "-e yang kosong atau salah dijelaskan");
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>bash.exe milik Git, atau null. Yang di System32 adalah WSL.</summary>
    static string GitBashExe() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(d => d.Length > 0)
        .SelectMany(d => new[] { Path.Combine(d, "bash.exe"), Path.Combine(d, "..", "bin", "bash.exe") }).Select(Path.GetFullPath)
        .Concat(new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.LocalApplicationData }.SelectMany(f => new[] { "Git", @"Programs\Git" }.Select(g => Path.Combine(Environment.GetFolderPath(f), g, "bin", "bash.exe"))))
        .FirstOrDefault(f => f.Contains(@"\Git\", StringComparison.OrdinalIgnoreCase) && File.Exists(f));

    static async Task<(int Code, string Out, string Err)> RunGitBash(string exe, string config, string cwd, string command)
    {
        var folder = Path.GetDirectoryName(exe);
        File.WriteAllText(Path.Combine(folder, "vmc"), TerminalInput.GitBashScript);
        var start = DockerStart(config, cwd, "-c", command);
        start.FileName = GitBashExe();
        start.Environment["PATH"] = folder + ";" + Environment.GetEnvironmentVariable("PATH");
        using var p = Process.Start(start);
        var output = p.StandardOutput.ReadToEndAsync();
        var error = p.StandardError.ReadToEndAsync();
        p.StandardInput.Close();
        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
        return (p.ExitCode, (await output).Replace("\r", "").Trim(), (await error).Trim());
    }

    static async Task GitBashProgram()
    {
        if (GitBashExe() == null)
        {
            Console.WriteLine("      dilewati: Git Bash tidak ada di komputer ini");
            return;
        }
        var root = TempDir();
        try
        {
            var config = Path.Combine(root, "config.json");
            var exe = VmcExe(Directory.CreateDirectory(Path.Combine(root, "a b")).FullName);
            using var server = new NamedPipeServerStream(CliProtocol.InstanceId(config), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var run = RunGitBash(exe, config, root, "vmc ls /etc/hosts --file=/tmp/x 'a b' \"\"");
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
            var q = await CliProtocol.Read(new StreamReader(server), default);
            await CliProtocol.Write(server, new CliMessage { Type = "done", Code = 5 }, default);
            var r = await run;
            Ok(string.Join("|", q.Args) == "ls|/etc/hosts|--file=/tmp/x|a b|" && TerminalInput.FromGitBash(q.Env) && q.Cwd == root && r.Code == 5, "Git Bash: argumen apa adanya, dan kode keluar diteruskan: " + string.Join("|", q.Args) + " " + r.Err);
        }
        finally { await DeleteSoon(root); }
    }
}
