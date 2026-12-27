using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Membaca versi terbaru dari versi.json di halaman rilis. Tanpa login, dan tidak ada data laptop yang dikirim.
/// Hanya nomor versinya yang dipakai: file itu tidak bisa mengarahkan pengguna ke alamat lain.
/// </summary>
public class ReleaseCheck
{
    const int MaxBytes = 4096;
    readonly HttpMessageHandler http;

    /// <param name="page">Halaman rilis, sudah lolos AppRelease.Page.</param>
    /// <param name="http">Hanya diisi oleh tes. Bawaannya memakai proxy Windows.</param>
    public ReleaseCheck(string page, HttpMessageHandler http = null)
    {
        Url = new Uri(page.TrimEnd('/') + "/latest/download/versi.json");
        this.http = http;
    }

    /// <summary>Bukan API GitHub, jadi tidak terkena batas permintaan per alamat IP.</summary>
    public Uri Url { get; }
    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>null jika isinya bukan versi.json, misalnya halaman login jaringan kantor.</summary>
    public static Version Parse(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("versi", out var v) && v.ValueKind == JsonValueKind.String
                && Regex.IsMatch(v.GetString(), @"^\d{1,5}\.\d{1,5}\.\d{1,5}\z") ? Version.Parse(v.GetString()) : null;
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Hanya angka pertama yang menandai perubahan yang perlu disesuaikan pengguna.</summary>
    public static bool IsBig(Version mine, Version latest) => latest.Major > mine.Major;

    public async Task<Version> Latest(CancellationToken ct)
    {
        using var client = new HttpClient(http ?? new SocketsHttpHandler(), http == null) { Timeout = Limit };
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Limit); // Timeout tidak mencakup isi yang dikirim pelan-pelan
        try
        {
            using var r = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, limit.Token);
            if (!r.IsSuccessStatusCode)
                throw new IOException(T.SiteAnswered(Url.Host, (int)r.StatusCode, r.ReasonPhrase));
            using var body = await r.Content.ReadAsStreamAsync(limit.Token);
            var buffer = new byte[MaxBytes + 1];
            int length = await body.ReadAtLeastAsync(buffer, buffer.Length, false, limit.Token);
            return (length > MaxBytes ? null : Parse(Encoding.UTF8.GetString(buffer, 0, length))) ?? throw new InvalidDataException(T.VersionUnreadable);
        }
        catch (HttpRequestException e) { throw new IOException(T.SiteUnreachable(Url.Host, (e.InnerException ?? e).Message.TrimEnd('.', ' '))); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new IOException(T.SiteSilent(Url.Host, (int)Limit.TotalSeconds));
        }
    }
}
