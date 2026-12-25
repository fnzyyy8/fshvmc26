using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public enum SetupStep { Check, Download, Disk, Identity, Boot, Install, Verify, Command }

/// <summary>
/// Membuat VM dari nol sampai perintah docker bisa dipakai. Tiap langkah melihat hasilnya sendiri,
/// jadi penyiapan yang terputus cukup dijalankan lagi. Disk VM yang sudah ada tidak pernah ditimpa.
/// </summary>
public class SetupService
{
    const string DiskSize = "40G"; // sama dengan ruang kosong yang disyaratkan LaptopCheck
    const string VerifyScript = """
        docker info >/dev/null || exit 1
        for i in 1 2 3 4; do
            docker run --rm hello-world && { docker image rm hello-world >/dev/null; exit 0; }
            sleep $((i * 5))
        done
        exit 1
        """;

    readonly AppConfig config;
    readonly QemuService qemu;
    readonly CliInstaller cli;
    readonly string qemuSource;

    // Diganti oleh tes.
    public Func<CancellationToken, Task<List<CheckResult>>> CheckLaptop;
    public Func<IProgress<(long Done, long Total)>, CancellationToken, Task<string>> Download;
    public Func<string, CancellationToken, Task> Resize;
    public Func<Action<string>, CancellationToken, FirstBoot, Task> StartVm;
    /// <summary>Skrip, sebagai root, batas waktu dalam detik, tiap baris keluaran, pembatalan.</summary>
    public Func<string, bool, int, Action<string>, CancellationToken, Task> InVm;
    public Func<string> WindowsProxy = FindProxy;
    public Func<IReadOnlyList<string>> Certificates = CompanyCertificates;

    /// <param name="qemuSource">Folder QEMU bawaan aplikasi. Disalin ke QemuDir, supaya VM yang menyala tidak menghalangi pembaruan aplikasi.</param>
    public SetupService(AppConfig config, SshClient ssh, QemuService qemu, CliInstaller cli, string qemuSource)
    {
        this.config = config;
        this.qemu = qemu;
        this.cli = cli;
        this.qemuSource = qemuSource;
        CheckLaptop = ct => new LaptopCheck(config.QemuDir, Path.Combine(qemuSource, Path.GetFileName(qemu.QemuExe))).Run(ct);
        Download = (p, ct) => new ComponentDownload().Get(Components.UbuntuImage, Components.UbuntuSha256, Path.Combine(config.DataDir, "cache"), p, ct);
        Resize = ResizeDisk;
        StartVm = qemu.Start;
        InVm = ssh.Stream;
    }

    /// <summary>true jika VM belum ada, atau penyiapannya belum selesai.</summary>
    public static bool Needed(AppConfig config)
    {
        var q = new QemuService(config, null);
        return !File.Exists(q.Disk) || File.Exists(q.SetupMarker);
    }

    public async Task Run(IProgress<(SetupStep Step, string Text)> progress, CancellationToken ct)
    {
        if (!Needed(config))
            throw new InvalidOperationException("VM sudah ada di " + config.QemuDir + ", jadi tidak disiapkan lagi. Tekan Start untuk menyalakannya.");
        var gate = new object();
        Action<string> At(SetupStep step, string title)
        {
            Action<string> say = text => { lock (gate) progress?.Report((step, text)); };
            say(title);
            ct.ThrowIfCancellationRequested();
            return say;
        }

        if (!File.Exists(qemu.Disk))
        {
            await Check(At(SetupStep.Check, "Memeriksa laptop..."), ct);
            var image = await Download(new Percent(At(SetupStep.Download, "Mengunduh Ubuntu " + Components.UbuntuVersion + "...")), ct);
            At(SetupStep.Disk, "Membuat disk VM...");
            await CreateDisk(image, ct);
        }

        At(SetupStep.Identity, "Membuat kunci VM...");
        var key = await new VmIdentity().Create(Path.Combine(config.QemuDir, "vm", "id_ed25519"));
        var proxy = await Task.Run(WindowsProxy, ct);
        var certificates = await Task.Run(Certificates, ct);

        await Boot(At(SetupStep.Boot, "Menyalakan VM untuk pertama kali. Ini perlu beberapa menit..."), () => Prepare(key, proxy, certificates), ct);
        await Install(At(SetupStep.Install, "Memasang Docker di VM..."), ct);
        await Verify(At(SetupStep.Verify, "Mencoba Docker..."), ct);

        At(SetupStep.Command, "Mengaktifkan perintah docker...");
        cli.Enabled = true;
        File.Delete(qemu.SetupMarker); // paling akhir: mulai sekarang ini VM biasa
        qemu.RemoveSeed();
    }

    async Task Check(Action<string> say, CancellationToken ct)
    {
        var bad = (await CheckLaptop(ct)).Where(r => !r.Ok).ToList();
        foreach (var r in bad)
            say(r.Message);
        if (bad.Any(r => r.Blocking))
            throw new Exception(string.Join("\n", bad.Where(r => r.Blocking).Select(r => r.Message)));
    }

    /// <summary>Paling banyak 12 GB dan setengah RAM laptop, sisanya untuk Windows.</summary>
    public static int Memory(int laptopMb) => Math.Clamp(laptopMb / 2 / 512 * 512, 2048, 12288);

    async Task CreateDisk(string image, CancellationToken ct)
    {
        var vm = Path.GetDirectoryName(qemu.Disk);
        Directory.CreateDirectory(vm);
        await CopyQemu(ct);

        config.Extras = false;
        config.DockerTunnel = false; // port tanpa password; terminal memakai docker.exe
        config.Cpus = Math.Min(4, Environment.ProcessorCount); // hasil uji 0A
        config.MemoryMb = Memory(Desktop.MemoryMb);
        config.Save();

        var part = qemu.Disk + ".sebagian";
        await Copy(image, part, ct);
        await Resize(part, ct);
        File.WriteAllText(qemu.SetupMarker, ""); // sebelum disknya, supaya disk setengah jadi tidak dianggap VM biasa
        await Move(part, qemu.Disk, false, ct);
    }

    async Task CopyQemu(CancellationToken ct)
    {
        if (File.Exists(qemu.QemuExe))
            return;
        var to = Path.GetDirectoryName(qemu.QemuExe);
        var exe = Path.GetFileName(qemu.QemuExe);
        // Programnya disalin terakhir: jika sudah ada, berarti folder ini lengkap.
        foreach (var from in Directory.GetFiles(qemuSource, "*", SearchOption.AllDirectories).OrderBy(f => Path.GetFileName(f).Equals(exe, StringComparison.OrdinalIgnoreCase)))
        {
            var target = Path.Combine(to, Path.GetRelativePath(qemuSource, from));
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            await Copy(from, target + ".sebagian", ct);
            await Move(target + ".sebagian", target, true, ct);
        }
    }

    static async Task Copy(string from, string to, CancellationToken ct)
    {
        using var a = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, true);
        using var b = new FileStream(to, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20, true);
        await a.CopyToAsync(b, 1 << 20, ct);
    }

    static async Task Move(string from, string to, bool overwrite, CancellationToken ct)
    {
        for (int i = 1; ; i++)
            try
            {
                File.Move(from, to, overwrite);
                return;
            }
            catch (Exception e) when (i < 20 && (overwrite || !File.Exists(to)) && (e is IOException || e is UnauthorizedAccessException)) { await Task.Delay(300, ct); } // pemindai Windows
    }

    async Task ResizeDisk(string path, CancellationToken ct)
    {
        var r = await ProcessRunner.Exec(qemu.QemuImg, "resize -q -f qcow2 \"" + path + "\" " + DiskSize, 120000, null, ct);
        ct.ThrowIfCancellationRequested();
        if (!r.Ok)
            throw new Exception("Disk VM tidak bisa dibuat: " + r.Message.TrimEnd('.') + ". Coba lagi.");
    }

    /// <summary>
    /// Sebelum tiap kali QEMU dijalankan. Nomor instans baru membuat cloud-init mengulang semuanya,
    /// karena booting yang mati di tengah jalan bisa meninggalkan VM tanpa akun.
    /// </summary>
    void Prepare(string key, string proxy, IReadOnlyList<string> certificates)
    {
        SeedIso.Write(qemu.SeedIso, new SeedOptions("vmcontrol-" + Guid.NewGuid().ToString("N"), config.User, key, proxy, certificates));
        int port = TunnelService.FreePort(config.SshPort);
        if (port != config.SshPort)
        {
            config.SshPort = port;
            config.Save();
        }
        KnownHosts.Forget(Path.Combine(config.DataDir, "known_hosts"), port); // cloud-init juga membuat kunci server baru
    }

    async Task Boot(Action<string> say, Action prepare, CancellationToken ct)
    {
        var start = StartVm(say, ct, new FirstBoot(TimeSpan.FromMinutes(20), prepare));
        string last = null;
        while (await Task.WhenAny(start, Task.Delay(2000, CancellationToken.None)) != start)
        {
            var line = qemu.ReadConsole(4000).Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim();
            if (line != null && line != last)
                say(last = line);
        }
        await start;
        ct.ThrowIfCancellationRequested(); // Start hanya berhenti menunggu saat dibatalkan
    }

    async Task Install(Action<string> say, CancellationToken ct)
    {
        for (int attempt = 1; ; attempt++)
            try
            {
                await InVm(SeedIso.Script, true, 3600, say, ct);
                ct.ThrowIfCancellationRequested();
                return;
            }
            // Koneksinya yang putus, misalnya laptop sempat tidur. Skripnya aman diulang.
            catch (Exception e) when (attempt < 4 && e.Message.StartsWith("Kode keluar 255") && !ct.IsCancellationRequested)
            {
                if (!qemu.IsRunning)
                    throw new Exception("VM berhenti di tengah pemasangan Docker. Jalankan penyiapan lagi. Yang sudah selesai tidak diulang.", e);
                say("Koneksi ke VM terputus. Dicoba lagi...");
                await Task.Delay(5000, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException && !ct.IsCancellationRequested)
            {
                throw new Exception("Docker belum terpasang di VM: " + e.Message.TrimEnd('.') + ". Periksa sambungan internet, lalu jalankan penyiapan lagi. Yang sudah selesai tidak diulang.", e);
            }
    }

    async Task Verify(Action<string> say, CancellationToken ct)
    {
        try
        {
            await InVm(VerifyScript, false, 900, say, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException && !ct.IsCancellationRequested)
        {
            throw new Exception("Docker sudah terpasang, tetapi container uji gagal: " + e.Message.TrimEnd('.') + ". Periksa sambungan internet, lalu jalankan penyiapan lagi. Yang sudah selesai tidak diulang.", e);
        }
        ct.ThrowIfCancellationRequested();
    }

    static string FindProxy()
    {
        var site = new Uri(Components.DockerRepository);
        var proxy = HttpClient.DefaultProxy.IsBypassed(site) ? null : HttpClient.DefaultProxy.GetProxy(site);
        return proxy == null || proxy == site ? null : proxy.ToString();
    }

    static IReadOnlyList<string> CompanyCertificates()
    {
        X509Certificate2Collection Read(StoreName name, StoreLocation place)
        {
            using var s = new X509Store(name, place);
            s.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            return s.Certificates;
        }
        // Root milik pengguna sudah mencakup milik laptop. AuthRoot berisi sertifikat umum, yang juga sudah dikenal Ubuntu.
        return CompanyCertificates(Read(StoreName.Root, StoreLocation.CurrentUser), Read(StoreName.AuthRoot, StoreLocation.LocalMachine));
    }

    /// <summary>Sertifikat penerbit yang ditambahkan perusahaan, bukan bawaan Windows.</summary>
    public static IReadOnlyList<string> CompanyCertificates(IEnumerable<X509Certificate2> trusted, IEnumerable<X509Certificate2> common)
    {
        var known = common.Select(c => c.Thumbprint).ToHashSet();
        return trusted.Where(c => !known.Contains(c.Thumbprint) && c.NotAfter > DateTime.Now && c.NotBefore <= DateTime.Now
                && c.Extensions.OfType<X509BasicConstraintsExtension>().Any(x => x.CertificateAuthority) && !c.Subject.Contains("Microsoft"))
            .DistinctBy(c => c.Thumbprint).Select(c => c.ExportCertificatePem()).ToList();
    }

    /// <summary>Kemajuan unduhan, sekali untuk tiap persen.</summary>
    sealed class Percent(Action<string> say) : IProgress<(long Done, long Total)>
    {
        long last = -1;
        public void Report((long Done, long Total) x)
        {
            long now = x.Total > 0 ? x.Done * 100 / x.Total : 0;
            if (now == last)
                return;
            last = now;
            say("Mengunduh Ubuntu: " + now + "% (" + (x.Done >> 20) + " dari " + (x.Total >> 20) + " MB)");
        }
    }
}
