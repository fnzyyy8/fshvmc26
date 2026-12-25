using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using VmControl;

/// <summary>Rangkaian penyiapan dengan VM tiruan: dihentikan di tiap langkah, lalu dilanjutkan.</summary>
static partial class Tests
{
    static void ForgetHost(string file)
    {
        File.WriteAllText(file, "[127.0.0.1]:2222 ssh-ed25519 AAA\n[127.0.0.1]:2299 ssh-ed25519 BBB\n[127.0.0.1]:2222 ssh-rsa CCC\n");
        KnownHosts.Forget(file, 2222);
        Ok(File.ReadAllText(file) == "[127.0.0.1]:2299 ssh-ed25519 BBB\n", "kunci VM lama dilupakan, yang lain tetap");
        KnownHosts.Forget(file + "-tidak-ada", 2222);
        Ok(!File.Exists(file + "-tidak-ada"), "tanpa file known_hosts tidak ada yang dibuat");
    }

    sealed class Steps : IProgress<(SetupStep Step, string Text)>
    {
        public readonly List<(SetupStep Step, string Text)> All = new List<(SetupStep, string)>();
        public Action<SetupStep> On = _ => { };
        public void Report((SetupStep Step, string Text) x)
        {
            All.Add(x);
            On(x.Step);
        }
    }

    /// <summary>Laptop tiruan. Disk dan prosesnya bertahan saat "aplikasi" dibuka ulang.</summary>
    sealed class FakeLaptop
    {
        public readonly string Dir, Source, Image;
        readonly RegistryKey registry;
        public bool Running, DockerReady;
        public int Downloads, Launches, Checks;
        public List<string> Scripts = new List<string>();
        /// <summary>Langkah yang gagal di tengah jalan, sekali.</summary>
        public SetupStep? Crash;
        public AppConfig Config;
        public QemuService Qemu;
        public CliInstaller Cli;

        public FakeLaptop(string dir, RegistryKey registry)
        {
            Dir = dir;
            this.registry = registry;
            Source = Path.Combine(dir, "aplikasi", "qemu");
            Image = Path.Combine(dir, "ubuntu.img");
            Directory.CreateDirectory(Path.Combine(Source, "share"));
            foreach (var f in new[] { "qemu-system-x86_64.exe", "qemu-img.exe", "a.dll", @"share\bios.bin" })
                File.WriteAllText(Path.Combine(Source, f), "isi " + f);
            File.WriteAllText(Image, "UBUNTU");
        }

        void Fail(SetupStep step)
        {
            if (Crash != step)
                return;
            Crash = null;
            throw new IOException("listrik mati");
        }

        public SetupService Open()
        {
            Config = AppConfig.Load(Path.Combine(Dir, "data", "config.json"));
            Config.QemuDir = Path.Combine(Dir, "vm uji");
            Qemu = new QemuService(Config, null);
            Cli = new CliInstaller(Path.Combine(Dir, "bin"), registry, () => new MemoryStream(new byte[] { 1 }));
            return new SetupService(Config, new SshClient(Config), Qemu, Cli, Source)
            {
                CheckLaptop = _ => { Checks++; Fail(SetupStep.Check); return Task.FromResult(new List<CheckResult> { new CheckResult("RAM", false, false, "RAM kecil.") }); },
                Download = (_, _) => { Downloads++; Fail(SetupStep.Download); return Task.FromResult(Image); },
                Resize = (path, _) => { File.AppendAllText(path, "+"); Fail(SetupStep.Disk); File.AppendAllText(path, "BESAR"); return Task.CompletedTask; },
                WindowsProxy = () => { Fail(SetupStep.Identity); return null; },
                Certificates = () => new string[0],
                StartVm = (_, _, first) =>
                {
                    if (!Running)
                    {
                        first.Prepare();
                        if (!File.Exists(Qemu.SeedIso) || !Qemu.QemuArgs().Contains("penyiapan.iso") || !File.Exists(Qemu.QemuExe))
                            throw new Exception("VM dinyalakan sebelum siap");
                        Launches++;
                        Running = true;
                        File.AppendAllText(Qemu.Disk, "|data VM");
                    }
                    Fail(SetupStep.Boot);
                    return Task.CompletedTask;
                },
                InVm = (script, _, _, _, _) =>
                {
                    Scripts.Add(script);
                    if (script.Contains(SeedIso.Script))
                    {
                        Fail(SetupStep.Install);
                        DockerReady = true;
                    }
                    else
                    {
                        Fail(SetupStep.Verify);
                        if (!DockerReady)
                            throw new Exception("Docker belum ada");
                    }
                    return Task.CompletedTask;
                }
            };
        }
    }

    static void CompanyRoots()
    {
        X509Certificate2 make(string name, bool ca, int from, int to)
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var r = new CertificateRequest(name, key, HashAlgorithmName.SHA256);
            r.CertificateExtensions.Add(new X509BasicConstraintsExtension(ca, false, 0, true));
            return r.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(from), DateTimeOffset.UtcNow.AddDays(to));
        }
        X509Certificate2 kantor = make("CN=Kantor", true, -9, 9), umum = make("CN=Umum", true, -9, 9);
        var got = SetupService.CompanyCertificates(new[] { kantor, umum, kantor, make("CN=localhost", false, -9, 9), make("CN=Lama", true, -9, -1), make("CN=Microsoft Root", true, -9, 9) }, new[] { umum });
        Ok(got.SequenceEqual(new[] { kantor.ExportCertificatePem() }), "hanya sertifikat perusahaan yang masih berlaku yang dibawa ke VM");
    }

    static async Task SetupRuns(string dir)
    {
        CompanyRoots();
        const string name = @"Software\VMControl-tes-siap";
        Registry.CurrentUser.DeleteSubKeyTree(name, false);
        using var root = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            int n = 0;
            Func<FakeLaptop> fresh = () => new FakeLaptop(Path.Combine(dir, (++n).ToString()), root.CreateSubKey(n.ToString()));
            Func<FakeLaptop, bool> done = x => !SetupService.Needed(x.Config) && x.Cli.Enabled && x.DockerReady && File.ReadAllText(x.Qemu.Disk) == "UBUNTU+BESAR" + string.Concat(Enumerable.Repeat("|data VM", x.Launches))
                && File.ReadAllText(Path.Combine(x.Config.QemuDir, "qemu", "share", "bios.bin")) == @"isi share\bios.bin"
                // Windows kadang meninggalkan salinan sebentar (PENYIAPAN.ISO.TMP.tmp) saat file dihapus. Sisa yang menetap tetap dianggap gagal.
                && SpinWait.SpinUntil(() => Directory.GetFiles(Path.Combine(x.Config.QemuDir, "vm")).Length == 3, 15000);

            var a = fresh();
            var s = a.Open();
            Ok(SetupService.Needed(a.Config), "laptop kosong perlu disiapkan");
            var steps = new Steps();
            await s.Run(steps, default);
            Ok(done(a), "penyiapan selesai: disk, kunci, dan perintah docker ada, tanpa file sementara");
            Ok(steps.All.Select(x => x.Step).Distinct().SequenceEqual(Enum.GetValues<SetupStep>()) && steps.All.Any(x => x.Text.Contains("RAM kecil")), "semua langkah dilaporkan berurutan, termasuk peringatan");
            var saved = AppConfig.Load(a.Config.FilePath);
            Ok(!saved.Extras && !saved.DockerTunnel && saved.Cpus == Math.Min(4, Environment.ProcessorCount) && saved.MemoryMb >= 2048, "setelan VM baru tersimpan: " + saved.Cpus + " CPU, " + saved.MemoryMb + " MB");

            var before = File.ReadAllBytes(a.Qemu.Disk);
            Exception refused = null;
            try
            { await a.Open().Run(new Steps(), default); }
            catch (Exception e) { refused = e; }
            Ok(refused != null && File.ReadAllBytes(a.Qemu.Disk).SequenceEqual(before) && a.Launches == 1, "VM yang sudah ada ditolak dan tidak tersentuh: " + refused?.Message);

            foreach (var step in Enum.GetValues<SetupStep>())
            {
                var x = fresh();
                using (var stop = new CancellationTokenSource())
                {
                    Exception e = null;
                    try
                    { await x.Open().Run(new Steps { On = at => { if (at == step) stop.Cancel(); } }, stop.Token); }
                    catch (Exception y) { e = y; }
                    Ok(e is OperationCanceledException && SetupService.Needed(x.Config), "dihentikan di langkah " + step + ": masih perlu disiapkan (" + e?.GetType().Name + ")");
                }
                await x.Open().Run(new Steps(), default);
                Ok(done(x) && x.Launches == 1, "dilanjutkan setelah dihentikan di " + step);

                if (step == SetupStep.Command)
                    continue;
                // Gagal di tengah langkah, dan VM ikut mati (misalnya laptop dimatikan paksa).
                x = fresh();
                x.Crash = step;
                Exception f = null;
                try
                { await x.Open().Run(new Steps(), default); }
                catch (Exception y) { f = y; }
                var iso = File.Exists(x.Qemu.SeedIso) ? File.ReadAllBytes(x.Qemu.SeedIso) : null;
                bool booted = x.Running;
                x.Running = false;
                await x.Open().Run(new Steps(), default);
                Ok(f != null && done(x) && x.Launches == (booted ? 2 : 1), "gagal di tengah " + step + " dan VM mati: selesai setelah diulang (" + f?.Message + "), isi folder: " + string.Join(", ", Directory.GetFiles(Path.Combine(x.Config.QemuDir, "vm")).Select(Path.GetFileName)));
                if (booted)
                    Ok(iso != null && x.Downloads == 1 && x.Checks == 1, "yang sudah selesai tidak diulang setelah " + step);
            }

            var b = fresh();
            s = b.Open();
            s.CheckLaptop = _ => Task.FromResult(new List<CheckResult> { new CheckResult("Disk", false, true, "Disk penuh."), new CheckResult("RAM", false, false, "RAM kecil.") });
            refused = null;
            try
            { await s.Run(new Steps(), default); }
            catch (Exception e) { refused = e; }
            Ok(refused != null && refused.Message.Contains("Disk penuh.") && b.Downloads == 0, "syarat yang tidak terpenuhi menghentikan penyiapan");

            foreach (var (code, expected) in new[] { (255, "VM berhenti di tengah pemasangan Docker"), (1, "Docker belum terpasang di VM") })
            {
                var y = fresh();
                s = y.Open();
                s.InVm = (_, _, _, _, _) => throw new ExitCodeException(code, "apa saja");
                refused = null;
                try
                { await s.Run(new Steps(), default); }
                catch (Exception e) { refused = e; }
                Ok(refused != null && refused.Message.StartsWith(expected), "kode keluar " + code + " dikenali dari angkanya, bukan kalimatnya: " + refused?.Message);
            }

            // Nomor instans baru membuat cloud-init mengulang booting pertama yang mati di tengah jalan.
            var c = fresh();
            c.Crash = SetupStep.Boot;
            try
            { await c.Open().Run(new Steps(), default); }
            catch (IOException) { }
            Func<string> id = () => ReadSeed(c.Qemu.SeedIso).Meta.GetProperty("instance-id").GetString();
            var first = File.Exists(c.Qemu.SeedIso) ? id() : null;
            c.Running = false;
            c.Crash = SetupStep.Install;
            try
            { await c.Open().Run(new Steps(), default); }
            catch (Exception x) when (x.InnerException is IOException) { }
            Ok(first != null && id() != first, "booting pertama yang terputus diulang dengan identitas baru");

            Ok(SetupService.Memory(32000) == 12288 && SetupService.Memory(16000) == 7680 && SetupService.Memory(3000) == 2048, "RAM VM paling banyak setengah RAM laptop dan 12 GB");
            var mine = AppConfig.Load(AppConfig.DefaultPath());
            Ok(!File.Exists(new QemuService(mine, null).Disk) || !SetupService.Needed(mine), "VM yang sudah terpasang di laptop ini tidak disiapkan ulang");
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(name, false); }
    }
}
