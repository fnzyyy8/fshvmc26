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
public class SshClient
{
    static readonly string Sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
    public static readonly string SshExe = Path.Combine(Sys, "OpenSSH", "ssh.exe");

    readonly AppConfig Cfg;
    public SshClient(AppConfig cfg) { Cfg = cfg; }

    public string User => Cfg.User;
    public string DataDir => Cfg.DataDir;
    public string Key => Path.Combine(Cfg.QemuDir, "vm", "id_ed25519");

    public string Options(bool batch)
    {
        var known = Path.Combine(Cfg.DataDir, "known_hosts").Replace('\\', '/');
        return "-i \"" + Key + "\" -p " + Cfg.SshPort +
            " -o StrictHostKeyChecking=accept-new -o \"UserKnownHostsFile=\\\"" + known + "\\\"\"" +
            " -o LogLevel=INFO -o ConnectTimeout=10 -o ServerAliveInterval=20 -o IdentitiesOnly=yes" +
            (batch ? " -o BatchMode=yes" : "");
    }

    public string Target => Cfg.User + "@127.0.0.1";

    /// <summary>Skrip dikirim sebagai base64 agar tidak terpengaruh aturan tanda kutip Windows.</summary>
    public static string RemoteCommand(string script, bool root)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(script.Replace("\r", "")));
        return "\"" + (root ? "sudo -n " : "") + "setsid -w bash -c \\\"$(echo " + b64 + " | base64 -d)\\\"\"";
    }

    /// <summary>
    /// Seperti RemoteCommand, tetapi tetap terhubung ke terminal: Ctrl+C dan ukuran jendela sampai ke programnya.
    /// "exec" membuat skrip menjadi pemimpin grup prosesnya sendiri.
    /// </summary>
    public static string TerminalCommand(string script)
    {
        var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(script.Replace("\r", "")));
        return "\"exec bash -c \\\"$(echo " + b64 + " | base64 -d)\\\"\"";
    }

    public async Task<CmdResult> Run(string script, int timeoutSec = 60, bool root = false, Action<string> onLine = null,
        CancellationToken ct = default(CancellationToken))
    {
        for (int attempt = 1; ; attempt++)
        {
            var r = await ProcessRunner.Exec(SshExe, Options(true) + " " + Target + " " + RemoteCommand(script, root), timeoutSec * 1000, onLine, ct);
            if (attempt == 4 || r.TimedOut || ct.IsCancellationRequested || !Refused(r.Code, r.Err))
                return r;
            await Task.Delay(500 * attempt);
        }
    }

    /// <summary>Ditutup sebelum login, jadi perintahnya pasti belum berjalan dan aman diulang.</summary>
    public static bool Refused(int code, string err) => code == 255 && (err.Contains("Connection closed by 127.0.0.1") || err.Contains("kex_exchange_identification"));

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
                    throw new Exception(r.TimedOut ? "Waktu habis." : "Kode keluar " + r.Code + ". " + r.Message.Split('\n').Last());
            }
        }
    }
}
