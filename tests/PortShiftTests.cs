using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading.Tasks;
using VmControl;

/// <summary>Port yang sudah dipakai program Windows dialihkan ke port berikutnya.</summary>
static partial class Tests
{
    static void PortPicking()
    {
        int pick(int wanted, int? remembered, params int[] used) => PortPlan.Pick(wanted, remembered, p => !used.Contains(p));
        Ok(pick(8000, null) == 8000, "port bebas: tidak dialihkan");
        Ok(pick(8000, null, 8000) == 8001 && pick(8000, null, 8000, 8001, 8002) == 8003, "port terpakai: naik satu demi satu");
        Ok(pick(8000, 8005) == 8005, "port yang diingat didahulukan, walaupun port aslinya bebas");
        Ok(pick(8000, 8005, 8005) == 8000 && pick(8000, 8005, 8000, 8005) == 8001, "port yang diingat sudah terpakai: dipilih lagi");
        Ok(PortPlan.Pick(8000, null, p => p > 8100) == 0 && PortPlan.Pick(8000, null, p => p == 8100) == 8100, "paling banyak 100 port dicoba");
        Ok(PortPlan.Pick(65535, null, p => p != 65535) == 0, "tidak pernah melewati port terakhir");
    }

    /// <summary>Port kosong yang beberapa port sesudahnya juga kosong, supaya hasil pengalihannya bisa ditebak.</summary>
    static int FreeRun(int count = 4)
    {
        var used = TunnelService.Listening();
        var rnd = new Random();
        for (int i = 0; i < 1000; i++)
        {
            int from = rnd.Next(20000, 45000);
            if (Enumerable.Range(from, count).All(p => !used.Contains(p) && TunnelService.FreePort(p) == p))
                return from;
        }
        throw new InvalidOperationException("tidak ada port kosong berurutan");
    }

    static void PortShift()
    {
        var root = TempDir();
        var cfg = AppConfig.Load(Path.Combine(root, "config.json"));
        cfg.SshPort = 1; // tidak pernah menyentuh VM sungguhan
        cfg.QemuDir = root;
        cfg.DockerTunnel = false;
        cfg.Extras = false;
        var toko = new ProjectConfig { Name = "Toko", VmDir = "/home/dev/toko", AutoSync = false };
        var gudang = new ProjectConfig { Name = "Gudang", VmDir = "/home/dev/gudang", AutoSync = false };
        cfg.Projects.AddRange([toko, gudang]);
        var me = Process.GetCurrentProcess().ProcessName;
        int port = FreeRun();
        var xampp = new TcpListener(IPAddress.Any, port);
        xampp.Start();
        try
        {
            using (var t = new TunnelService(cfg, new SshClient(cfg)))
            {
                PortState one(ProjectConfig owner, int p) => t.Ensure(new[] { new PublishedPort("127.0.0.1", p, 80) }, _ => owner).Single(x => x.Port == p);
                var s = one(toko, port);
                Ok(s.Port == port && s.Local == port + 1 && s.Problem == null && s.Holder == me, "port dipakai program Windows: dialihkan ke " + s.Local + ", dipakai " + s.Holder);
                Ok(one(null, port).Problem?.Contains(me) == true, "container di luar proyek: tidak dialihkan, bentroknya dijelaskan");
                toko.FixedPorts = true;
                s = one(toko, port);
                Ok(s.Local == port && s.Problem.Contains(me), "Selalu pakai port asli: tidak dialihkan, bentroknya dijelaskan");
                toko.FixedPorts = false;
                gudang.PortMap = new() { [80] = port + 1 };
                Ok(one(toko, port).Local == port + 2, "port milik proyek lain tidak dipilih, walaupun proyek itu sedang mati");
                gudang.PortMap = new();
                gudang.PortSets = [new PortSet { Asked = [port + 1] }];
                Ok(one(toko, port).Local == port + 2, "port di file compose proyek lain juga tidak dipilih");
                gudang.PortSets = [new PortSet { Asked = [port - 1] }];
                toko.VmPortMap = new() { [port - 1] = port };
                Ok(one(toko, port) is { Holder: "Gudang" } x && x.Asked == port - 1, "dipakai proyek lain yang sedang mati: namanya disebut");
                toko.VmPortMap = new();
                gudang.PortSets = [];
                Ok(one(toko, 3390).Local == 3390, "tanpa Remote Desktop di VM: port 3390 bebas dipakai");
                int baru = FreeRun(2);
                one(toko, baru);
                cfg.SshPort = baru;
                s = one(toko, baru);
                Ok(s.Local == baru + 1 && s.Holder == "VM Control", "port yang sudah terbuka lalu dibutuhkan VM Control: dilepas dan dialihkan ke " + s.Local);
                cfg.SshPort = 1;
                cfg.Extras = true;
                s = one(toko, 3390);
                Ok(s.Local > 3390 && s.Problem == null && s.Holder == "VM Control", "port milik VM Control dialihkan untuk proyek: " + s.Local);
                var two = t.Ensure(new[] { new PublishedPort("127.0.0.1", port, 80), new PublishedPort("127.0.0.1", port + 1, 81) }, _ => toko);
                Ok(two[0].Local == port + 2 && two[1].Local == port + 1, "port lain di proyek yang sama tidak direbut");
            }
            // Setelah aplikasi dibuka lagi.
            toko.PortMap = new() { [port] = port + 2 };
            using (var t = new TunnelService(cfg, new SshClient(cfg)))
            {
                PortState again() => t.Ensure(new[] { new PublishedPort("127.0.0.1", port, 80) }, _ => toko).Single();
                Ok(again().Local == port + 2, "port yang diingat dipakai lagi");
                xampp.Stop();
                var s = again();
                Ok(s.Local == port + 2 && s.Holder == null, "port asli sudah bebas: alamatnya tidak berganti sendiri, dan pemakainya tidak disebut");
                toko.PortMap = new() { [port] = port };
                Ok(again().Local == port, "dikembalikan ke port asli");
            }
        }
        finally { xampp.Stop(); }
        PortAddresses(root, port);
        Directory.Delete(root, true);
    }

    /// <summary>Alamat di catatan, daftar kiri, tombol Buka, dan terminal semuanya memakai port Windows.</summary>
    static void PortAddresses(string root, int port)
    {
        var p = new ProjectConfig { Name = "Toko", Url = "http://localhost:8000/masuk?a=1", Ports = "3307", PortMap = new() { [8000] = 8001 } };
        Ok(string.Join(" ", p.WebLinks(p.LocalPort).Select(l => l.Key + ">" + l.Value)) == "8000>http://localhost:8001/masuk?a=1 3307>http://127.0.0.1:3307/", "alamat yang diisi pengguna memakai port barunya: " + string.Join(" ", p.WebLinks(p.LocalPort).Select(l => l.Value)));
        Ok(p.LocalUrl == "http://localhost:8001/masuk?a=1", "alamat yang dicek juga");
        p.Url = "https://toko.example:8000/";
        Ok(p.LocalUrl == p.Url, "alamat di luar laptop ini tidak diubah");
        p.Url = "http://localhost/";
        Ok(p.LocalUrl == p.Url, "alamat yang tidak dialihkan ditulis persis seperti yang diisi");
        p.FixedPorts = true;
        Ok(p.LocalPort(8000) == 8000, "Selalu pakai port asli mengabaikan catatan lama");
        var path = Path.Combine(root, "lama.json");
        File.WriteAllText(path, "{\"Projects\":[{\"Name\":\"Lama\"},{\"Name\":\"Kosong\",\"PortMap\":null}]}");
        var old = AppConfig.Load(path);
        Ok(old.Projects.All(x => x.PortMap.Count == 0 && !x.FixedPorts), "setelan lama: tidak ada yang dialihkan");
    }

    static async Task PortShiftView(AppState app)
    {
        using var web = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n")); // yang sebenarnya dibuka di Windows
        int asked = web.Port == 65535 ? 65000 : web.Port + 1;
        var api = new ProjectConfig { Name = "Api", VmDir = "/home/dev/api", AutoSync = false };
        app.Config.Projects.Add(api);
        var p = new ProjectsViewModel(app, ReadOnlyCli(app));
        app.ShowStatus(S(Publishing("api", "api-web", (asked, 80)), Publishing("api", "api-db", (3307, 3306))));
        var moved = new PortState(asked, true, null, web.Port) { Holder = "httpd" };
        app.ShowPorts(new List<PortState> { moved, new PortState(3307, true, null, 3308) { Holder = "mysqld" } });
        p.SelectKey("p:Api");
        await app.FindWeb();
        app.RaiseRefreshed();
        var url = "http://localhost:" + web.Port + "/";
        var expected = "Port " + asked + " dipakai httpd. Api memakai " + web.Port + ".";
        int logged() => File.ReadAllText(app.LogFile).Split(expected).Length - 1;
        Ok(logged() == 1, "pengalihan dicatat satu kali: " + logged());
        Ok(AppConfig.Load(app.Config.FilePath).Projects.Single(x => x.Name == "Api").PortMap[asked] == web.Port, "port barunya disimpan di setelan");
        Ok(p.Rows.Single(r => r.Key == "p:Api").Links.Single() == new WebLink(":" + web.Port, url) && p.OpenLinks.Single() == new WebLink("localhost:" + web.Port, url), "daftar kiri dan tombol Buka memakai port barunya");
        Ok(p.PortMoves.Count == 2 && p.PortMoves.Single(x => x.Port == asked) == new PortMove(asked, "localhost:" + web.Port + ", diminta " + asked + ", dipakai httpd", null), "halaman proyek menyebut port yang diminta dan pemakainya: " + p.PortMoves[0].Text);
        Ok(p.ShownPorts.Count == 0, "port yang dialihkan tidak ditulis dua kali");
        Ok(string.Join("|", CliHost.AddressLines(app.Ports.Take(1).ToList(), _ => "Api")) == expected + "|Alamat: localhost:" + web.Port, "terminal: " + string.Join("|", CliHost.AddressLines(app.Ports.Take(1).ToList(), _ => "Api")));
        app.ShowPorts(new List<PortState> { moved with { Holder = null } });
        app.RaiseRefreshed();
        Ok(logged() == 1 && p.PortMoves.Single() == new PortMove(asked, "localhost:" + web.Port + ", diminta " + asked, "Kembalikan ke " + asked), "port asli sudah bebas: bisa dikembalikan");
        Ok(string.Join("|", CliHost.AddressLines(app.Ports, _ => "Api")) == "Alamat: localhost:" + web.Port + " (asked for " + asked + ")", "terminal tetap menyebut port yang diminta");
        p.RestorePortCommand.Execute(p.PortMoves.Single());
        await Eventually(() => app.IsIdle);
        Ok(api.PortMap[asked] == asked, "Kembalikan: port asli dicoba lagi pada pembaruan berikutnya");
        app.ShowStatus(S(Publishing("api", "api-web", (asked, 80)), Publishing("api", "api-db", (3307, 3306))));
        app.ShowPorts(new List<PortState> { new PortState(asked, true, null), new PortState(3307, true, null) });
        app.RaiseRefreshed();
        Ok(api.PortMap.Count == 0 && p.PortMoves.Count == 0, "sudah kembali: catatannya dihapus");
        app.Config.Projects.Remove(api);
        app.ShowPorts(new List<PortState>());
    }
}
