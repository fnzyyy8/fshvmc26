using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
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

    /// <summary>Dijalankan sebagai proses tersendiri, lalu dimatikan paksa oleh TunnelLive.</summary>
    static async Task TunnelChild(string config, int port)
    {
        var cfg = AppConfig.Load(config);
        var t = new TunnelService(cfg, new SshClient(cfg));
        t.Ensure(new[] { new PublishedPort("127.0.0.1", port, 80) });
        await Task.Delay(60000);
        t.Dispose();
    }

    static async Task TunnelLive(AppConfig cfg, ProjectConfig p)
    {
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
        }
        Ok(await Until(5, closed), "port ditutup saat aplikasi ditutup");
        // Aplikasi mati mendadak: ssh.exe yang tertinggal akan terus memegang port.
        cfg.Save();
        using (var child = Process.Start(ProcessRunner.Hidden(Environment.ProcessPath, "tunnel \"" + cfg.FilePath + "\" " + port)))
        {
            bool opened = await Until(20, () => !closed());
            child.Kill();
            Ok(opened && await Until(5, closed), "port dilepas walaupun aplikasi mati mendadak (sempat terbuka: " + opened + ")");
        }
    }

    static async Task<bool> Until(int seconds, Func<bool> done)
    {
        for (int i = 0; i < seconds * 4 && !await Task.Run(done); i++)
            await Task.Delay(250);
        return await Task.Run(done);
    }
}
