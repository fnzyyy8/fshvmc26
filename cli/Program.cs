using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Perintah docker di terminal Windows. Semua keputusan ada di VM Control; program ini hanya mengirim argumen,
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
        try
        {
            using var pipe = await Connect();
            return await Talk(pipe, args);
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            return Fail("Program yang dibutuhkan tidak bisa dijalankan: " + e.Message);
        }
        catch (Exception e) when (e is IOException || e is TimeoutException || e is UnauthorizedAccessException || e is InvalidOperationException)
        {
            return Fail(e is InvalidOperationException ? e.Message : "Tidak bisa menghubungi VM Control (" + e.Message + "). Buka VM Control, lalu ulangi.");
        }
    }

    static void Say(string text) => Console.Error.WriteLine("[VM Control] " + text);

    static int Fail(string text)
    {
        Say(text);
        return 1;
    }

    static async Task<NamedPipeClientStream> Connect()
    {
        var custom = Environment.GetEnvironmentVariable("VMCONTROL_CONFIG");
        var config = string.IsNullOrEmpty(custom) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMControl", "config.json") : custom;
        var name = CliProtocol.InstanceId(config);
        try
        {
            return await Open(name, 500);
        }
        catch (TimeoutException) { }

        var note = Path.Combine(AppContext.BaseDirectory, "app.path");
        var app = File.Exists(note) ? File.ReadAllText(note).Trim() : "";
        if (!File.Exists(app))
            throw new InvalidOperationException("VM Control belum berjalan dan letaknya tidak diketahui. Buka VM Control, lalu ulangi.");
        Say("Membuka VM Control...");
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
        catch (TimeoutException) { throw new InvalidOperationException("VM Control belum siap setelah 30 detik. Buka VM Control, lalu ulangi."); }
    }

    static async Task<NamedPipeClientStream> Open(string name, int timeout)
    {
        var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            await pipe.ConnectAsync(timeout);
            return pipe;
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    static async Task<int> Talk(Stream pipe, string[] args)
    {
        var env = new Dictionary<string, string>();
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            env[(string)e.Key] = (string)e.Value;
        await CliProtocol.Write(pipe, new CliMessage
        {
            Type = "request",
            Version = CliProtocol.Version,
            Args = args,
            Cwd = Environment.CurrentDirectory,
            Env = env,
            Tty = !Console.IsInputRedirected && !Console.IsOutputRedirected,
            CanAsk = !Console.IsInputRedirected && !Console.IsErrorRedirected
        }, CancellationToken.None);

        int? code = null;
        using var reader = new StreamReader(pipe);
        for (CliMessage m; (m = await CliProtocol.Read(reader, CancellationToken.None)) != null;)
            switch (m.Type)
            {
                case "info":
                    Say(m.Text);
                    break;
                case "ask":
                    Console.Error.Write("[VM Control] " + m.Text + " (y/t) ");
                    var answer = (Console.ReadLine() ?? "").Trim().ToLowerInvariant();
                    await CliProtocol.Write(pipe, new CliMessage { Type = "answer", Yes = answer == "y" || answer == "ya" || answer == "yes" }, CancellationToken.None);
                    break;
                case "run":
                    running = true;
                    code = SshProcess.Run(m.Exe, m.Arguments);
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
        return code ?? Fail("Sambungan ke VM Control terputus. Buka VM Control, lalu ulangi.");
    }
}
