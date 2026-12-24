using System;
using System.Diagnostics;

namespace VmControl;

/// <summary>Mengikuti log secara langsung. Proses di VM ikut berhenti saat koneksi ditutup.</summary>
public class LogStream : IDisposable
{
    readonly Process p;
    readonly System.Threading.Timer alive;
    volatile bool closed;
    public bool Ended { get { try { return p.HasExited; } catch (InvalidOperationException) { return true; } } }

    /// <summary>
    /// "docker logs -f" yang sepi tidak sadar koneksinya putus dan akan menumpuk di VM.
    /// Karena itu stdin dipakai sebagai penanda: begitu tertutup, atau tidak ada tanda hidup selama
    /// "idle" detik (aplikasi mati mendadak), seluruh grup prosesnya dihentikan.
    /// </summary>
    public static string Script(string command, int idle = 90) =>
        "exec 3<&0\n" +
        "{ while read -r -t " + idle + " _ <&3; do :; done; kill -TERM -- -$$; } >/dev/null 2>&1 &\n" +
        "{ " + command + "; } 2>&1 </dev/null 3<&-";

    public LogStream(SshClient ssh, string command, Action<string> onLine)
    {
        p = new Process { StartInfo = ProcessRunner.Hidden(SshClient.SshExe, ssh.Options(true) + " " + ssh.Target + " " + SshClient.RemoteCommand(Script(command), false)) };
        DataReceivedEventHandler h = (s, e) => { if (e.Data != null && !closed) onLine(e.Data); };
        p.OutputDataReceived += h;
        p.ErrorDataReceived += h;
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        alive = new System.Threading.Timer(x => Beat(), null, 25000, 25000);
    }

    void Beat()
    {
        try
        {
            if (!closed)
            { p.StandardInput.Write("\n"); p.StandardInput.Flush(); }
        }
        catch (System.IO.IOException) { }
        catch (ObjectDisposedException) { }
        catch (InvalidOperationException) { }
    }

    public void Dispose()
    {
        if (closed)
            return;
        closed = true;
        alive.Dispose();
        // Tutup stdin, jangan langsung dimatikan: QEMU tidak meneruskan koneksi yang diputus paksa ke VM.
        try
        {
            p.StandardInput.Close();
        }
        catch (System.IO.IOException) { }
        System.Threading.Tasks.Task.Run(() => { if (!p.WaitForExit(10000)) ProcessRunner.TryKill(p); p.Dispose(); });
    }
}
