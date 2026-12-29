using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>Other: menjawab, tetapi bukan web. Unknown: belum menjawab.</summary>
public enum WebKind { Unknown, Http, Https, Other }

/// <summary>Mencari port container yang bisa dibuka di browser. Port yang sudah dikenali tidak dihubungi lagi.</summary>
public class WebProbe
{
    /// <summary>Port di dalam container yang pasti bukan web. MySQL memblokir alamat yang berulang kali memutus koneksi, jadi tidak pernah dihubungi.</summary>
    static readonly HashSet<int> NotWeb = new HashSet<int> {
        21, 22, 23, 25, 53, 110, 143, 389, 465, 587, 636, 993, 995, 1025, 1433, 1521, 1883, 2181, 3306, 3389, 4222, 5432, 5671, 5672, 5900, 6379,
        6432, 8883, 9042, 9092, 11211, 26257, 26379, 27017, 27018, 27019, 33060 };
    const int TimeoutMs = 5000;
    static readonly TimeSpan Later = TimeSpan.FromMinutes(5);

    sealed record Entry(string Owner, WebKind Kind, DateTime Again);
    readonly Dictionary<int, Entry> known = new Dictionary<int, Entry>();

    public WebKind Of(int port)
    {
        lock (known)
            return known.TryGetValue(port, out var e) ? e.Kind : WebKind.Unknown;
    }

    /// <param name="open">Port VM yang sudah bisa dibuka, dan port Windows-nya.</param>
    /// <param name="apps">Port aplikasi yang berjalan langsung di VM, dan folder kerjanya.</param>
    /// <returns>true jika ada yang berubah.</returns>
    public async Task<bool> Update(IEnumerable<ContainerInfo> containers, IReadOnlyDictionary<int, int> open, IEnumerable<(PublishedPort Port, string Dir)> apps = null)
    {
        var all = containers.Where(c => c.Running).SelectMany(c => DockerPorts.Parse(c.Ports).Select(p => (p.Port, p.Inner, c.Young, Owner: c.Name + " " + c.Image + " " + p.Inner)))
            .Concat((apps ?? []).Select(a => (a.Port.Port, Inner: a.Port.Port, Young: true, Owner: a.Dir)))
            .GroupBy(x => x.Port).Select(g => g.First()).ToList();
        bool changed = false;
        lock (known)
        {
            foreach (var port in known.Keys.Where(k => all.All(x => x.Port != k || x.Owner != known[k].Owner)).ToList())
                changed |= known.Remove(port);
            all.RemoveAll(x => !open.ContainsKey(x.Port) || known.TryGetValue(x.Port, out var e) && (e.Kind != WebKind.Unknown || DateTime.UtcNow < e.Again));
        }
        var found = await Task.WhenAll(all.Select(x => NotWeb.Contains(x.Inner) ? Task.FromResult(WebKind.Other) : Probe(open[x.Port]))).ConfigureAwait(false);
        lock (known)
            for (int i = 0; i < all.Count; i++)
            {
                changed |= found[i] != WebKind.Unknown;
                // Aplikasi yang baru dinyalakan sering belum siap; setelah itu cukup dicoba sesekali.
                known[all[i].Port] = new Entry(all[i].Owner, found[i], all[i].Young ? DateTime.MinValue : DateTime.UtcNow + Later);
            }
        return changed;
    }

    static async Task<WebKind> Probe(int port)
    {
        using (var limit = new CancellationTokenSource(TimeoutMs))
        {
            var text = "";
            try
            {
                using (var c = new TcpClient(AddressFamily.InterNetwork))
                {
                    await c.ConnectAsync(IPAddress.Loopback, port, limit.Token).ConfigureAwait(false);
                    var s = c.GetStream();
                    await s.WriteAsync(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nHost: localhost:" + port + "\r\nAccept: text/html\r\nConnection: close\r\n\r\n"), limit.Token).ConfigureAwait(false);
                    var head = new byte[12]; // "HTTP/1.1 200"
                    int n = await s.ReadAtLeastAsync(head, head.Length, false, limit.Token).ConfigureAwait(false);
                    text = Encoding.Latin1.GetString(head, 0, n);
                }
            }
            catch (OperationCanceledException) { return WebKind.Unknown; }
            catch (Exception e) when (e is IOException || e is SocketException) { }
            bool http = text.StartsWith("HTTP/");
            // Pelayan HTTPS menjawab permintaan biasa dengan 400, dengan pesan TLS (0x15), atau langsung memutus.
            if (http && !text.EndsWith(" 400"))
                return WebKind.Http;
            if (!http && text.Length > 0 && text[0] != 0x15)
                return WebKind.Other;
            return await HasTls(port, limit.Token).ConfigureAwait(false) ? WebKind.Https : http ? WebKind.Http : text.Length > 0 ? WebKind.Other : WebKind.Unknown;
        }
    }

    static async Task<bool> HasTls(int port, CancellationToken ct)
    {
        try
        {
            using (var c = new TcpClient(AddressFamily.InterNetwork))
            {
                await c.ConnectAsync(IPAddress.Loopback, port, ct).ConfigureAwait(false);
                // Sertifikat buatan sendiri biasa dipakai di sini. Tidak ada data yang dikirim, jadi tidak perlu diperiksa.
                using (var s = new SslStream(c.GetStream(), false, (sender, cert, chain, errors) => true))
                    await s.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "localhost" }, ct).ConfigureAwait(false);
            }
            return true;
        }
        catch (Exception e) when (e is IOException || e is SocketException || e is AuthenticationException || e is OperationCanceledException) { return false; }
    }
}
