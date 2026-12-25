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
        const string name = "Ruang disk";
        try
        {
            long gb = FreeBytes(qemuDir) >> 30;
            return gb >= DiskGb ? Good(name, gb + " GB kosong")
                : Stop(name, "Ruang kosong di drive " + Path.GetPathRoot(Path.GetFullPath(qemuDir)) + " tinggal " + gb + " GB, padahal VM butuh " + DiskGb + " GB. Hapus file yang tidak dipakai, lalu periksa lagi.");
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
        {
            return Stop(name, "Ruang disk untuk " + qemuDir + " tidak bisa diperiksa: " + e.Message.TrimEnd('.') + ". Pastikan drive itu tersambung, lalu periksa lagi.");
        }
    }

    CheckResult Ssh()
    {
        const string name = "OpenSSH Windows";
        var missing = new[] { "ssh.exe", "ssh-keygen.exe" }.Where(f => !File.Exists(Path.Combine(SshDir, f))).ToList();
        return missing.Count == 0 ? Good(name, "tersedia")
            : Stop(name, string.Join(" dan ", missing) + " bawaan Windows tidak ditemukan di " + SshDir + ". Pasang lewat Setelan Windows, Fitur opsional, OpenSSH Client, lalu periksa lagi.");
    }

    async Task<CheckResult> Qemu(CancellationToken ct)
    {
        const string name = "QEMU";
        if (!File.Exists(qemuExe))
            return Stop(name, "QEMU tidak ditemukan: " + qemuExe + ". Jalankan lagi installer VM Control.");
        const string blocked = ". Coba jalankan lagi installer VM Control. Jika pesannya menyebut kebijakan atau pemblokiran, VM Control tidak bisa dipakai di laptop ini.";
        try
        {
            var r = await ProcessRunner.Exec(qemuExe, QemuArguments, 60000, null, ct);
            ct.ThrowIfCancellationRequested();
            return r.Ok ? Good(name, r.Out.Split('\n')[0].Trim())
                : Stop(name, "QEMU tidak bisa berjalan (" + (r.TimedOut ? "" : "kode 0x" + r.Code.ToString("X") + ": ") + r.Message.TrimEnd('.', ' ') + ")" + blocked);
        }
        catch (Win32Exception e)
        {
            // Pesan Windows yang asli. Pesan .NET memuat path dua kali dan kadang diganti.
            return Stop(name, "Windows menolak menjalankan QEMU: " + new Win32Exception(e.NativeErrorCode).Message.Replace("%1", Path.GetFileName(qemuExe)).TrimEnd('.', ' ') + blocked);
        }
    }

    static async Task<CheckResult> Site(HttpClient client, Uri url, CancellationToken ct)
    {
        const string login = "Proxy jaringan ini meminta login, dan itu belum didukung. Coba lagi lewat jaringan lain.";
        var name = "Situs " + url.Host;
        const string retry = ". Periksa sambungan internet atau VPN, lalu periksa lagi.";
        try
        {
            using var r = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            return r.IsSuccessStatusCode ? Good(name, "terjangkau")
                : Stop(name, r.StatusCode == HttpStatusCode.ProxyAuthenticationRequired ? login : url.Host + " menjawab " + (int)r.StatusCode + " " + r.ReasonPhrase + retry);
        }
        catch (HttpRequestException e)
        {
            if (e.StatusCode == HttpStatusCode.ProxyAuthenticationRequired || e.HttpRequestError == HttpRequestError.ProxyTunnelError && e.Message.Contains("407"))
                return Stop(name, login);
            return Stop(name, url.Host + " tidak terjangkau: " + (e.InnerException ?? e).Message.TrimEnd('.', ' ') + retry);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Stop(name, url.Host + " tidak menjawab dalam " + (int)client.Timeout.TotalSeconds + " detik" + retry);
        }
    }

    CheckResult Memory()
    {
        const string name = "RAM";
        double gb = MemoryBytes() / (double)(1L << 30);
        // Sebagian RAM dipakai perangkat keras, jadi laptop 16 GB dilaporkan sekitar 15,6 GB.
        return gb >= MemoryGb - 1 ? Good(name, Math.Round(gb) + " GB")
            : new CheckResult(name, false, false, "RAM laptop ini " + Math.Round(gb) + " GB, di bawah " + MemoryGb + " GB yang disarankan. Penyiapan tetap bisa dilanjutkan, tetapi tutup program berat saat VM menyala.");
    }
}
