using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using VmControl;

/// <summary>Dua proyek yang meminta port sama.</summary>
static partial class Tests
{
    /// <summary>Hasil "docker compose config --format json" yang sungguhan, diringkas.</summary>
    static string ComposeJson(params (string Service, string Ports)[] services) =>
        "{\"name\":\"x\",\"services\":{" + string.Join(",", services.Select(s => JsonSerializer.Serialize(s.Service) + ":{\"image\":\"a\"" + (s.Ports == null ? "" : ",\"ports\":[" + s.Ports + "]") + "}")) + "}}";
    static string Port(string published, int target = 80, string more = "") => "{\"mode\":\"ingress\"," + more + "\"target\":" + target + (published == null ? "" : ",\"published\":\"" + published + "\"") + ",\"protocol\":\"tcp\"}";

    static void ComposePortFiles()
    {
        var ports = ComposePorts.Parse(ComposeJson(
            ("web", string.Join(",", Port("8000"), Port("8002", 82, "\"host_ip\":\"127.0.0.1\","), Port(null), Port("9100-9105", 91), Port("8000", 53).Replace("tcp", "udp"), Port("3000", 3000), Port("3001", 3001))),
            ("db", Port("3307", 3306)), ("antrean", null)));
        Ok(string.Join(" ", ComposePorts.Asked(ports)) == "3000 3001 3307 8000 8002", "port yang bisa dialihkan: rentang dipecah docker, sedangkan UDP dan pilihan docker dibiarkan: " + string.Join(" ", ComposePorts.Asked(ports)));
        Ok(ComposePorts.Override(ports, new Dictionary<int, int>()) == "" && ComposePorts.Override(ports, new Dictionary<int, int> { [7000] = 7001 }) == "", "tidak ada yang dialihkan: tanpa file tambahan");
        var text = ComposePorts.Override(ports, new Dictionary<int, int> { [8002] = 8003 });
        Ok(text.Contains("\"web\":\n    ports: !override\n") && !text.Contains("\"db\"") && text.Split("      - ").Length == 8, "hanya layanan yang berubah, dengan seluruh portnya: " + text);
        Ok(text.Contains("\"host_ip\":\"127.0.0.1\"") && text.Contains("\"8003\"") && !text.Contains("\"8002\"") && text.Contains("\"9100-9105\"") && text.Contains("\"udp\""), "alamat, rentang, dan UDP tetap seperti aslinya");
        Ok(ComposePorts.Override(ComposePorts.Parse(ComposeJson(("a$b", Port("80")))), new Dictionary<int, int> { [80] = 81 }).Contains("\"a$$b\""), "tanda dolar tidak dibaca sebagai variabel");
        Ok(ComposePorts.Parse("{\"services\":{}}").Count == 0 && ComposePorts.Parse("{}").Count == 0, "tanpa layanan");
        var file = new PortFile("/home/dev/.vmcontrol/port/a.yaml", "it's");
        Ok(file.Script.Contains("mkdir -p '/home/dev/.vmcontrol/port'") && file.Script.Contains("'it'\\''s'"), "isi file dikutip aman: " + file.Script);
    }

    static void MigrateFiles()
    {
        var json = ComposeJson(("web", Port("8000")), ("db", null)).Replace("\"web\":{", "\"web\":{\"build\":{\"context\":\".\"},\"environment\":{\"NODE_OPTIONS\":\"--a=$b\"},");
        Ok(ComposePorts.Guarded(json) is { Count: 1 } b && b[0] is { Name: "web", Node: "--a=$b", Php: null, Dockerfile: "./Dockerfile" }, "layanan dari Dockerfile dijaga, database tidak, dan NODE_OPTIONS-nya terbaca");
        var ready = ComposePorts.Guarded("{\"services\":{\"a\":{\"image\":\"php\",\"command\":[\"sh\",\"-c\",\"php artisan migrate && php artisan serve\"],\"environment\":{\"PHP_INI_SCAN_DIR\":\"/x\"}},\"b\":{\"image\":\"mysql\",\"command\":null}," +
            "\"c\":{\"build\":{\"context\":\"/home/dev/toko/api\",\"dockerfile\":\"docker/App\"}}}}");
        Ok(ready.Count == 2 && ready[0] is { Name: "a", Php: "/x", Dockerfile: null } && ready[1].Dockerfile == "/home/dev/toko/api/docker/App", "image jadi yang perintahnya menyebut artisan ikut dijaga");
        string none(string path) => "";
        Ok(StartGuard.AddTo("", ready, "dev", true, true, none).Contains("PHP_INI_SCAN_DIR: \"/x:/opt/vmcontrol\""), "PHP_INI_SCAN_DIR milik proyek dipertahankan");
        var kept = StartGuard.AddTo("", ready.Skip(1), "dev", true, true, path => path == "/home/dev/toko/api/docker/App" ? "ENV NODE_OPTIONS=--max-old-space-size=4096" : "");
        Ok(!kept.Contains("NODE_OPTIONS") && kept.Contains("PHP_INI_SCAN_DIR"), "NODE_OPTIONS dari Dockerfile tidak ditimpa");
        Ok(StartGuard.AddTo("", ready.Skip(1), "dev", true, true, _ => "ENV NODE_OPTIONS=a PHP_INI_SCAN_DIR=b") == "", "tidak ada yang bisa dijaga: tanpa file tambahan");
        var ports = ComposePorts.Override(ComposePorts.Parse(json), new Dictionary<int, int> { [8000] = 8001 });
        var both = StartGuard.AddTo(ports, ComposePorts.Guarded(json), "dev", true, true, none);
        Ok(both.Split("\"web\":").Length == 2 && both.Contains("ports: !override") && both.Contains("PHP_INI_SCAN_DIR"), "layanan yang sama tidak ditulis dua kali: " + both);
        Ok(both.Contains("VMCONTROL_LEWATI: \"migrasi,paket\"") && both.Contains("NODE_OPTIONS: \"--a=$$b --require /opt/vmcontrol/mulai.cjs\""), "NODE_OPTIONS milik proyek dipertahankan");
        var one = StartGuard.AddTo("", ComposePorts.Guarded(json), "dev", true, false, none);
        Ok(one.Contains("VMCONTROL_LEWATI: \"migrasi\"") && !one.Contains("NODE_OPTIONS"), "hanya migrasi: Node tidak disentuh");

        var c = new AppConfig();
        var p = new ProjectConfig { Name = "Toko", VmDir = "/home/dev/toko", FixedPorts = true };
        var old = JsonSerializer.Deserialize<ProjectConfig>("{\"SkipMigrate\":false,\"PortSets\":[{\"Files\":\"a\",\"Built\":[\"web\"]}]}");
        Ok(old.SkipMigrate && old.SkipInstall && old.PortSets[0].Guarded == null, "setelan 3.0.2: penjaganya menyala");
        Ok(!JsonSerializer.Deserialize<ProjectConfig>(JsonSerializer.Serialize(new ProjectConfig { SkipMigrate = false })).SkipMigrate, "yang dimatikan pengguna tetap mati");
        c.Projects.Add(p);
        c.FilePath = Path.Combine(Path.GetTempPath(), "vmcontrol-migrasi-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            int reads = 0;
            var keeper = new PortKeeper(c, null, () => S()) { Read = (script, ct) => { reads++; return Task.FromResult(json); } };
            var set = new ComposeSet(p.VmDir, ["/home/dev/toko/compose.yaml"], "k", ["compose"], new Dictionary<string, string>());
            p.PortSets = [new PortSet { Files = set.Files[0], Key = "k", Asked = [8000] }];
            keeper.Prepare(p, set, _ => { }, default).GetAwaiter().GetResult();
            keeper.Prepare(p, set, _ => { }, default).GetAwaiter().GetResult();
            var file = keeper.FileFor(p, set, true);
            Ok(reads == 1 && file.Text.Contains("/home/dev/.vmcontrol/mulai:/opt/vmcontrol:ro") && file.Script.Contains("mulai.cjs"), "catatan lama dibaca ulang sekali, juga dengan port asli: " + file?.Text);
            Ok(keeper.FileFor(p, set) == null && keeper.FileFor(p, set with { Key = "lain" }, true) == null, "perintah yang tidak membuat container: tanpa file tambahan, karena layanannya bisa sudah dihapus");
            p.PortSets[0].Hosts = [];
            p.SkipMigrate = p.SkipInstall = false;
            Ok(keeper.FileFor(p, set, true) == null, "pilihannya dimatikan: tanpa file tambahan");
            p.SkipInstall = true;
            Ok(keeper.FileFor(p, set, true).Text.Contains("VMCONTROL_LEWATI: \"paket\""), "hanya pemasangan paket yang dilewati");
            json = ComposeJson(("db", null));
            var said = new List<string>();
            keeper.Prepare(p, set with { Key = "baru" }, said.Add, default).GetAwaiter().GetResult();
            Ok(said.Count == 0, "bukan proyek Laravel: tidak ada pesan: " + string.Join(" ", said));
            p.WindowsDir = Path.Combine(Path.GetTempPath(), "vmcontrol-artisan-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(p.WindowsDir);
            File.WriteAllText(Path.Combine(p.WindowsDir, "artisan"), "");
            p.SkipMigrate = true;
            keeper.Prepare(p, set with { Key = "baru" }, said.Add, default).GetAwaiter().GetResult();
            Ok(said.Count == 1, "Laravel tanpa layanan yang bisa dijaga: dijelaskan, tidak diam-diam gagal");
        }
        finally
        {
            File.Delete(c.FilePath);
            File.Delete(c.FilePath + ".bak");
            if (Directory.Exists(p.WindowsDir))
                Directory.Delete(p.WindowsDir, true);
        }
    }

    static void HostNames()
    {
        var json = "{\"services\":{\"web\":{\"image\":\"a\"},\"a$b\":{\"extra_hosts\":[\"lain=1.2.3.4\"]},\"sama\":{\"extra_hosts\":[\"host.docker.internal=host-gateway\"]},\"titik\":{\"extra_hosts\":[\"host.docker.internal:10.0.0.1\"]}," +
            "\"peta\":{\"extra_hosts\":{\"host.docker.internal\":\"10.0.0.1\"}},\"host\":{\"network_mode\":\"host\"},\"numpang\":{\"network_mode\":\"service:web\"}}}";
        Ok(string.Join(" ", ComposePorts.Hosts(json)) == "web a$b", "host.docker.internal: yang menetapkannya sendiri atau memakai network_mode dilewati: " + string.Join(" ", ComposePorts.Hosts(json)));
        Ok(ComposePorts.Hosts("{}").Count == 0 && ComposePorts.Hosts("{\"services\":{}}").Count == 0, "host.docker.internal: tanpa layanan");
        var ports = ComposePorts.Override(ComposePorts.Parse(ComposeJson(("web", Port("8000")))), new Dictionary<int, int> { [8000] = 8001 });
        var all = ComposePorts.AddHosts(StartGuard.AddTo(ports, [new GuardedService { Name = "web" }], "dev", true, false, _ => ""), ["web", "a$b"]);
        Ok(all.Split("\"web\":").Length == 2 && all.Contains("ports: !override") && all.Contains("PHP_INI_SCAN_DIR") && all.Contains("  \"a$$b\":\n    extra_hosts:\n      - \"host.docker.internal:10.0.2.2\"\n") && all.Split("extra_hosts:").Length == 3, "port, migrasi, dan alamat laptop di satu file: " + all);
    }

    static void PortSetting()
    {
        var p = new ProjectConfig { Name = "Gudang", Url = "http://localhost:8000/", Ports = "3307", VmPortMap = new() { [8000] = 8001 }, PortMap = new() { [8001] = 8005 }, PortSets = [new PortSet { Asked = [8000, 5173] }] };
        Ok(p.LocalUrl == "http://localhost:8005/" && p.WebLinks(p.LocalPort)[0].Key == 8001 && p.AskedPort(8001) == 8000 && p.AskedPort(5173) == 5173, "dua pengalihan berurutan: " + p.LocalUrl);
        Ok(p.Claims().SetEquals([8001, 5173, 3307, 8005]) && p.Claims(false).SetEquals([8001, 5173, 3307]), "port milik proyek: " + string.Join(" ", p.Claims().Order()));
        var back = JsonSerializer.Deserialize<ProjectConfig>(JsonSerializer.Serialize(p));
        Ok(back.VmPortMap[8000] == 8001 && back.PortSets.Single().Asked.Count == 2, "disimpan dan dibaca lagi");
        p.FixedPorts = true;
        Ok(p.LocalUrl == "http://localhost:8000/" && p.Claims().SetEquals([8000, 5173, 3307]), "Selalu pakai port asli");
    }

    /// <summary>Seperti thread tampilan: lanjutan setelah await tidak pernah berjalan bersamaan.</summary>
    static Task OnOneThread(Func<Task> work)
    {
        var done = new TaskCompletionSource();
        var t = new Thread(() =>
        {
            var d = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(d));
            d.InvokeAsync(async () =>
            {
                try
                {
                    await work();
                    done.SetResult();
                }
                catch (Exception e) { done.SetException(e); }
                d.InvokeShutdown();
            });
            Dispatcher.Run();
        })
        { IsBackground = true };
        t.Start();
        return done.Task;
    }

    /// <summary>Port yang dialihkan karena dipakai proyek lain, di halaman proyek dan di terminal.</summary>
    static async Task SharedPortView(AppState app)
    {
        var api = new ProjectConfig { Name = "Api", VmDir = "/home/dev/api", AutoSync = false, VmPortMap = new() { [8000] = 8001 }, PortSets = [new PortSet { Files = "x", Asked = [8000], Moved = new() { [8000] = 8001 } }] };
        app.Config.Projects.Add(api);
        var p = new ProjectsViewModel(app, ReadOnlyCli(app));
        app.ShowStatus(S(Publishing("api", "api-web", (8001, 80))));
        p.SelectKey("p:Api");
        app.ShowPorts(new List<PortState> { new PortState(8001, true, null) { Asked = 8000, Holder = "Toko" } });
        app.RaiseRefreshed();
        Ok(p.PortMoves.Single() == new PortMove(8001, "localhost:8001, diminta 8000, dipakai Toko", null), "dipakai proyek lain: " + p.PortMoves.Single().Text);
        Ok(CliHost.AddressLines(app.Ports, _ => "Api").Single() == "Alamat: localhost:8001 (asked for 8000)", "terminal: pemakainya sudah disebut sebelum container dibuat");
        app.ShowPorts(new List<PortState> { new PortState(8001, true, null) { Asked = 8000 } });
        api.Url = "http://localhost:8000/admin";
        using var site = new FakeServer(FakeServer.Says("HTTP/1.1 200 OK\r\n\r\n"));
        await app.Web.Update(app.Status.Containers, new Dictionary<int, int> { [8001] = site.Port });
        Ok(app.Web.Of(8001) == WebKind.Http, "port pengganti dikenali sebagai web");
        app.RaiseRefreshed();
        Ok(p.Ports.Count == 1 && p.Ports[0].Url == "http://localhost:8001/admin", "alamat aplikasi tetap menunjuk halamannya: " + string.Join(" ", p.Ports.Select(x => x.Url)));
        api.Url = "";
        Ok(p.PortMoves.Single().Restore == "Kembalikan ke 8000" && api.PortMap.Count == 0, "port asli sudah bebas: bisa dikembalikan");
        var up = new List<ComposeCommand>();
        p.Up = (x, command, ct) => { up.Add(command); return Task.CompletedTask; };
        p.RestorePortCommand.Execute(p.PortMoves.Single());
        await Eventually(() => app.IsIdle && up.Count > 0);
        Ok(api.VmPortMap.Count == 0 && up.Single() == ComposeCommand.Up, "Kembalikan membuat ulang container dengan port aslinya");
        app.Config.Projects.Remove(api);
        app.ShowPorts(new List<PortState>());
    }

    static async Task SharedPorts()
    {
        var root = TempDir();
        try
        {
            var c = AppConfig.Load(Path.Combine(root, "data", "config.json"));
            c.SshPort = 1;
            c.QemuDir = root;
            c.Extras = false;
            FakeDisk(root);
            int port = FreeRun(6);
            ProjectConfig add(string name)
            {
                var dir = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                File.WriteAllText(Path.Combine(dir, "compose.yaml"), "ports: [\"" + port + ":80\"]");
                c.Projects.Add(new ProjectConfig { Name = name, WindowsDir = dir, VmDir = "/home/dev/" + name.ToLowerInvariant(), Exclude = "", FirstCopyOnly = "" });
                return c.Projects.Last();
            }
            var toko = add("Toko");
            var gudang = add("Gudang");
            var now = S();
            int reads = 0;
            var answer = ComposeJson(("web", Port(port.ToString())), ("db", Port((port + 4).ToString())));
            var keeper = new PortKeeper(c, null, () => now) { Read = async (script, ct) => { reads++; await Task.Yield(); return answer; } };
            var said = new List<string>();
            CliPlan plan(ProjectConfig p, params string[] args) => CliPlan.Create(c, args, p.WindowsDir, new Dictionary<string, string>());
            async Task<CliPlan> run(ProjectConfig p, params string[] args)
            {
                var x = plan(p, args);
                var set = x.ReadSet();
                if (x.Command.CreatesContainers)
                    await keeper.Prepare(p, set, said.Add, default);
                x.Attach(set, keeper.FileFor(p, set, x.Command.CreatesContainers));
                return x;
            }

            // Dua terminal pada saat yang sama.
            var both = await Task.WhenAll(run(toko, "compose", "up", "-d"), run(gudang, "compose", "up", "-d"));
            Ok(toko.VmPortMap.Count == 0 && gudang.VmPortMap[port] == port + 1 && gudang.VmPortMap[port + 4] == port + 5, "dua terminal bersamaan tidak memilih port yang sama: " + string.Join(" ", gudang.VmPortMap.Select(m => m.Key + ">" + m.Value)));
            Ok(said.Count == 2 && said[0] == "Port " + port + " dipakai Toko. Gudang memakai " + (port + 1) + ".", "pengalihan dijelaskan: " + string.Join(" ", said));
            Ok(both[0].Before.Contains("host.docker.internal:10.0.2.2") && !both[0].Before.Contains("!override"), "proyek yang tidak dialihkan hanya mendapat alamat laptop ini");
            Ok(both[1].Before.Contains("host.docker.internal:10.0.2.2") && both[1].Before.Contains("!override"), "yang dialihkan mendapat keduanya");
            foreach (var command in new[] { "ps", "logs", "down", "exec", "build" })
                Ok((await run(toko, "compose", command)).Before == null, "compose " + command + " tidak membuat container, jadi berjalan persis seperti biasa");
            var extra = both[1].Env["COMPOSE_FILE"].Split(':');
            Ok(extra.Length == 2 && extra[0] == "/home/dev/gudang/compose.yaml" && extra[1].StartsWith("/home/dev/.vmcontrol/port/") && both[1].Before.Contains(extra[1]), "file tambahan ada di luar folder proyek: " + extra[1]);
            Ok(CliHost.Script("/home/dev/gudang", both[1].Args, both[1].Env, "1", null, both[1].Before).Contains("&& mkdir -p '/home/dev/gudang' && cd "), "file tambahan ditulis sebelum docker berjalan");

            // Perintah lain memakai file yang sama, tanpa membaca ulang.
            Ok(reads == 2, "file compose dibaca satu kali untuk tiap proyek: " + reads);
            foreach (var command in new[] { "ps", "logs", "down", "up" })
                Ok((await run(gudang, "compose", command)).Env.GetValueOrDefault("COMPOSE_FILE") == string.Join(":", extra), "compose " + command + " memakai file tambahan yang sama");
            Ok(reads == 2, "file yang tidak berubah tidak dibaca lagi");
            Ok(!(await run(gudang, "compose", "config")).Env.ContainsKey("COMPOSE_FILE"), "compose config memperlihatkan file pengguna apa adanya");
            Ok((await run(gudang, "ps")).Before == null, "perintah tanpa compose tidak berubah");

            // Yang diingat bertahan saat aplikasi dibuka lagi, juga setelah Toko dihapus.
            Ok(AppConfig.Load(c.FilePath).Projects.Single(p => p.Name == "Gudang").VmPortMap[port] == port + 1, "port barunya disimpan");
            c.Projects.Remove(toko);
            said.Clear();
            await run(gudang, "compose", "up");
            Ok(gudang.VmPortMap[port] == port + 1 && said.Count == 0, "port asli sudah bebas: alamatnya tidak berganti sendiri");
            c.Projects.Insert(0, toko);

            // Container di luar proyek merebut port penggantinya.
            now = S(Publishing("", "lepas", (port + 1, 80)));
            now.Containers[0].WorkingDir = "";
            await run(gudang, "compose", "up");
            Ok(gudang.VmPortMap[port] == port + 2 && reads == 3, "port pengganti dipakai container lain: dipilih lagi");
            now = S(Publishing("gudang", "gudang-web", (port + 2, 80)));
            await run(gudang, "compose", "up");
            Ok(gudang.VmPortMap[port] == port + 2 && reads == 3, "container-nya sendiri bukan bentrok");

            // -f dari pengguna adalah kumpulan file lain.
            File.WriteAllText(Path.Combine(gudang.WindowsDir, "dev.yml"), "x");
            var f = await run(gudang, "compose", "-f", "compose.yaml", "-f", "dev.yml", "up", "-d");
            var typed = string.Join(" ", f.Args);
            Ok(typed.StartsWith("compose -f /home/dev/gudang/compose.yaml -f /home/dev/gudang/dev.yml -f /home/dev/.vmcontrol/port/") && typed.EndsWith(".yaml up -d") && !typed.Contains(extra[1]) && !f.Env.ContainsKey("COMPOSE_FILE"), "-f: file tambahan disisipkan setelahnya: " + typed);
            Ok(plan(gudang, "compose", "--project-directory", ".", "up").ReadSet() == null && plan(gudang, "compose", "-f", "-", "up").ReadSet() == null, "file compose yang tidak pasti: tidak ada yang dialihkan");

            // Isi compose berganti.
            File.WriteAllText(Path.Combine(gudang.WindowsDir, "compose.yaml"), "ports: [\"9000:80\"]");
            gudang.PortSets = gudang.PortSets.Where(s => !s.Files.Contains("dev.yml")).ToList();
            answer = ComposeJson(("web", Port((port + 3).ToString())));
            var changed = await run(gudang, "compose", "up");
            Ok(gudang.VmPortMap.Count == 0 && !changed.Before.Contains("!override") && !changed.Before.Contains("\"db\""), "file compose diubah: catatan lama tidak dipakai lagi, termasuk layanan yang sudah dihapus");
            int before = reads;
            File.WriteAllText(Path.Combine(gudang.WindowsDir, ".env"), "PORT=1");
            await run(gudang, "compose", "up");
            Ok(reads == before + 1, ".env diubah: dibaca ulang");
            File.WriteAllText(Path.Combine(gudang.WindowsDir, "compose.yaml"), "include:\n  - lain.yaml\n");
            await run(gudang, "compose", "up");
            await run(gudang, "compose", "up");
            Ok(reads == before + 3, "file yang menyertakan file lain selalu dibaca ulang");

            // Selalu pakai port asli.
            answer = ComposeJson(("web", Port(port.ToString())));
            gudang.FixedPorts = true;
            f = await run(gudang, "compose", "up");
            Ok(gudang.VmPortMap.Count == 0 && !f.Before.Contains("!override") && f.Before.Contains("extra_hosts") && gudang.Claims().Contains(port), "Selalu pakai port asli: tidak dialihkan, tetapi portnya tetap dihormati proyek lain");
            gudang.FixedPorts = false;
            answer = null;
            File.WriteAllText(Path.Combine(gudang.WindowsDir, "compose.yaml"), "rusak:");
            f = await run(gudang, "compose", "up");
            Ok(f.Before == null && f.Args.SequenceEqual(["compose", "up"]), "file compose yang salah dijelaskan docker sendiri");
            File.WriteAllText(Path.Combine(gudang.WindowsDir, ".env"), "COMPOSE_FILE=a.yml:b.yml # dua\n");
            foreach (var n in new[] { "a.yml", "b.yml" })
                File.WriteAllText(Path.Combine(gudang.WindowsDir, n), "");
            Ok(string.Join(" ", plan(gudang, "compose", "ps").ReadSet().Files) == "/home/dev/gudang/a.yml /home/dev/gudang/b.yml", "COMPOSE_FILE di .env diikuti");

            using (new FileStream(Path.Combine(gudang.WindowsDir, ".env"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Ok(CliPlan.SetOf(gudang) == null, ".env sedang dikunci program lain: tidak melempar kesalahan");

            // Port yang sedang dipegang container sendiri tidak dilepas, walaupun proyek lain juga memintanya.
            answer = ComposeJson(("web", Port(port.ToString())));
            gudang.FixedPorts = true;
            gudang.PortSets = [new PortSet { Files = "x", Asked = [port] }];
            Ok(gudang.Claims().Contains(port), "Gudang meminta port yang sama");
            now = S(Publishing("toko", "toko-web", (port, 80)));
            await run(toko, "compose", "up", "-d");
            Ok(toko.VmPortMap.Count == 0, "proyek yang sedang berjalan tetap di portnya");
            now = S();
            gudang.FixedPorts = false;
            gudang.PortSets = [];

            // Proyek yang sudah berjalan sebelum fitur ini ada.
            var lama = add("Lama");
            Ok(keeper.Observe(S(Publishing("lama", "lama-web", (8123, 80), (49153, 81)))) && lama.Claims().SetEquals([8123]), "port yang sedang dipakai dicatat, kecuali yang dipilih docker sendiri");
            Ok(!keeper.Observe(S()) && lama.Claims().Contains(8123), "tetap miliknya setelah dimatikan");

            // Tombol di aplikasi.
            File.Delete(Path.Combine(gudang.WindowsDir, ".env"));
            File.WriteAllText(Path.Combine(gudang.WindowsDir, "compose.yaml"), "baru");
            answer = ComposeJson(("web", Port(port.ToString())));
            gudang.PortSets = []; // seperti baru ditambahkan
            await keeper.Prepare(toko, CliPlan.SetOf(toko), said.Add, default);
            await keeper.Prepare(gudang, CliPlan.SetOf(gudang), said.Add, default);
            Ok(gudang.VmPortMap[port] == port + 1 && (await run(gudang, "compose", "ps")).Env["COMPOSE_FILE"].Split(':')[1] == keeper.FileFor(gudang, CliPlan.SetOf(gudang)).Path, "tombol dan terminal memakai file tambahan yang sama");

            // Catatan dari versi sebelumnya belum berisi layanannya.
            answer = ComposeJson(("web", null));
            toko.PortSets.ForEach(s => s.Hosts = null);
            int again = reads;
            var old = await run(toko, "compose", "up");
            await run(toko, "compose", "up");
            Ok(reads == again + 1 && old.Before.Contains("extra_hosts"), "catatan lama dibaca ulang satu kali");
        }
        finally { await DeleteSoon(root); }
    }
}
