using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Perintah docker dan vmc di terminal Windows: program yang sama, dibedakan dari nama filenya. Semua keputusan ada di VM Control; program ini hanya mengirim argumen,
/// menampilkan pesan, dan menjalankan ssh.exe di terminal yang sama.
/// </summary>
static class Program
{
    static volatile bool running, cancelled;

    static async Task<int> Main(string[] args)
    {
        // Ctrl+C sudah sampai ke ssh.exe lewat terminal. Program ini menunggu supaya kode keluarnya tidak hilang.
        Console.CancelKeyPress += (s, e) =>
        {
            cancelled = true;
            e.Cancel = running;
        };
        var custom = Environment.GetEnvironmentVariable("VMCONTROL_CONFIG");
        var config = string.IsNullOrEmpty(custom) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMControl", "config.json") : custom;
        Lang.Use(Language.English); // terminal selalu berbahasa Inggris
        var type = "request";
        bool vmc = Path.GetFileNameWithoutExtension(Environment.ProcessPath).Equals("vmc", StringComparison.OrdinalIgnoreCase);
        if (vmc)
        {
            if (args.Length == 0 || args[0] is "-h" or "--help")
            {
                Console.WriteLine(CliText.VmcUsage);
                return 0;
            }
            if (args.Length == 1 && args[0] == "--version")
            {
                ShowVersion();
                return 0;
            }
            // "vmc docker ..." sama dengan "docker ...", tetapi hanya di folder proyek terdaftar. Selain itu dijalankan di container proyek.
            if (args[0].Equals("docker", StringComparison.OrdinalIgnoreCase))
                args = args[1..];
            else
                type = "exec";
        }
        try
        {
            using var pipe = await Connect(config, custom);
            return await Talk(pipe, type, args, vmc);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return Fail(CliText.CliCannotRun(e.Message));
        }
        catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException || e is InvalidOperationException)
        {
            return Fail(e is InvalidOperationException ? e.Message : CliText.CliUnreachable(e.Message));
        }
    }

    static void ShowVersion()
    {
        var old = Console.OutputEncoding;
        if (!Console.IsOutputRedirected)
            Console.OutputEncoding = System.Text.Encoding.UTF8; // tanda hak cipta tidak ada di halaman kode bawaan terminal
        var version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion.Split('+')[0];
        Console.WriteLine("vmc " + version + "\n©fshvmc26 | co Authored by Claude Code");
        if (!Console.IsOutputRedirected)
            Console.OutputEncoding = old;
    }

    static void Say(string text) => Console.Error.WriteLine("[VM Control] " + text);

    static int Fail(string text)
    {
        Say(text);
        return 1;
    }

    /// <returns>Nomor pilihannya mulai dari 1, atau 0 jika tidak dijawab.</returns>
    static int Choose(string text, string[] options)
    {
        Say(text);
        for (int i = 0; i < options.Length; i++)
            Console.Error.WriteLine("  " + (i + 1) + ". " + options[i]);
        while (true)
        {
            Console.Error.Write("[VM Control] " + CliText.CliNumber(options.Length) + " ");
            var line = Console.ReadLine();
            if (string.IsNullOrWhiteSpace(line))
                return 0;
            if (int.TryParse(line.Trim(), out int n) && n >= 1 && n <= options.Length)
                return n;
        }
    }

    static async Task<NamedPipeClientStream> Connect(string config, string custom)
    {
        var name = CliProtocol.InstanceId(config);
        try
        {
            return await Open(name, 500);
        }
        catch (TimeoutException) { }

        var note = Path.Combine(AppContext.BaseDirectory, "app.path");
        var app = File.Exists(note) ? File.ReadAllText(note).Trim() : "";
        if (!File.Exists(app))
            throw new InvalidOperationException(CliText.CliNotRunning);
        Say(CliText.CliOpening);
        var start = new ProcessStartInfo(app) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(app) };
        start.ArgumentList.Add("--tray");
        if (!string.IsNullOrEmpty(custom))
        {
            start.ArgumentList.Add("--config");
            start.ArgumentList.Add(custom);
        }
        Process.Start(start)?.Dispose();
        try
        {
            return await Open(name, 30000);
        }
        catch (TimeoutException) { throw new InvalidOperationException(CliText.CliNotReady); }
    }

    static async Task<NamedPipeClientStream> Open(string name, int timeout)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        try
        {
            await pipe.ConnectAsync(timeout);
            using var me = WindowsIdentity.GetCurrent();
            var owner = (SecurityIdentifier)pipe.GetAccessControl().GetOwner(typeof(SecurityIdentifier));
            if (!CliProtocol.Trusted(owner, me.User, new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)))
                throw new UnauthorizedAccessException();
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    static async Task<int> Talk(Stream pipe, string type, string[] args, bool vmc)
    {
        var env = new Dictionary<string, string>();
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string)e.Value;
        await CliProtocol.Write(pipe, new CliMessage
        {
            Type = type,
            Vmc = vmc,
            Version = CliProtocol.Version,
            Args = args,
            Cwd = Environment.CurrentDirectory,
            Env = env,
            Tty = !Console.IsInputRedirected && !Console.IsOutputRedirected,
            CanAsk = !Console.IsInputRedirected && !Console.IsErrorRedirected
        }, CancellationToken.None);

        int? code = null;
        using var reader = new StreamReader(pipe);
        var next = CliProtocol.Read(reader, CancellationToken.None);
        for (CliMessage m; (m = await next) != null;)
        {
            next = null;
            switch (m.Type)
            {
                case "info":
                    Say(m.Text);
                    break;
                case "ask":
                    Console.Error.Write("[VM Control] " + m.Text + " " + CliText.CliYesNo + " ");
                    var answer = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
                    await CliProtocol.Write(pipe, new CliMessage { Type = "answer", Yes = answer == "y" || answer == "ya" || answer == "yes" }, CancellationToken.None);
                    break;
                case "choose":
                    await CliProtocol.Write(pipe, new CliMessage { Type = "answer", Code = Choose(m.Text, m.Args) }, CancellationToken.None);
                    break;
                case "run":
                    running = true;
                    var ssh = Task.Run(() => SshProcess.Run(m.Exe, m.Arguments));
                    // Alamat aplikasi baru diketahui selagi perintahnya berjalan.
                    next = CliProtocol.Read(reader, CancellationToken.None);
                    while (await Task.WhenAny(ssh, next) == next && next.IsCompletedSuccessfully && next.Result is { Type: "info" } news)
                    {
                        Say(news.Text);
                        next = CliProtocol.Read(reader, CancellationToken.None);
                    }
                    code = await ssh;
                    running = false;
                    // Ctrl+C tanpa terminal penuh mematikan ssh.exe, bukan prosesnya di VM.
                    // Pipa yang ditutup tanpa "exit" membuat VM Control menghentikannya.
                    if (cancelled && (code < 0 || code == 255))
                        return 130;
                    await CliProtocol.Write(pipe, new CliMessage { Type = "exit", Code = code.Value }, CancellationToken.None);
                    break;
                case "done":
                    return m.Code;
                case "fail":
                    return Fail(m.Text);
            }
            next ??= CliProtocol.Read(reader, CancellationToken.None);
        }
        return code ?? Fail(CliText.CliConnectionLost);
    }
}
