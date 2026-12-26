using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>Penyiapan laptop baru, tanpa VM dan tanpa internet.</summary>
static partial class Tests
{
    static async Task Setup()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmc-siap é " + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(dir);
        try
        {
            await LaptopChecks(dir);
            await Downloads(Path.Combine(dir, "cache"));
            await Identity(Path.Combine(dir, "kunci"));
            Seed(dir);
            NewVmArguments(dir);
            ForgetHost(Path.Combine(dir, "known_hosts"));
            await SetupRuns(Path.Combine(dir, "rangkaian"));
        }
        finally { Directory.Delete(dir, true); }
    }

    sealed class FakeWeb : HttpMessageHandler
    {
        public Func<Uri, HttpResponseMessage> Answer = _ => new HttpResponseMessage(HttpStatusCode.OK);
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(Answer(r.RequestUri));
    }

    // ---------- 4.1 ----------

    static async Task LaptopChecks(string dir)
    {
        var web = new FakeWeb();
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        const long gb = 1L << 30;
        Func<string, LaptopCheck> check = exe => new LaptopCheck(Path.Combine(dir, "belum", "ada"), exe, web)
        {
            FreeBytes = _ => 41 * gb,
            MemoryBytes = () => 16 * gb - 300_000_000, // sebagian dipakai perangkat keras, jadi tidak pernah tepat 16
            QemuArguments = "cmd.exe",
            SshDir = Path.Combine(sys, "OpenSSH"),
            Sites = new[] { new Uri("https://ubuntu.uji/a.img"), new Uri("https://docker.uji/x") }
        };
        var good = Path.Combine(sys, "where.exe"); // program kecil bawaan Windows, sebagai pengganti QEMU
        Func<LaptopCheck, Task<List<CheckResult>>> bad = async c => (await c.Run(default)).Where(r => !r.Ok).ToList();
        var all = await check(good).Run(default);
        Ok(all.Count == 6 && all.All(r => r.Ok), "laptop yang memenuhi syarat lulus: " + string.Join(" | ", all.Select(r => r.Name + "=" + r.Message)));

        var messages = new List<string>();
        Func<string, LaptopCheck, bool, string, Task> fails = async (what, c, blocking, contains) =>
        {
            var r = await bad(c);
            messages.AddRange(r.Select(x => x.Message));
            Ok(r.Count == 1 && r[0].Blocking == blocking && r[0].Message.Contains(contains), what + ": " + string.Join(" | ", r.Select(x => x.Message)));
        };
        var c1 = check(good);
        c1.FreeBytes = _ => 12 * gb;
        await fails("disk kurang dari 40 GB menghentikan penyiapan", c1, true, "12 GB");
        c1 = check(good);
        c1.FreeBytes = _ => throw new IOException("drive hilang");
        await fails("disk yang tidak bisa diperiksa dijelaskan", c1, true, "drive hilang");
        c1 = check(good);
        c1.MemoryBytes = () => 8 * gb;
        await fails("RAM kecil hanya peringatan", c1, false, "8 GB");
        c1 = check(good);
        c1.SshDir = dir;
        await fails("OpenSSH tidak ada", c1, true, "ssh.exe");
        await fails("QEMU tidak ada", check(Path.Combine(dir, "qemu.exe")), true, "tidak ditemukan");
        File.WriteAllText(Path.Combine(dir, "rusak.exe"), "bukan program");
        // Kodenya tergantung versi Windows: bukan program (193) atau tidak cocok (216).
        var native = new[] { 193, 216 }.Select(n => new System.ComponentModel.Win32Exception(n).Message.Replace("%1", "rusak.exe").Trim(' ', '.')).ToArray();
        var refused = check(Path.Combine(dir, "rusak.exe"));
        await fails("QEMU yang ditolak Windows: pesan aslinya ditampilkan", refused, true, native.First((await refused.Run(default)).Single(r => !r.Ok).Message.Contains));
        c1 = check(good);
        c1.QemuArguments = "program-yang-tidak-ada-xyz";
        await fails("QEMU yang gagal berjalan: kode dan pesan aslinya", c1, true, "1");
        web.Answer = u => u.Host == "ubuntu.uji" ? throw new HttpRequestException("nama tidak dikenal") : new HttpResponseMessage(HttpStatusCode.OK);
        await fails("situs tidak terjangkau", check(good), true, "ubuntu.uji");
        web.Answer = u => new HttpResponseMessage(u.Host == "docker.uji" ? HttpStatusCode.ProxyAuthenticationRequired : HttpStatusCode.OK);
        await fails("proxy yang meminta login", check(good), true, "login");
        web.Answer = u => new HttpResponseMessage(u.Host == "docker.uji" ? HttpStatusCode.Forbidden : HttpStatusCode.OK);
        await fails("situs yang ditolak", check(good), true, "403");
        web.Answer = _ => new HttpResponseMessage(HttpStatusCode.OK);
        Ok(messages.Count == 10 && messages.All(m => m.Split(". ").Length >= 2 && !Regex.IsMatch(m, @"\b(IT|admin|administrator)\b", RegexOptions.IgnoreCase)), "tiap kegagalan memuat tindakan, tanpa menyuruh menghubungi IT");
    }

    // ---------- 4.2 ----------

    /// <summary>Server web kecil yang bisa memutus koneksi di tengah unduhan.</summary>
    sealed class FileServer : IDisposable
    {
        readonly TcpListener l = new TcpListener(IPAddress.Loopback, 0);
        public byte[] Body;
        public bool Ranges = true, Stall;
        /// <summary>Putus setelah sekian byte, sekali untuk tiap isi.</summary>
        public readonly Queue<int> Cuts = new Queue<int>();
        public readonly List<string> Asked = new List<string>();
        public Uri Url => new Uri("http://127.0.0.1:" + ((IPEndPoint)l.LocalEndpoint).Port + "/isi/komponen.img?x=1");

        public FileServer(byte[] body)
        {
            Body = body;
            l.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient c;
                    try
                    { c = await l.AcceptTcpClientAsync(); }
                    catch (Exception) { return; }
                    _ = Task.Run(() => { using (c) try { Serve(c); } catch (IOException) { } });
                }
            });
        }

        void Serve(TcpClient c)
        {
            var s = c.GetStream();
            var r = new StreamReader(s, Encoding.ASCII);
            string range = "";
            for (string line; !string.IsNullOrEmpty(line = r.ReadLine());)
                if (line.StartsWith("Range:", StringComparison.OrdinalIgnoreCase))
                    range = line.Substring(6).Trim();
            int cut;
            lock (Asked)
            {
                Asked.Add(range);
                cut = Cuts.Count > 0 ? Cuts.Dequeue() : int.MaxValue;
            }
            int from = Ranges && range != "" ? int.Parse(Regex.Match(range, @"bytes=(\d+)-").Groups[1].Value) : 0;
            string head = from >= Body.Length && from > 0 ? "416 Range Not Satisfiable\r\nContent-Range: bytes */" + Body.Length + "\r\nContent-Length: 0"
                : from > 0 ? "206 Partial Content\r\nContent-Range: bytes " + from + "-" + (Body.Length - 1) + "/" + Body.Length + "\r\nContent-Length: " + (Body.Length - from)
                : "200 OK\r\nContent-Length: " + Body.Length;
            s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 " + head + "\r\nConnection: close\r\n\r\n"));
            if (from < Body.Length)
                s.Write(Body, from, Math.Min(Body.Length - from, cut));
            s.Flush();
            if (Stall && cut != int.MaxValue)
                Thread.Sleep(3000);
        }

        public void Dispose() => l.Stop();
    }

    static async Task Downloads(string cache)
    {
        var body = new byte[700_000];
        new Random(5).NextBytes(body);
        var hash = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        // Salinan sebentar buatan Windows (KOMPONEN.IMG.tmp) dilewati; file kita selalu berhuruf kecil.
        Func<string, bool> ours = f => !f.EndsWith(".tmp") || f.Substring(0, f.Length - 4).Any(char.IsLower);
        Func<string[]> files = () => Directory.Exists(cache) ? Directory.GetFiles(cache).Select(Path.GetFileName).Where(ours).ToArray() : new string[0];
        Action clear = () =>
        {
            for (int i = 0; Directory.Exists(cache); i++)
                try
                {
                    Directory.Delete(cache, true);
                }
                catch (Exception e) when (i < 50 && (e is IOException || e is UnauthorizedAccessException)) { Thread.Sleep(100); } // salinan sebentar itu masih dipegang Windows
        };
        var d = new ComponentDownload(new SocketsHttpHandler { UseProxy = false }) { RetryDelay = TimeSpan.FromMilliseconds(10), Stalled = TimeSpan.FromMilliseconds(700) };
        Func<FileServer, string, CancellationToken, Task<string>> get = (s, h, ct) => d.Get(s.Url, h, cache, null, ct);
        Func<Func<Task>, Task<string>> error = async a => { try { await a(); return null; } catch (Exception e) { return e.GetType().Name + ": " + e.Message; } };

        using (var s = new FileServer(body))
        {
            var seen = new List<(long Done, long Total)>();
            var path = await d.Get(s.Url, hash.ToUpperInvariant(), cache, new Sink(x => { lock (seen) seen.Add(x); }), default);
            Ok(Path.GetFileName(path) == "komponen.img" && File.ReadAllBytes(path).SequenceEqual(body) && files().Length == 1, "unduhan utuh, tanpa file sementara tersisa");
            Ok(seen.Count > 0 && seen[^1] == (body.Length, body.Length) && seen.Zip(seen.Skip(1)).All(x => x.First.Done <= x.Second.Done), "kemajuan sampai selesai");
            await get(s, hash, default);
            Ok(s.Asked.Count == 1, "file di cache dengan hash benar tidak diunduh lagi");
            File.WriteAllText(path, "versi lama");
            Ok(File.ReadAllBytes(await get(s, hash, default)).Length == body.Length, "file cache yang hash-nya berbeda diganti");
        }
        clear();
        using (var s = new FileServer(body))
        {
            s.Cuts.Enqueue(200_000);
            s.Cuts.Enqueue(100_000);
            var path = await get(s, hash, default);
            Ok(File.ReadAllBytes(path).SequenceEqual(body) && string.Join(",", s.Asked) == ",bytes=200000-,bytes=300000-", "terputus dua kali: dilanjutkan dari posisi terakhir: " + string.Join(",", s.Asked));
        }
        clear();
        using (var s = new FileServer(body) { Stall = true })
        {
            s.Cuts.Enqueue(150_000);
            Ok(File.ReadAllBytes(await get(s, hash, default)).SequenceEqual(body) && s.Asked.Count == 2, "server yang diam dianggap terputus");
        }
        clear();
        using (var s = new FileServer(body))
        {
            var stop = new CancellationTokenSource();
            s.Cuts.Enqueue(200_000);
            var e = await error(() => d.Get(s.Url, hash, cache, new Sink(x => { if (x.Done > 100_000) stop.Cancel(); }), stop.Token));
            var left = files();
            Ok(e != null && e.StartsWith("TaskCanceled") | e.StartsWith("OperationCanceled") && left.Length == 1 && left[0].EndsWith(".sebagian"), "dibatalkan: bagian yang sudah ada disimpan: " + e + " " + string.Join(",", left));
            await get(s, hash, default);
            Ok(s.Asked[^1].StartsWith("bytes=") && files().Single() == "komponen.img", "dilanjutkan setelah aplikasi ditutup: " + s.Asked[^1]);
        }
        clear();
        using (var s = new FileServer(body) { Ranges = false })
        {
            s.Cuts.Enqueue(200_000);
            Ok(File.ReadAllBytes(await get(s, hash, default)).SequenceEqual(body) && s.Asked.Count == 2, "server tanpa dukungan Range mengulang dari awal");
        }
        clear();
        using (var s = new FileServer(body))
        {
            var e = await error(() => get(s, new string('0', 64), default));
            Ok(e != null && e.Contains("rusak") && files().Length == 0, "hash salah: file dihapus dan dijelaskan: " + e);
        }
        clear();
        using (var s = new FileServer(body))
        {
            s.Cuts.Enqueue(300_000);
            for (int i = 0; i < 30; i++)
                s.Cuts.Enqueue(0);
            var e = await error(() => get(s, hash, default));
            Ok(e != null && e.Contains("terputus") && files().Single().EndsWith(".sebagian") && s.Asked.Count < 15, "putus terus: berhenti dengan pesan, bagian yang ada disimpan: " + e);
            // Sisa yang sudah lengkap tetapi belum diberi nama akhir.
            File.WriteAllBytes(Path.Combine(cache, files().Single()), body);
            s.Cuts.Clear();
            Ok(File.ReadAllBytes(await get(s, hash, default)).SequenceEqual(body), "bagian yang ternyata sudah lengkap langsung dipakai");
        }
        clear();
        Ok(Regex.IsMatch(Components.UbuntuSha256, "^[0-9a-f]{64}$") && Components.UbuntuImage.AbsolutePath.Contains("/release-20"), "alamat Ubuntu bertanggal, jadi isinya tidak berganti");
    }

    sealed class Sink : IProgress<(long Done, long Total)>
    {
        readonly Action<(long Done, long Total)> on;
        public Sink(Action<(long Done, long Total)> on) { this.on = on; }
        public void Report((long Done, long Total) x) => on(x);
    }

    // ---------- 4.3 ----------

    static async Task Identity(string dir)
    {
        string a = Path.Combine(dir, "satu", "id_ed25519"), b = Path.Combine(dir, "dua", "id_ed25519");
        var ids = new VmIdentity();
        string ka = await ids.Create(a), kb = await ids.Create(b);
        Ok(Regex.IsMatch(ka, @"^ssh-ed25519 [A-Za-z0-9+/=]+ vm-control$") && ka != kb, "tiap folder mendapat kunci sendiri, tanpa nama pengguna: " + ka);
        if (!File.Exists(a))
            return;
        var bytes = File.ReadAllBytes(a);
        Ok(await ids.Create(a) == ka && File.ReadAllBytes(a).SequenceEqual(bytes), "kunci yang sudah ada tidak ditimpa");
        File.Delete(a + ".pub");
        Ok((await ids.Create(a)).StartsWith(string.Join(" ", ka.Split(' ').Take(2))), "kunci publik yang hilang dibaca dari kunci pribadinya");
        var rules = new FileInfo(a).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToList();
        Ok(rules.Count == 1 && rules[0].IdentityReference.Equals(WindowsIdentity.GetCurrent().User), "kunci pribadi hanya bisa dibaca akun ini");
        Ok(Directory.GetFileSystemEntries(Path.GetDirectoryName(b)).Length == 2, "tidak ada file sementara tersisa");
        File.WriteAllText(b, "rusak");
        Exception e = null;
        try
        { await ids.Create(b); }
        catch (Exception x) { e = x; }
        Ok(e != null && File.ReadAllText(b) == "rusak", "kunci rusak dilaporkan, tidak diganti diam-diam: " + e?.Message);
    }

    static string Certificate(string subject)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var c = new CertificateRequest(subject, key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1));
        return c.ExportCertificatePem();
    }

    static (JsonElement User, JsonElement Meta, byte[] Raw) ReadSeed(string iso)
    {
        using var f = File.OpenRead(iso);
        using var cd = new DiscUtils.Iso9660.CDReader(f, true);
        Func<string, string> read = n =>
        {
            using var r = new StreamReader(cd.OpenFile(n + ".", FileMode.Open)); // titik di akhir dibuang oleh Linux
            return r.ReadToEnd();
        };
        var user = read("user-data");
        Ok(user.StartsWith("#cloud-config\n") && !user.Contains('\r'), "user-data dikenali cloud-init");
        return (JsonDocument.Parse(user.Substring(user.IndexOf('\n'))).RootElement, JsonDocument.Parse(read("meta-data")).RootElement, File.ReadAllBytes(iso));
    }

    static void Seed(string dir)
    {
        const string key = "ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIEuji vm-control";
        var iso = Path.Combine(dir, "seed.iso");
        var plain = new SeedOptions("vmc-1", "dev", key, null, new string[0]);
        SeedIso.Write(iso, plain);
        // Pemindai Windows bisa memegang cakram lama sesaat.
        var held = File.Open(iso, FileMode.Open, FileAccess.Read, FileShare.Read);
        var release = Task.Delay(400).ContinueWith(_ => held.Dispose());
        Ok(!Throws(() => SeedIso.Write(iso, plain)), "cakram penyiapan yang sedang dipegang program lain dicoba lagi");
        release.Wait();
        Ok(File.Exists(iso), "ISO dibuat");
        if (!File.Exists(iso))
            return;
        var (u, meta, raw) = ReadSeed(iso);
        // Label yang diisi byte 0x20 0x20 dibaca Linux sebagai "CIDATA††††", dan kuncinya diam-diam tidak terpasang.
        Ok(raw.AsSpan(17 * 2048 + 40, 32).SequenceEqual(Encoding.BigEndianUnicode.GetBytes("CIDATA".PadRight(16))) && Encoding.ASCII.GetString(raw, 16 * 2048 + 40, 32).TrimEnd() == "CIDATA", "label CIDATA benar di kedua tempat");
        Ok(raw[17 * 2048] == 2 && raw[17 * 2048 + 1] == 'C', "sektor 17 memang deskriptor Joliet");
        var who = u.GetProperty("users")[0];
        Ok(meta.GetProperty("instance-id").GetString() == "vmc-1" && who.GetProperty("name").GetString() == "dev" && who.GetProperty("lock_passwd").GetBoolean()
            && who.GetProperty("sudo").GetString() == "ALL=(ALL) NOPASSWD:ALL" && who.GetProperty("groups")[0].GetString() == "docker" && who.GetProperty("ssh_authorized_keys")[0].GetString() == key, "akun tanpa password, dengan sudo, grup docker, dan kunci");
        Ok(!u.GetProperty("ssh_pwauth").GetBoolean() && u.GetProperty("disable_root").GetBoolean(), "login password SSH mati");
        Func<JsonElement, string, string> file = (x, path) => x.GetProperty("write_files").EnumerateArray().Where(f => f.GetProperty("path").GetString() == path).Select(f => f.GetProperty("content").GetString()).SingleOrDefault();
        var script = file(u, "/usr/local/sbin/vmcontrol-siapkan");
        Ok(script.Contains(Components.DockerRepository) && script.Contains("docker-compose-plugin") && script.Contains("flock") && !u.TryGetProperty("runcmd", out _), "skrip memasang Docker dan Compose dari repositori resmi, dijalankan VM Control");
        Ok(file(u, "/etc/docker/daemon.json") == null && !u.TryGetProperty("ca_certs", out _), "tanpa proxy dan sertifikat, tidak ada setelannya");

        string ca = Certificate("CN=\"Kantor: 'A' # é \\\\ \"\"x\"\"\""), ca2 = Certificate("CN=dua");
        SeedIso.Write(iso, plain with { Proxy = "http://127.0.0.1:3128", CaCertificates = new[] { "# kantor: \"utama\"\r\n" + ca.Replace("\n", "\r\n"), ca2 } });
        (u, _, _) = ReadSeed(iso);
        var pems = u.GetProperty("ca_certs").GetProperty("trusted").EnumerateArray().Select(x => X509Certificate2.CreateFromPem(x.GetString()).Thumbprint).ToArray();
        Ok(pems.SequenceEqual(new[] { ca, ca2 }.Select(x => X509Certificate2.CreateFromPem(x).Thumbprint)), "sertifikat dengan karakter khusus utuh, dan ISO lama diganti");
        var daemon = JsonDocument.Parse(file(u, "/etc/docker/daemon.json")).RootElement.GetProperty("proxies");
        Ok(daemon.GetProperty("https-proxy").GetString() == "http://10.0.2.2:3128/" && daemon.GetProperty("no-proxy").GetString().Contains("127.0.0.1"), "proxy di laptop sendiri dicapai lewat alamat laptop dari VM");
        SeedIso.Write(iso, plain with { Proxy = "http://proxy.kantor:8080/a%20b'\"$(reboot)\\#" });
        (u, _, _) = ReadSeed(iso);
        var proxy = JsonDocument.Parse(file(u, "/etc/docker/daemon.json")).RootElement.GetProperty("proxies").GetProperty("http-proxy").GetString();
        Ok(proxy == "http://proxy.kantor:8080/" && file(u, "/etc/apt/apt.conf.d/95vmcontrol-proxy").Contains("\"" + proxy + "\"") && file(u, "/etc/profile.d/vmcontrol-proxy.sh").Contains("'" + proxy + "'"), "proxy hanya diambil alamat dan portnya: " + proxy);

        foreach (var (o, what) in new[] { (plain with { Proxy = "bukan alamat" }, "proxy"), (plain with { Proxy = "http://nama:rahasia@p:1" }, "proxy dengan login"), (plain with { User = "a; reboot" }, "nama akun"), (plain with { PublicKey = key + "\nssh-rsa lain" }, "kunci"),
            (plain with { InstanceId = "a\nb" }, "identitas"), (plain with { CaCertificates = new[] { "-----BEGIN CERTIFICATE-----\nxx\n-----END CERTIFICATE-----" } }, "sertifikat") })
            Ok(Throws(() => SeedIso.Write(iso + ".x", o)) && !File.Exists(iso + ".x"), what + " yang tidak sah ditolak");
    }

    // ---------- 4.4 ----------

    static void NewVmArguments(string dir)
    {
        var path = Path.Combine(dir, "config.json");
        File.WriteAllText(path, "{ \"User\": \"dev\", \"SshPort\": 2222, \"Cpus\": 4 }");
        var c = AppConfig.Load(path);
        c.QemuDir = @"C:\q";
        var qemu = new QemuService(c, null);
        const string old = "-name ubuntu-vm -accel \"tcg,thread=multi,tb-size=1024\" -cpu max -smp 4 -m 6144 -drive \"file=C:\\q\\vm\\ubuntu.qcow2,if=virtio,cache=writeback,discard=unmap\"" +
            " -netdev \"user,id=n0,hostfwd=tcp:127.0.0.1:2222-:22,hostfwd=tcp:127.0.0.1:9443-:9443,hostfwd=tcp:127.0.0.1:3390-:3389\" -device virtio-net-pci,netdev=n0 -display none -serial \"file:C:\\q\\vm\\console.log\"";
        Ok(c.Extras && qemu.QemuArgs() == old, "setelan lama: argumen QEMU sama persis dengan sebelumnya");
        c.Extras = false;
        c.Save();
        Ok(!AppConfig.Load(path).Extras && qemu.QemuArgs() == old.Replace(",hostfwd=tcp:127.0.0.1:9443-:9443,hostfwd=tcp:127.0.0.1:3390-:3389", ""), "VM baru: hanya port SSH yang diteruskan");
        c.QemuDir = Path.Combine(dir, "vm baru, uji");
        Directory.CreateDirectory(Path.Combine(c.QemuDir, "vm"));
        var without = qemu.QemuArgs();
        File.WriteAllText(qemu.SeedIso, "x");
        Ok(qemu.QemuArgs() == without, "ISO yang tertinggal setelah penyiapan selesai tidak dipasang");
        File.WriteAllText(qemu.SetupMarker, "");
        var with = qemu.QemuArgs();
        File.Delete(qemu.SetupMarker);
        Ok(with == without + " -drive \"file=" + qemu.SeedIso.Replace(",", ",,") + ",media=cdrom,readonly=on\"" && qemu.QemuArgs() == without && without.Contains("vm baru,, uji"), "ISO penyiapan dipasang hanya selama penyiapan belum selesai; koma di nama folder aman");

        var busy = new TcpListener(IPAddress.Loopback, 0);
        busy.Start();
        int taken = ((IPEndPoint)busy.LocalEndpoint).Port;
        int free = TunnelService.FreePort(taken);
        Ok(free > taken && free < taken + 50, "port SSH yang terpakai dilewati: " + taken + " => " + free);
        busy.Stop();
        Ok(TunnelService.FreePort(taken) == taken && TunnelService.FreePort(2375) != 2375 && TunnelService.FreePort(9443) != 9443, "port kosong dipakai, port Docker dan Portainer tidak");

        using (var ssh = new SshClient(c))
        using (var t = new TunnelService(c, ssh))
        {
            c.DockerTunnel = false;
            c.Extras = true;
            var wanted = new[] { new PublishedPort("127.0.0.1", 3390, 3390) };
            Ok(t.Ensure(wanted).Single().Problem != null, "VM lama: port desktop Ubuntu dicadangkan");
            c.Extras = false;
            Ok(!(t.Ensure(wanted).Single().Problem ?? "").Contains("VM Control sendiri"), "VM baru: port itu bebas dipakai container");
        }
    }
}
