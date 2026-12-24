using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Membaca keadaan VM, container, dan aplikasi dalam satu kali koneksi.</summary>
public class StatusService
{
    readonly AppConfig Cfg;
    readonly SshClient ssh;
    readonly QemuService qemu;
    public StatusService(AppConfig cfg, SshClient ssh, QemuService qemu)
    {
        Cfg = cfg;
        this.ssh = ssh;
        this.qemu = qemu;
    }

    const string StatusScript =
        "echo '@@load'; cut -d' ' -f1-3 /proc/loadavg\n" +
        "echo '@@mem'; free -m | awk 'NR==2{print $2, $2-$7}'\n" +
        "echo '@@disk'; df -BM --output=size,used / | tail -1 | tr -d M\n" +
        "echo '@@ps'\n" +
        "if L=$(timeout 25 docker ps -a --format '{{.Names}}\\t{{.Image}}\\t{{.State}}\\t{{.Status}}\\t{{.Label \"com.docker.compose.project.working_dir\"}}\\t{{.Ports}}' 2>/dev/null); then\n" +
        "printf '%s\\n' \"$L\"; echo '@@dockerok'; fi\n" +
        "echo '@@end'";

    public static void Parse(string text, VmStatus s)
    {
        string sec = "";
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("@@"))
            {
                sec = line;
                if (sec == "@@dockerok")
                    s.DockerOk = true;
                if (sec == "@@end")
                    s.SshOk = true;
                continue;
            }
            if (line.Trim().Length == 0)
                continue;
            if (sec == "@@load")
                s.Load = line;
            else if (sec == "@@mem")
                Pair(line, out s.MemTotal, out s.MemUsed);
            else if (sec == "@@disk")
                Pair(line, out s.DiskTotal, out s.DiskUsed);
            else if (sec == "@@ps")
            {
                var f = line.Split('\t');
                if (f.Length < 6)
                    continue;
                s.Containers.Add(new ContainerInfo { Name = f[0], Image = f[1], State = f[2], Status = f[3], WorkingDir = f[4], Ports = f[5], Project = "" });
            }
        }
    }

    static void Pair(string line, out int a, out int b)
    {
        a = b = 0;
        var p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (p.Length >= 2)
        {
            int.TryParse(p[0], out a);
            int.TryParse(p[1], out b);
        }
    }

    public async Task<VmStatus> Get()
    {
        var s = new VmStatus { VmRunning = qemu.IsRunning };
        if (!s.VmRunning)
            return s;
        Parse((await ssh.Run(StatusScript, 45)).Out, s);
        if (!s.SshOk)
        {
            s.Panic = QemuService.HasPanic(qemu.ReadConsole(200000));
            return s;
        }

        foreach (var c in s.Containers)
        {
            var pr = Cfg.Projects.FirstOrDefault(p => p.VmDir == c.WorkingDir);
            c.Project = pr != null ? pr.Name : Path.GetFileName(c.WorkingDir ?? "");
        }
        var checks = Cfg.Projects.Where(p => !string.IsNullOrWhiteSpace(p.Url) &&
            s.Containers.Any(c => c.WorkingDir == p.VmDir && c.Running)).ToList();
        var results = await Task.WhenAll(checks.Select(p => Task.Run(() => CheckUrl(p.Url))));
        for (int i = 0; i < checks.Count; i++)
        {
            s.Urls[checks[i].Name] = results[i];
            if (!results[i] && s.Containers.Any(c => c.WorkingDir == checks[i].VmDir && c.Running && c.Young))
                s.Starting.Add(checks[i].Name);
        }
        return s;
    }

    static readonly HttpClient web =
        new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) };

    public static bool CheckUrl(string url)
    {
        try
        {
            using (var q = new HttpRequestMessage(HttpMethod.Get, url))
            using (var r = web.Send(q, HttpCompletionOption.ResponseHeadersRead))
                return (int)r.StatusCode < 500;
        }
        catch (HttpRequestException) { return false; }
        catch (TaskCanceledException) { return false; } // batas waktu habis
    }
}
