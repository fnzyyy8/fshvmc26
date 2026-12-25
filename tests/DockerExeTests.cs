using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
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
            Ok(a.Out == "" && a.Err.Contains("buka VM Control", StringComparison.OrdinalIgnoreCase) && a.Code == 1, "docker.exe: aplikasi tertutup di tengah jalan: " + a.Err.Trim());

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
        const string indonesian = "[VM Control] VM Control belum berjalan dan letaknya tidak diketahui. Buka VM Control, lalu ulangi.";
        const string english = "[VM Control] VM Control is not running and its location is unknown. Open VM Control, then try again.";
        Ok(await closed() == indonesian, "docker.exe: tanpa file setelan memakai Indonesia");
        Ok((await ask("ya")).Err.Contains("? (y/t)"), "docker.exe: pertanyaan Indonesia");
        File.WriteAllText(config, "{ \"Cpus\": 2 }");
        Ok(await closed() == indonesian, "docker.exe: setelan lama tanpa bahasa memakai Indonesia");
        File.WriteAllText(config, "{ \"Language\": ");
        Ok(await closed() == indonesian, "docker.exe: setelan rusak tidak menghentikan perintah");
        File.WriteAllText(config, "{ \"Language\": \"en\" }");
        var said = await closed();
        Ok(said == english, "docker.exe: bahasa Inggris dari setelan: " + said);
        bool yes = true;
        foreach (var word in new[] { "y", "ya", "YES" })
        {
            var a = await ask(word);
            yes &= a.Yes && a.Err.Contains("? (y/n)");
        }
        Ok(yes && !(await ask("n")).Yes && !(await ask("t")).Yes, "docker.exe: pertanyaan Inggris menerima y, ya, dan yes");
        using (File.Open(config, FileMode.Open, FileAccess.Read, FileShare.None))
            Ok(CliText.FromConfig(config) == Language.Indonesian && await closed() == indonesian, "docker.exe: setelan yang terkunci tidak menghentikan perintah");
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
