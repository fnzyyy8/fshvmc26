using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public class CmdResult
{
    public int Code;
    public string Out = "";
    public string Err = "";
    public bool TimedOut;
    /// <summary>Kesalahan asli saat koneksinya yang gagal, untuk log. null jika perintahnya sendiri yang gagal.</summary>
    public string Detail;
    /// <summary>VM menolak kunci aplikasi.</summary>
    public bool LoginRefused;
    /// <summary>Kunci VM bukan yang tersimpan.</summary>
    public bool KeyChanged;
    public bool Ok => Code == 0 && !TimedOut;
    public string Message
    {
        get
        {
            if (TimedOut)
                return T.TimedOut;
            var s = (Err.Trim().Length > 0 ? Err : Out).Trim();
            return s.Length > 1500 ? s.Substring(s.Length - 1500) : s;
        }
    }
}

/// <summary>Menjalankan program Windows tanpa jendela.</summary>
public static class ProcessRunner
{
    public static Task<CmdResult> Exec(string exe, string args, int timeoutMs, Action<string> onLine, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            var r = new CmdResult();
            var so = new StringBuilder();
            var se = new StringBuilder();
            using (var p = new Process())
            {
                p.StartInfo = Hidden(exe, args);
                p.OutputDataReceived += (s, e) => { if (e.Data != null) { lock (so) so.Append(e.Data).Append('\n'); if (onLine != null) onLine(e.Data); } };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) { lock (se) se.Append(e.Data).Append('\n'); if (onLine != null) onLine(e.Data); } };
                p.Start();
                p.StandardInput.Close();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                using (ct.Register(() => TryKill(p)))
                {
                    if (!p.WaitForExit(timeoutMs))
                    {
                        r.TimedOut = true;
                        TryKill(p);
                    }
                    p.WaitForExit();
                }
                r.Code = p.ExitCode;
            }
            r.Out = so.ToString();
            r.Err = se.ToString();
            return r;
        });
    }

    public static ProcessStartInfo Hidden(string exe, string args)
    {
        return new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
    }

    public static void TryKill(Process p)
    {
        try
        {
            if (!p.HasExited)
                p.Kill();
        }
        catch (InvalidOperationException) { }
        catch (Win32Exception) { }
    }
}
