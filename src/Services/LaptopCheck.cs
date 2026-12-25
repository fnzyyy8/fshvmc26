using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public record CheckResult(string Name, bool Ok, bool Blocking, string Message);

/// <summary>Memeriksa apakah laptop ini bisa disiapkan, sebelum ada yang diunduh. Semuanya berjalan sebagai pengguna biasa.</summary>
public class LaptopCheck
{
    const int DiskGb = 40, MemoryGb = 16;
    readonly string qemuDir, qemuExe;
    readonly HttpMessageHandler http;

    /// <param name="qemuDir">Tempat VM akan dibuat. Boleh belum ada.</param>
    /// <param name="qemuExe">QEMU yang akan dipakai.</param>
    /// <param name="http">Hanya diisi oleh tes. Bawaannya memakai proxy Windows.</param>
    public LaptopCheck(string qemuDir, string qemuExe, HttpMessageHandler http = null)
    {
        this.qemuDir = qemuDir;
        this.qemuExe = qemuExe;
        this.http = http;
    }

    // Diganti oleh tes.
    public Func<string, long> FreeBytes = dir => new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace;
    public Func<long> MemoryBytes = () => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    public string SshDir = Path.GetDirectoryName(SshClient.SshExe), QemuArguments = "--version";
    public Uri[] Sites = { Components.UbuntuImage, new Uri(Components.DockerRepository + "/gpg") };

    public async Task<List<CheckResult>> Run(CancellationToken ct)
    {
        using var client = new HttpClient(http ?? new SocketsHttpHandler(), http == null) { Timeout = TimeSpan.FromSeconds(20) };
        var sites = Sites.Select(s => Site(client, s, ct)).ToList();
        var qemu = Qemu(ct);
        var r = new List<CheckResult> { Disk(), Ssh(), await qemu };
        r.AddRange(await Task.WhenAll(sites));
        r.Add(Memory());
        return r;
    }

    static CheckResult Good(string name, string message) => new CheckResult(name, true, false, message);
    static CheckResult Stop(string name, string message) => new CheckResult(name, false, true, message);

    CheckResult Disk()
    {
        var name = T.DiskSpace;
        try
        {
            long gb = FreeBytes(qemuDir) >> 30;
            return gb >= DiskGb ? Good(name, T.DiskFree(gb))
                : Stop(name, T.DiskTooSmall(Path.GetPathRoot(Path.GetFullPath(qemuDir)), gb, DiskGb));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
        {
            return Stop(name, T.DiskUnchecked(qemuDir, e.Message.TrimEnd('.')));
        }
    }

    CheckResult Ssh()
    {
        const string name = "OpenSSH Windows";
        var missing = new[] { "ssh.exe", "ssh-keygen.exe" }.Where(f => !File.Exists(Path.Combine(SshDir, f))).ToList();
        return missing.Count == 0 ? Good(name, T.Available)
            : Stop(name, T.SshMissing(missing.Count == 1 ? missing[0] : T.Both(missing[0], missing[1]), SshDir));
    }

    async Task<CheckResult> Qemu(CancellationToken ct)
    {
        const string name = "QEMU";
        if (!File.Exists(qemuExe))
            return Stop(name, T.QemuGone(qemuExe));
        try
        {
            var r = await ProcessRunner.Exec(qemuExe, QemuArguments, 60000, null, ct);
            ct.ThrowIfCancellationRequested();
            return r.Ok ? Good(name, r.Out.Split('\n')[0].Trim())
                : Stop(name, T.QemuWontRun(r.TimedOut ? r.Message.TrimEnd('.', ' ') : T.ErrorCode(r.Code.ToString("X"), r.Message.TrimEnd('.', ' '))));
        }
        catch (Win32Exception e)
        {
            // Pesan Windows yang asli. Pesan .NET memuat path dua kali dan kadang diganti.
            return Stop(name, T.QemuBlocked(new Win32Exception(e.NativeErrorCode).Message.Replace("%1", Path.GetFileName(qemuExe)).TrimEnd('.', ' ')));
        }
    }

    static async Task<CheckResult> Site(HttpClient client, Uri url, CancellationToken ct)
    {
        var name = T.SiteName(url.Host);
        try
        {
            using var r = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            return r.IsSuccessStatusCode ? Good(name, T.Reachable)
                : Stop(name, r.StatusCode == HttpStatusCode.ProxyAuthenticationRequired ? T.ProxyLogin : T.SiteAnswered(url.Host, (int)r.StatusCode, r.ReasonPhrase));
        }
        catch (HttpRequestException e)
        {
            if (e.StatusCode == HttpStatusCode.ProxyAuthenticationRequired || e.HttpRequestError == HttpRequestError.ProxyTunnelError && e.Message.Contains("407"))
                return Stop(name, T.ProxyLogin);
            return Stop(name, T.SiteUnreachable(url.Host, (e.InnerException ?? e).Message.TrimEnd('.', ' ')));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Stop(name, T.SiteSilent(url.Host, (int)client.Timeout.TotalSeconds));
        }
    }

    CheckResult Memory()
    {
        const string name = "RAM";
        double gb = MemoryBytes() / (double)(1L << 30);
        // Sebagian RAM dipakai perangkat keras, jadi laptop 16 GB dilaporkan sekitar 15,6 GB.
        return gb >= MemoryGb - 1 ? Good(name, Math.Round(gb) + " GB")
            : new CheckResult(name, false, false, T.MemoryLow(Math.Round(gb), MemoryGb));
    }
}
