using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Menjalankan perintah di VM lewat SSH.</summary>
public class SshClient : IDisposable
{
    static readonly string Sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
    public static readonly string SshExe = Path.Combine(Sys, "OpenSSH", "ssh.exe");

    readonly AppConfig Cfg;
    readonly SshConnection shared;
    public SshClient(AppConfig cfg)
    {
        Cfg = cfg;
        shared = new SshConnection(() => new SshConnection.Endpoint(Cfg.User, Cfg.SshPort, Key, KnownHostsFile), detail => Trouble?.Invoke(detail));
    }

    public string User => Cfg.User;
    public string DataDir => Cfg.DataDir;
    public string Key => Path.Combine(Cfg.QemuDir, "vm", "id_ed25519");

    string KnownHostsFile => Path.Combine(Cfg.DataDir, "known_hosts");

    public string Options(bool batch)
    {
        var known = KnownHostsFile.Replace('\\', '/');
        return "-i \"" + Key + "\" -p " + Cfg.SshPort +
            " -o StrictHostKeyChecking=accept-new -o \"UserKnownHostsFile=\\\"" + known + "\\\"\"" +
            " -o LogLevel=INFO -o ConnectTimeout=10 -o ServerAliveInterval=20 -o IdentitiesOnly=yes" +
            (batch ? " -o BatchMode=yes" : "");
    }

    public string Target => Cfg.User + "@127.0.0.1";

    static string Wrap(string script, bool root) =>
        (root ? "sudo -n " : "") + "setsid -w bash -c \"$(echo " + Convert.ToBase64String(Encoding.UTF8.GetBytes(script.Replace("\r", ""))) + " | base64 -d)\"";

    /// <summary>Untuk argumen ssh.exe. Skrip dikirim sebagai base64 agar tidak terpengaruh aturan tanda kutip Windows.</summary>
    public static string RemoteCommand(string script, bool root) => "\"" + Wrap(script, root).Replace("\"", "\\\"") + "\"";

    /// <summary>
    /// Seperti RemoteCommand, tetapi tetap terhubung ke terminal: Ctrl+C dan ukuran jendela sampai ke programnya.
    /// "exec" membuat skrip menjadi pemimpin grup prosesnya sendiri.
    /// </summary>
    public static string TerminalCommand(string script)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(script.Replace("\r", "")));
        return "\"exec bash -c \\\"$(echo " + b64 + " | base64 -d)\\\"\"";
    }

    /// <summary>Lewat koneksi bersama. Stdin kosong, supaya perintah yang membacanya tidak menunggu selamanya.</summary>
    public Task<CmdResult> Run(string script, int timeoutSec = 60, bool root = false, Action<string> onLine = null,
        CancellationToken ct = default(CancellationToken)) => shared.Run(Wrap(script, root) + " </dev/null", timeoutSec, onLine, ct);

    /// <summary>Lewat ssh.exe tersendiri, untuk perintah yang harus selesai walaupun aplikasi ditutup.</summary>
    public async Task<CmdResult> RunProcess(string script, int timeoutSec)
    {
        for (int attempt = 1; ; attempt++)
        {
            var r = await ProcessRunner.Exec(SshExe, Options(true) + " " + Target + " " + RemoteCommand(script, false), timeoutSec * 1000, null, CancellationToken.None);
            if (attempt == 4 || r.TimedOut || !Refused(r.Code, r.Err))
                return r;
            await Task.Delay(500 * attempt);
        }
    }

    /// <summary>Ditutup sebelum login, jadi perintahnya pasti belum berjalan dan aman diulang.</summary>
    public static bool Refused(int code, string err) => code == 255 && EarlyEnds.Any(err.Contains);
    static readonly string[] EarlyEnds = { "Connection closed by 127.0.0.1", "Connection reset by 127.0.0.1", "kex_exchange_identification", "banner exchange", "ssh: connect to host" };

    public void OpenTerminal(string remoteCommand)
    {
        var args = Options(false) + " -t " + Target;
        if (!string.IsNullOrEmpty(remoteCommand))
            args += " \"" + remoteCommand + "\"";
        Process.Start(new ProcessStartInfo(SshExe, args) { UseShellExecute = true });
    }

    public void OpenTerminalAt(string dir) => OpenTerminal("cd " + dir + " && exec bash -l");

    /// <summary>
    /// Untuk perintah panjang: meneruskan tiap baris keluaran, dan menghentikan prosesnya di VM jika dibatalkan.
    /// onLine dipanggil dari thread lain.
    /// </summary>
    public async Task Stream(string script, bool root, int timeoutSec, Action<string> onLine, CancellationToken ct)
    {
        string pid = null;
        Action<string> line = l =>
        {
            if (l.StartsWith("@@PID "))
            {
                pid = l.Substring(6).Trim();
                return;
            }
            if (ct.IsCancellationRequested && l.StartsWith("setsid: child"))
                return;
            onLine(l);
        };
        using (ct.Register(() =>
        {
            if (pid != null && Regex.IsMatch(pid, @"^\d+\z"))
                _ = Run("kill -TERM -- -" + pid, 20, true);
        }))
        {
            // Beri waktu proses di VM berhenti sendiri sebelum koneksinya diputus.
            var late = new CancellationTokenSource();
            using (ct.Register(() => late.CancelAfter(15000)))
            {
                var r = await Run("echo \"@@PID $$\"\n" + script, timeoutSec, root, line, late.Token);
                if (!ct.IsCancellationRequested && !r.Ok)
                    throw r.TimedOut ? new Exception(T.TimedOut) : new ExitCodeException(r.Code, r.Detail != null ? r.Message : T.ExitedWith(r.Code, r.Message.Split('\n').Last()));
            }
        }
    }

    /// <summary>Rincian teknis koneksi yang gagal, untuk log. Dipanggil dari thread lain.</summary>
    public event Action<string> Trouble;

    /// <summary>Kesalahan dari perintah lewat koneksi bersama. Pesan koneksi dan batas waktu sudah menyebut tindakannya.</summary>
    public Exception Failure(string what, CmdResult r) =>
        r.TimedOut || r.Detail != null ? new Exception(what + ": " + r.Message) : Because(what, r.Code, r.Message);

    /// <summary>Kesalahan dari ssh.exe tersendiri. Kode 255 berarti koneksinya yang gagal.</summary>
    public Exception Failure(string what, int code, string err)
    {
        if (code != 255)
            return Because(what, code, err);
        if (err.Trim().Length > 0)
            shared.Tell(err.Trim());
        return new Exception(what + ": " + T.ConnectionLost);
    }

    static Exception Because(string what, int code, string reason)
    {
        reason = reason.Trim().TrimEnd('.');
        return new Exception(reason.Length > 0 ? T.FailedBecause(what, reason) : what + ": " + T.AnswerIncomplete(code));
    }

    public void Dispose() => shared.Dispose();
}
