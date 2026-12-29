using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using VmControl;

/// <summary>docker.exe sungguhan, dengan aplikasi palsu di ujung pipe.</summary>
static partial class Tests
{
    static string DockerExe([System.Runtime.CompilerServices.CallerFilePath] string here = null) =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here), "..", "artifacts", "cli", "docker.exe"));

    static ProcessStartInfo DockerStart(string config, string cwd, params string[] args)
    {
        var i = new ProcessStartInfo(DockerExe(), args)
        {
            WorkingDirectory = cwd,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        i.Environment["VMCONTROL_CONFIG"] = config;
        return i;
    }

    static async Task DockerProgram()
    {
        var root = TempDir();
        var config = Path.Combine(root, "config.json");
        var cmd = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        Func<string, CliMessage> run = a => new CliMessage { Type = "run", Exe = cmd, Arguments = a };
        // Menjalankan docker.exe dan membalasnya dengan pesan-pesan ini. "done" mengulang kode keluar yang diterima.
        Func<string, CliMessage[], Task<(int Code, string Out, string Err, CliMessage Request)>> play = async (input, replies) =>
        {
            using var server = new NamedPipeServerStream(CliProtocol.InstanceId(config), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var p = Process.Start(DockerStart(config, root, "compose", "up", "a b"));
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            p.StandardInput.Write(input);
            p.StandardInput.Close();
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
            var reader = new StreamReader(server);
            var request = await CliProtocol.Read(reader, default);
            foreach (var r in replies)
            {
                await CliProtocol.Write(server, r, default);
                if (r.Type == "run")
                    await CliProtocol.Write(server, new CliMessage { Type = "done", Code = (await CliProtocol.Read(reader, default)).Code }, default);
            }
            if (replies.Length > 0 && replies.Last().Type != "info")
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            server.Dispose();
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            return (p.ExitCode, await output, await error, request);
        };
        try
        {
            var a = await play("", new[] { new CliMessage { Type = "info", Text = "Menyalin..." }, run("/c echo halo& exit 7") });
            Ok(a.Out == "halo\r\n" && a.Err == "[VM Control] Menyalin...\r\n" && a.Code == 7, "docker.exe: keluaran, pesan, dan kode keluar " + a.Code);
            Ok(a.Request.Type == "request" && a.Request.Version == 1 && a.Request.Args.SequenceEqual(new[] { "compose", "up", "a b" }) && a.Request.Cwd == root && !a.Request.Tty && !a.Request.CanAsk
                && a.Request.Env.Keys.Any(k => k.Equals("PATH", StringComparison.OrdinalIgnoreCase)), "docker.exe: argumen, folder, dan lingkungan dikirim");
            a = await play("x1\r\n", new[] { run("/c findstr x") });
            Ok(a.Out == "x1\r\n" && a.Code == 0, "docker.exe: stdin diteruskan");
            a = await play("", new[] { new CliMessage { Type = "fail", Text = "pesan" } });
            Ok(a.Out == "" && a.Err.Contains("[VM Control] pesan") && a.Code == 1, "docker.exe: kegagalan ditulis ke stderr");
            a = await play("", new[] { new CliMessage { Type = "info", Text = "x" } });
            Ok(a.Code == 1, "docker.exe: terputus setelah pesan");
            using (var server = new NamedPipeServerStream(CliProtocol.InstanceId(config), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            using (var p = Process.Start(DockerStart(config, root, "ps")))
            {
                var error = p.StandardError.ReadToEndAsync();
                await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
                await CliProtocol.Read(new StreamReader(server), default);
                await CliProtocol.Write(server, new CliMessage { Type = "run", Exe = Path.Combine(root, "tidak-ada.exe"), Arguments = "" }, default);
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                Ok(p.ExitCode == 1 && (await error).StartsWith("[VM Control] ") && !(await error).Contains("   at "), "docker.exe: ssh yang tidak bisa dijalankan dijelaskan");
            }
            a = await play("", new CliMessage[0]);
            Ok(a.Out == "" && a.Err.Contains("open VM Control", StringComparison.OrdinalIgnoreCase) && a.Code == 1, "docker.exe: aplikasi tertutup di tengah jalan: " + a.Err.Trim());

            await DockerLanguage(config, root);

            using (var server = new NamedPipeServerStream(CliProtocol.InstanceId(config), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly))
            using (var p = Process.Start(DockerStart(config, root, "ps")))
            {
                await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
                await CliProtocol.Read(new StreamReader(server), default);
                await CliProtocol.Write(server, new CliMessage { Type = "run", Exe = Path.Combine(Environment.SystemDirectory, "PING.EXE"), Arguments = "-n 60 127.0.0.1" }, default);
                Func<Process> child = () => Process.GetProcessesByName("PING").FirstOrDefault(x => ParentOf(x.Id) == p.Id);
                Process c = null;
                bool started = await Eventually(() => (c = child()) != null);
                p.Kill();
                Ok(started && await Eventually(() => c.HasExited), "docker.exe dimatikan: ssh ikut berhenti");
            }
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>docker.exe dengan nama lain, seperti yang dipasang CliInstaller.</summary>
    static string VmcExe(string folder)
    {
        var exe = Path.Combine(folder, "vmc.exe");
        File.Copy(DockerExe(), exe, true);
        return exe;
    }

    static async Task VmcProgram()
    {
        var (me, other, admins) = (new SecurityIdentifier("S-1-5-21-1-2-3-1001"), new SecurityIdentifier("S-1-5-21-1-2-3-1002"), new SecurityIdentifier("S-1-5-32-544"));
        Ok(CliProtocol.Trusted(me, me, false) && CliProtocol.Trusted(me, me, true) && CliProtocol.Trusted(admins, me, true), "pipe milik akun sendiri diterima, juga di akun admin");
        Ok(!CliProtocol.Trusted(other, me, false) && !CliProtocol.Trusted(other, me, true) && !CliProtocol.Trusted(admins, me, false) && !CliProtocol.Trusted(null, me, true), "pipe milik akun lain ditolak");
        var root = TempDir();
        try
        {
            var config = Path.Combine(root, "config.json");
            var exe = VmcExe(root);
            async Task<(int Code, string Out, string Err, CliMessage Request, CliMessage Answer)> play(string input, CliMessage first, params string[] args)
            {
                using var server = new NamedPipeServerStream(CliProtocol.InstanceId(config), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                var start = DockerStart(config, root, args);
                start.FileName = exe;
                using var p = Process.Start(start);
                var output = p.StandardOutput.ReadToEndAsync();
                var error = p.StandardError.ReadToEndAsync();
                p.StandardInput.Write(input);
                p.StandardInput.Close();
                CliMessage request = null, answer = null;
                if (first != null)
                {
                    await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
                    var reader = new StreamReader(server);
                    request = await CliProtocol.Read(reader, default);
                    await CliProtocol.Write(server, first, default);
                    if (first.Type == "choose")
                    {
                        answer = await CliProtocol.Read(reader, default).WaitAsync(TimeSpan.FromSeconds(20));
                        await CliProtocol.Write(server, new CliMessage { Type = "done", Code = 3 }, default);
                    }
                }
                await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
                return (p.ExitCode, await output, await error, request, answer);
            }
            var done = new CliMessage { Type = "done" };
            var r = await play("", done, "docker", "compose", "up", "-d");
            Ok(r.Request.Type == "request" && r.Request.Vmc && string.Join(" ", r.Request.Args) == "compose up -d", "vmc docker: sama dengan docker");
            r = await play("", done, "php", "artisan", "migrate", "a b", "--x=App\\Models");
            Ok(r.Request.Type == "exec" && string.Join("|", r.Request.Args) == "php|artisan|migrate|a b|--x=App\\Models" && r.Request.Cwd == root, "vmc: perintah untuk container dikirim apa adanya");
            r = await play("", null);
            Ok(r.Code == 0 && r.Out.Contains("vmc init") && r.Out.Contains("vmc ping") && r.Out.Contains("vmc --help") && (await play("", null, "--help")).Out == r.Out && r.Out.Contains("vmc install php node") && r.Out.Contains("vmc docker compose up -d") && r.Err == "", "vmc tanpa argumen menjelaskan pemakaiannya, juga saat aplikasi tertutup");
            r = await play("", null, "--version");
            var built = FileVersionInfo.GetVersionInfo(exe).ProductVersion.Split('+')[0];
            Ok(r.Code == 0 && r.Err == "" && r.Out.Replace("\r", "") is var said && said.StartsWith("vmc " + built + "\n") && said.EndsWith("fshvmc26 | co Authored by Claude Code\n"), "vmc --version, juga saat aplikasi tertutup: " + r.Out);
            var choose = new CliMessage { Type = "choose", Text = "Yang mana?", Args = ["app", "antrean"] };
            r = await play("9\r\nx\r\n2\r\n", choose, "ls");
            Ok(r.Answer.Code == 2 && r.Code == 3 && r.Err.Contains("  2. antrean") && r.Err.Split("Number (1-2):").Length == 4, "pilihan ditanya ulang sampai benar: " + r.Err);
            r = await play("", choose, "ls");
            Ok(r.Answer.Code == 0, "tanpa jawaban: tidak memilih apa pun");
        }
        finally { await DeleteSoon(root); }
    }

    static async Task DockerLanguage(string config, string root)
    {
        Func<Task<string>> closed = async () =>
        {
            using var p = Process.Start(DockerStart(config, root, "ps"));
            p.StandardInput.Close();
            var error = await p.StandardError.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(20));
            await p.WaitForExitAsync();
            return error.Trim();
        };
        Func<string, Task<(string Err, bool Yes)>> ask = async input =>
        {
            using var server = new NamedPipeServerStream(CliProtocol.InstanceId(config), PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var p = Process.Start(DockerStart(config, root, "ps"));
            var error = p.StandardError.ReadToEndAsync();
            p.StandardInput.Write(input + "\r\n");
            p.StandardInput.Close();
            await server.WaitForConnectionAsync().WaitAsync(TimeSpan.FromSeconds(20));
            var reader = new StreamReader(server);
            await CliProtocol.Read(reader, default);
            await CliProtocol.Write(server, new CliMessage { Type = "ask", Text = "?" }, default);
            var answer = await CliProtocol.Read(reader, default).WaitAsync(TimeSpan.FromSeconds(20));
            await CliProtocol.Write(server, new CliMessage { Type = "done" }, default);
            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            return (await error, answer.Yes);
        };
        const string english = "[VM Control] VM Control is not running and its location is unknown. Open VM Control, then try again.";
        Ok(await closed() == english, "docker.exe: tanpa file setelan berbahasa Inggris");
        File.WriteAllText(config, "{ \"Language\": ");
        Ok(await closed() == english, "docker.exe: setelan rusak tidak menghentikan perintah");
        File.WriteAllText(config, "{ \"Language\": \"id\" }");
        var said = await closed();
        Ok(said == english, "docker.exe: tetap bahasa Inggris saat aplikasinya berbahasa Indonesia: " + said);
        bool yes = true;
        foreach (var word in new[] { "y", "ya", "YES" })
        {
            var a = await ask(word);
            yes &= a.Yes && a.Err.Contains("? (y/n)");
        }
        Ok(yes && !(await ask("n")).Yes && !(await ask("t")).Yes, "docker.exe: pertanyaan Inggris menerima y, ya, dan yes");
        using (File.Open(config, FileMode.Open, FileAccess.Read, FileShare.None))
            Ok(await closed() == english, "docker.exe: setelan yang terkunci tidak menghentikan perintah");
        File.Delete(config);
    }

    static int ParentOf(int pid)
    {
        using var s = new System.Management.ManagementObjectSearcher("select ParentProcessId from Win32_Process where ProcessId=" + pid);
        foreach (var o in s.Get())
            return Convert.ToInt32(o["ParentProcessId"]);
        return 0;
    }
}
