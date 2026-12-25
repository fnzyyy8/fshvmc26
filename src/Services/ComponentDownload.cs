using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Satu-satunya tempat alamat, versi, dan hash komponen dari internet.</summary>
public static class Components
{
    public const string UbuntuVersion = "24.04 (20261213)";
    /// <summary>Folder bertanggal, bukan "release", karena isi "release" berganti tiap bulan dan hash-nya tidak akan cocok lagi.</summary>
    public static readonly Uri UbuntuImage = new Uri("https://cloud-images.ubuntu.com/releases/noble/release-20261213/ubuntu-24.04-server-cloudimg-amd64.img");
    public const string UbuntuSha256 = "ce8aacfc51dca2628edf87901336f21d0443bb9961d8523e727f33d76c2c77e2";
    public const string DockerRepository = "https://download.docker.com/linux/ubuntu";
}

/// <summary>Mengunduh satu file besar ke cache. Yang terputus dilanjutkan, dan hanya file dengan hash yang benar yang dipakai.</summary>
public class ComponentDownload
{
    const int MaxFailures = 6;
    readonly HttpMessageHandler http;

    // Diperkecil oleh tes.
    public TimeSpan RetryDelay = TimeSpan.FromSeconds(3), Stalled = TimeSpan.FromSeconds(60);

    /// <param name="http">Hanya diisi oleh tes. Bawaannya memakai proxy Windows.</param>
    public ComponentDownload(HttpMessageHandler http = null) { this.http = http; }

    /// <returns>Path file yang sudah lengkap dan diperiksa.</returns>
    public async Task<string> Get(Uri url, string sha256, string cacheDir, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        Directory.CreateDirectory(cacheDir);
        var target = Path.Combine(cacheDir, Path.GetFileName(url.LocalPath));
        if (File.Exists(target) && await Matches(target, sha256, ct))
            return target;
        // Nama filenya bisa sama untuk versi lain. Hash di namanya mencegah dua versi tersambung menjadi satu.
        var part = target + "." + sha256.Substring(0, 8).ToLowerInvariant() + ".sebagian";
        using (var client = new HttpClient(http ?? new SocketsHttpHandler(), http == null) { Timeout = Timeout.InfiniteTimeSpan })
        using (var file = new FileStream(part, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read))
            for (int failures = 0; ;)
            {
                long before = file.Length;
                try
                {
                    await Fetch(client, url, file, progress, ct);
                    break;
                }
                catch (Exception e) when (e is Interrupted || e is HttpRequestException)
                {
                    failures = file.Length > before ? 1 : failures + 1;
                    if (failures == MaxFailures)
                        throw new Exception("Unduhan " + Path.GetFileName(target) + " terputus: " + (e.InnerException ?? e).Message.TrimEnd('.') + ". Periksa sambungan internet, lalu coba lagi. " +
                            (file.Length >> 20) + " MB yang sudah ada tidak diunduh ulang.", e);
                }
                await Task.Delay(RetryDelay * failures, ct);
            }
        if (!await Matches(part, sha256, ct))
        {
            File.Delete(part);
            throw new Exception("File " + Path.GetFileName(target) + " yang diunduh rusak atau bukan versi yang benar, jadi sudah dihapus. Coba lagi. Jika terulang, coba lewat jaringan lain.");
        }
        for (int i = 1; ; i++)
            try
            {
                File.Move(part, target, true);
                return target;
            }
            catch (Exception e) when (i < 10 && (e is IOException || e is UnauthorizedAccessException)) { await Task.Delay(300, ct); } // pemindai Windows
    }

    /// <summary>Koneksinya putus. Dibedakan dari kegagalan menulis ke disk, yang tidak ada gunanya diulang.</summary>
    sealed class Interrupted(string message, Exception inner) : Exception(message, inner);

    async Task Fetch(HttpClient client, Uri url, FileStream file, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        Exception Silent(Exception e) => new Interrupted("tidak ada data selama " + (int)Stalled.TotalSeconds + " detik", e);

        using var ask = new HttpRequestMessage(HttpMethod.Get, url);
        if (file.Length > 0)
            ask.Headers.Range = new RangeHeaderValue(file.Length, null);
        HttpResponseMessage answer;
        stall.CancelAfter(Stalled);
        try
        {
            answer = await client.SendAsync(ask, HttpCompletionOption.ResponseHeadersRead, stall.Token);
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested) { throw Silent(e); }
        using (answer)
        {
            var range = answer.Content.Headers.ContentRange;
            if (answer.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
            {
                if (range?.Length == file.Length)
                    return; // sudah lengkap
                file.SetLength(0);
                throw new Interrupted("server menolak melanjutkan unduhan", null);
            }
            if (!answer.IsSuccessStatusCode)
                throw new Interrupted("server menjawab " + (int)answer.StatusCode + " " + answer.ReasonPhrase, null);
            if (answer.StatusCode != HttpStatusCode.PartialContent || range?.From != file.Length)
                file.SetLength(0); // server tidak mendukung Range: isinya dari awal
            if (answer.StatusCode == HttpStatusCode.PartialContent && range?.From != file.Length)
                throw new Interrupted("server mengirim bagian yang salah", null);
            file.Seek(0, SeekOrigin.End);

            long total = range?.Length ?? answer.Content.Headers.ContentLength ?? 0, told = 0;
            using var body = await answer.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[1 << 17];
            while (true)
            {
                int n;
                stall.CancelAfter(Stalled);
                try
                {
                    n = await body.ReadAsync(buffer, stall.Token);
                }
                catch (OperationCanceledException e) when (!ct.IsCancellationRequested) { throw Silent(e); }
                catch (IOException e) { throw new Interrupted(e.Message, e); }
                if (n == 0)
                    break;
                file.Write(buffer, 0, n);
                file.Flush(); // supaya sisa unduhan tetap terpakai jika aplikasi mati
                if (Environment.TickCount64 - told >= 200)
                {
                    told = Environment.TickCount64;
                    progress?.Report((file.Length, total));
                }
            }
            if (total > 0 && file.Length < total)
                throw new Interrupted("server berhenti sebelum selesai", null);
            progress?.Report((file.Length, file.Length));
        }
    }

    static async Task<bool> Matches(string path, string sha256, CancellationToken ct)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(f, ct)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }
}
