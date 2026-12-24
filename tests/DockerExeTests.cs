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

    static int ParentOf(int pid)
    {
        using var s = new System.Management.ManagementObjectSearcher("select ParentProcessId from Win32_Process where ProcessId=" + pid);
        foreach (var o in s.Get())
            return Convert.ToInt32(o["ParentProcessId"]);
        return 0;
    }
}
