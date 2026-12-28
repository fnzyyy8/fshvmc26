using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Port container: membaca, membuka, dan menjelaskan bentrok.</summary>
static partial class Tests
{
    static void PortParsing()
    {
        Func<string, string> parse = s => string.Join(" ", DockerPorts.Parse(s).Select(p => p.Host + ":" + p.Port + ">" + p.Inner));
        Ok(parse("0.0.0.0:8000->80/tcp, [::]:8000->80/tcp") == "127.0.0.1:8000>80", "port IPv4 dan IPv6 dihitung satu kali");
        Ok(parse("0.0.0.0:8000->80/tcp, :::8000->80/tcp") == "127.0.0.1:8000>80" && parse("[::]:8000->80/tcp") == "::1:8000>80", "format IPv6 lama, dan port khusus IPv6");
        Ok(parse("127.0.0.1:5432->5432/tcp") == "127.0.0.1:5432>5432", "port khusus loopback");
        Ok(parse("0.0.0.0:3000-3002->3100-3102/tcp") == "127.0.0.1:3000>3100 127.0.0.1:3001>3101 127.0.0.1:3002>3102", "rentang port");
        Ok(parse("80/tcp") == "" && parse("") == "" && parse(null) == "", "port yang tidak dipublikasikan diabaikan");
        Ok(parse("0.0.0.0:53->53/udp") == "" && parse("0.0.0.0:53->53/udp, 0.0.0.0:53->53/tcp") == "127.0.0.1:53>53", "UDP diabaikan");
        Ok(parse("10.0.2.15:81->80/tcp") == "10.0.2.15:81>80", "alamat VM tertentu dipertahankan");
        var a = C("a", "running", "Up");
        a.Ports = "0.0.0.0:8001->80/tcp";
        var b = C("b", "exited", "Exited (0)");
        b.Ports = "0.0.0.0:8002->80/tcp";
        Ok(DockerPorts.Of(new[] { a, b }).Single().Port == 8001, "hanya container yang berjalan");
    }

    static void PortConflicts()
    {
        var root = TempDir();
        var cfg = AppConfig.Load(Path.Combine(root, "config.json"));
        cfg.SshPort = 1; // tidak pernah menyentuh VM sungguhan
        cfg.QemuDir = root;
        cfg.DockerTunnel = false;
        cfg.Extras = true;
        var me = Process.GetCurrentProcess().ProcessName;
        var used = new TcpListener(IPAddress.Any, 0);
        used.Start();
        int usedPort = ((IPEndPoint)used.LocalEndpoint).Port;
        var six = new TcpListener(IPAddress.IPv6Loopback, 0);
        six.Start();
        int sixPort = ((IPEndPoint)six.LocalEndpoint).Port;
        // Terikat tetapi tidak menerima koneksi: ditolak Windows, dan tidak ada pemilik yang bisa disebut.
        using var bound = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true };
        bound.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        int boundPort = ((IPEndPoint)bound.LocalEndPoint).Port;

        Ok(PortOwner.Find(usedPort) == me && PortOwner.Find(sixPort) == me && PortOwner.Find(boundPort) == null, "pemilik port ditemukan, IPv4 dan IPv6: " + PortOwner.Find(usedPort));
        using (var t = new TunnelService(cfg, new SshClient(cfg)))
        {
            Func<int, PortState> state = port => t.Ensure(new[] { new PublishedPort("127.0.0.1", port, 80) }).Single();
            var s = state(usedPort);
            Ok(!s.Open && s.Problem.Contains(me) && s.Problem.Contains(usedPort.ToString()), "bentrok menyebut nama programnya: " + s.Problem);
            Ok(state(sixPort).Problem.Contains(me), "program yang hanya memakai IPv6 juga bentrok, karena localhost bisa membukanya");
            s = state(boundPort);
            Ok(!s.Open && s.Problem.Contains("Windows menolak"), "port yang ditolak Windows punya pesan tersendiri: " + s.Problem);
            s = state(3390);
            Ok(!s.Open && s.Problem.Contains("VM Control"), "port milik VM Control tidak dipakai container: " + s.Problem);
            cfg.Projects.Add(new ProjectConfig { Name = "Lama", Ports = usedPort + ", 9443", Url = "http://127.0.0.1:" + sixPort });
            Ok(string.Join(",", t.Ensure(new PublishedPort[0]).Select(x => x.Port).Order()) == string.Join(",", new[] { usedPort, sixPort }.Order()), "port dan alamat yang diisi manual tetap diurus; port VM Control sendiri tidak");
            cfg.Projects.Clear();
            Ok(t.Ensure(new PublishedPort[0]).Count == 0, "tidak ada port tetap yang selalu dibuka");
        }
        used.Stop();
        six.Stop();
        Directory.Delete(root, true);
    }

    static async Task EventGathering()
    {
        int refreshed = 0, atOnce = 0, most = 0;
        using (var e = new DockerEvents(null, async () =>
        {
            most = Math.Max(most, ++atOnce);
            refreshed++;
            await Task.Delay(300);
            atOnce--;
        }))
        {
            for (int i = 0; i < 50; i++)
                e.Receive(i % 2 == 0 ? "die web" : "start web");
            e.Receive("Connection closed by 127.0.0.1 port 2222");
            await Task.Delay(DockerEvents.GatherMs + 100);
            Ok(refreshed == 1, "banyak kejadian sekaligus hanya memicu satu pembaruan: " + refreshed);
            e.Receive("die db"); // selagi pembaruan pertama berjalan
            await Task.Delay(DockerEvents.GatherMs + 900);
            Ok(refreshed == 2 && most == 1, "kejadian selama pembaruan tidak terlewat dan tidak bertumpuk: " + refreshed);
            e.Receive("Connection closed by 127.0.0.1 port 2222");
            await Task.Delay(DockerEvents.GatherMs + 200);
            Ok(refreshed == 2, "pesan ssh bukan kejadian container");
        }

        var w = new Watchdog();
        Func<bool, VmStatus> url = ok => { var s = S(C("web", "running", "Up")); s.Urls["web"] = ok; return s; };
        w.Check(url(true));
        Ok(Enumerable.Range(0, 5).Sum(_ => w.Check(url(false), false).Count) == 0, "pembaruan tambahan tidak mempercepat hitungan alamat yang gagal");
        Ok(w.Check(S(), false).Single().Contains("web"), "container yang mati tetap dilaporkan pada pembaruan tambahan");

        foreach (var (args, starts) in new[] { ("compose up -d", true), ("compose up", false), ("compose up --wait", true), ("compose start", true), ("run -dit x", true), ("run --rm x", false), ("restart web", true), ("compose down", false), ("ps", false) })
            Ok(DockerCommandLine.Parse(args.Split(' ')).LeavesRunning == starts, "docker " + args + (starts ? ": alamat ditampilkan" : ": tanpa alamat"));
    }

    /// <summary>Pelayan kecil di port acak yang menghitung koneksinya.</summary>
    sealed class FakeServer : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        public int Port, Connections;
        public Func<NetworkStream, Task> Answer;

        public FakeServer(Func<NetworkStream, Task> answer)
        {
            Answer = answer;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = Accept();
        }

        async Task Accept()
        {
            try
            {
                while (true)
                    _ = Serve(await listener.AcceptTcpClientAsync());
            }
            catch (SocketException) { }
            catch (ObjectDisposedException) { }
        }

        async Task Serve(TcpClient c)
        {
            Interlocked.Increment(ref Connections);
            using (c)
                try
                {
                    await Answer(c.GetStream());
                }
                catch (Exception e) when (e is IOException || e is System.Security.Authentication.AuthenticationException) { }
        }

        public static Func<NetworkStream, Task> Says(string text) => async s =>
        {
            await s.ReadAtLeastAsync(new byte[4096], 1, false);
            await s.WriteAsync(Encoding.ASCII.GetBytes(text));
        };

        public void Dispose() => listener.Stop();
    }

    static ContainerInfo Publishing(string project, string name, params (int Port, int Inner)[] ports)
    {
        var c = In(project, name, "running");
        c.Image = name;
        c.Ports = string.Join(", ", ports.Select(p => "0.0.0.0:" + p.Port + "->" + p.Inner + "/tcp"));
        return c;
    }

    static async Task WebPorts()
    {
        using var key = RSA.Create(2048);
        using var made = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1).CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        using var cert = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pfx), null);
        using var http = new FakeServer(FakeServer.Says("HTTP/1.1 500 Internal Server Error\r\n\r\n"));
        using var https = new FakeServer(async s => { using var t = new SslStream(s); await t.AuthenticateAsServerAsync(cert); });
        using var greeting = new FakeServer(async s => { await s.WriteAsync(new byte[] { 74, 0, 0, 0, 10, 56 }); await s.ReadAtLeastAsync(new byte[4096], 1, false); });
        using var database = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n"));
        using var late = new FakeServer(s => Task.CompletedTask); // aplikasinya belum siap: tunnel menerima lalu memutus
        var c = new[] { Publishing("a", "web", (http.Port, 80), (https.Port, 443), (greeting.Port, 9999), (database.Port, 5432), (late.Port, 3000)) };
        c[0].Status = "Up 5 seconds";
        var open = new[] { http.Port, https.Port, greeting.Port, database.Port, late.Port }.ToDictionary(p => p);
        var probe = new WebProbe();
        Ok(!await probe.Update(c, new Dictionary<int, int>()) && http.Connections == 0, "port yang belum terbuka tidak dihubungi");
        Ok(await probe.Update(c, open) && probe.Of(http.Port) == WebKind.Http && probe.Of(https.Port) == WebKind.Https, "HTTP dan HTTPS dibedakan, halaman error tetap web");
        Ok(probe.Of(greeting.Port) == WebKind.Other && probe.Of(late.Port) == WebKind.Unknown, "layanan lain bukan web, dan yang belum menjawab belum diputuskan");
        Ok(probe.Of(database.Port) == WebKind.Other && database.Connections == 0, "port database tidak pernah dihubungi");
        late.Answer = FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n");
        int before = greeting.Connections + http.Connections;
        Ok(await probe.Update(c, open) && probe.Of(late.Port) == WebKind.Http, "container baru yang belum menjawab dicoba lagi");
        Ok(before == 2 && greeting.Connections + http.Connections == before && !await probe.Update(c, open), "port yang sudah dikenali tidak dihubungi lagi");
        using var direct = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n"));
        open[direct.Port] = direct.Port;
        Ok(await probe.Update(c, open, [(new PublishedPort("127.0.0.1", direct.Port, direct.Port), "/home/dev/toko")]) && probe.Of(direct.Port) == WebKind.Http, "aplikasi yang berjalan langsung di VM juga dikenali");
        await probe.Update(new ContainerInfo[0], open);
        Ok(probe.Of(http.Port) == WebKind.Unknown, "container yang hilang dilupakan");
    }

    /// <summary>Dijalankan sebagai proses tersendiri, lalu dimatikan paksa oleh TunnelLive.</summary>
    static async Task TunnelChild(string config, int port)
    {
        var cfg = AppConfig.Load(config);
        var t = new TunnelService(cfg, new SshClient(cfg), 5);
        t.Ensure(new[] { new PublishedPort("127.0.0.1", port, 80) });
        await Task.Delay(60000);
        t.Dispose();
    }

    static async Task TunnelLive(AppConfig cfg, ProjectConfig p)
    {
        using var ssh = new SshClient(cfg);
        // Sesi sshd milik port uji ini. Tes lain yang berjalan bersamaan punya sesinya sendiri.
        Func<Task<string>> sessions = async () => // port sudah terbuka sedikit sebelum skripnya mulai
            string.Join(" ", (await ssh.Run("for i in $(seq 20); do P=$(pgrep -f '[v]mcontrol-port 18765') && break; sleep 0.5; done; for p in $P; do ps -o ppid= -p $p; done | sort -u")).Out.Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
        Func<string, Task<bool>> ended = async pids =>
        {
            for (int i = 0; i < 20; i++, await Task.Delay(1000))
                if ((await ssh.Run("ps -o pid= -p " + pids.Replace(' ', ','))).Out.Trim() == "")
                    return true;
            return false;
        };
        string session;
        const int port = 18765;
        var none = new PublishedPort[0];
        var one = new[] { new PublishedPort("127.0.0.1", port, 80) };
        Func<string, bool> opens = host => StatusService.CheckUrl("http://" + host + ":" + port + "/live.txt");
        Func<bool> closed = () => !TunnelService.Listening().Contains(port);
        using (var t = new TunnelService(cfg, new SshClient(cfg)))
        {
            Ok(t.Ensure(none).Single().Port == port && await Until(20, () => opens("127.0.0.1")), "port yang diisi manual terbuka");
            Ok(t.Ensure(none).Single() == new PortState(port, true, null), "port yang terbuka dilaporkan terbuka");
            p.Ports = "";
            t.Ensure(none);
            Ok(await Until(5, closed), "port ditutup saat tidak dipakai lagi");
            t.Ensure(one);
            Ok(await Until(20, () => opens("127.0.0.1")) && opens("localhost") && opens("[::1]"), "port container terbuka di 127.0.0.1, localhost, dan ::1");
            var many = await Task.WhenAll(Enumerable.Range(0, 24).Select(i => Task.Factory.StartNew(() => opens("127.0.0.1"), TaskCreationOptions.LongRunning)));
            Ok(many.All(x => x), "24 permintaan bersamaan lewat tunnel: " + many.Count(x => x) + " berhasil");
            session = await sessions();
            // Seperti tab browser yang masih terbuka: koneksinya tidak boleh menahan penutupan port.
            using (var tab = new TcpClient("127.0.0.1", port))
            {
                t.Ensure(none);
                Ok(closed(), "port sudah bebas begitu ditutup, walaupun masih ada koneksi");
                Ok(t.Ensure(one).Single().Problem == null, "port bisa langsung dibuka lagi");
            }
            Ok(session != "" && await ended(session), "sesi SSH di VM ikut berakhir saat port ditutup: " + session);
            await Until(20, () => !closed());
            session = await sessions();
        }
        Ok(await Until(5, closed), "port ditutup saat aplikasi ditutup");
        Ok(session != "" && await ended(session), "sesi SSH di VM ikut berakhir saat aplikasi ditutup: " + session);
        // Port 18765 dipakai program Windows: port VM yang sama dibuka di nomor berikutnya.
        var taken = new TcpListener(IPAddress.Any, port);
        taken.Start();
        try
        {
            using var t = new TunnelService(cfg, new SshClient(cfg));
            var s = t.Ensure(one, _ => p).Single();
            Ok(s.Local > port && await Until(20, () => StatusService.CheckUrl("http://localhost:" + s.Local + "/live.txt")), "port dialihkan, halamannya terbuka di " + s.Local + ", dipakai " + s.Holder);
            Ok(t.Ensure(one, _ => p).Single() is { Open: true } again && again.Local == s.Local, "tunnel yang dialihkan dibiarkan terbuka");
        }
        finally { taken.Stop(); }
        // Aplikasi mati mendadak: ssh.exe yang tertinggal akan terus memegang port.
        cfg.Save();
        using (var child = Process.Start(ProcessRunner.Hidden(Environment.ProcessPath, "tunnel \"" + cfg.FilePath + "\" " + port)))
        {
            bool opened = await Until(20, () => !closed());
            session = await sessions();
            child.Kill();
            Ok(opened && await Until(5, closed), "port dilepas walaupun aplikasi mati mendadak (sempat terbuka: " + opened + ")");
            Ok(session != "" && await ended(session), "sesi SSH di VM berakhir sendiri setelah aplikasi mati mendadak: " + session);
        }
    }

    static async Task<bool> Until(int seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * 4 && !await Task.Run(done); i++)
            await Task.Delay(250);
        return await Task.Run(done);
    }
}
