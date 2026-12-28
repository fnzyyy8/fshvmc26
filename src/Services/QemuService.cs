using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <param name="Limit">Booting pertama lebih lama daripada biasanya.</param>
/// <param name="Prepare">Dipanggil tiap kali QEMU akan dijalankan.</param>
public record FirstBoot(TimeSpan Limit, Action Prepare);

/// <summary>Menyalakan, mematikan, dan menyimpan snapshot VM QEMU.</summary>
public class QemuService
{
    readonly AppConfig Cfg;
    readonly SshClient ssh;
    public QemuService(AppConfig cfg, SshClient ssh)
    {
        Cfg = cfg;
        this.ssh = ssh;
        Running = () => IsRunning;
        Knock = () => ssh.Run("echo READY", 25);
        Kill = ForceStop;
        InVm = script => ssh.Run(script, 120, true);
        // ShellExecute: VM tidak mewarisi pipa aplikasi ini dan tetap hidup saat aplikasi ditutup.
        Launch = args => Process.Start(StartInfo(args))?.Dispose();
    }

    /// <summary>Folder kerjanya folder QEMU. Folder aplikasi akan terkunci selama VM menyala, sehingga installer versi baru ditolak Windows.</summary>
    internal ProcessStartInfo StartInfo(string args) =>
        new ProcessStartInfo(QemuExe, args) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = Cfg.QemuDir };

    // Diganti oleh tes.
    internal Func<bool> CanAccelerate = Acceleration.Available;
    internal Func<bool> Running;
    internal Func<Task<CmdResult>> Knock;
    internal Func<Task> Kill;
    internal Action<string> Launch;
    internal Func<string, Task<CmdResult>> InVm;
    internal TimeSpan Settle = TimeSpan.FromSeconds(3), Pause = TimeSpan.FromSeconds(2);

    public string QemuExe => Path.Combine(Cfg.QemuDir, "qemu", "qemu-system-x86_64.exe");
    public string QemuImg => Path.Combine(Cfg.QemuDir, "qemu", "qemu-img.exe");
    public string Disk => Path.Combine(Cfg.QemuDir, "vm", "ubuntu.qcow2");
    /// <summary>Ada sejak sebelum disk dibuat sampai penyiapan selesai, supaya penyiapan yang terputus bisa dikenali.</summary>
    public string SetupMarker => Path.Combine(Cfg.QemuDir, "vm", "penyiapan.belum-selesai");
    public string SeedIso => Path.Combine(Cfg.QemuDir, "vm", "penyiapan.iso");
    public string ConsoleLog => Path.Combine(Cfg.QemuDir, "vm", "console.log");
    /// <summary>Ada jika VM pernah gagal dengan akselerasi. Isinya versi VM Control, supaya dicoba lagi setelah aplikasinya diperbarui.</summary>
    public string EmulationMarker => Path.Combine(Cfg.QemuDir, "vm", "tanpa-akselerasi");

    public Process FindProcess()
    {
        foreach (var p in Process.GetProcessesByName("qemu-system-x86_64"))
        {
            try
            {
                if (string.Equals(p.MainModule.FileName, QemuExe, StringComparison.OrdinalIgnoreCase))
                    return p;
            }
            catch (Win32Exception) { }
            catch (InvalidOperationException) { }
            p.Dispose();
        }
        return null;
    }

    public bool IsRunning { get { using (var p = FindProcess()) return p != null; } }

    public string QemuArgs(bool fast = false)
    {
        var fwd = new List<string> { Cfg.SshPort + "-:22" };
        if (Cfg.Extras)
            fwd.AddRange(new[] { "9443-:9443", "3390-:3389" });
        Func<string, string> file = path => "file=" + path.Replace(",", ",,"); // koma memisahkan pilihan QEMU
        return "-name ubuntu-vm -accel " + (fast ? "whpx" : "\"tcg,thread=multi,tb-size=1024\"") + " -cpu max -smp " + Cfg.Cpus + " -m " + Cfg.MemoryMb +
            " -drive \"" + file(Disk) + ",if=virtio,cache=writeback,discard=unmap\"" +
            " -netdev \"user,id=n0," + string.Join(",", fwd.Select(f => "hostfwd=tcp:127.0.0.1:" + f)) + "\"" +
            " -device virtio-net-pci,netdev=n0 -display none -serial \"file:" + ConsoleLog.Replace(",", ",,") + "\"" +
            (File.Exists(SetupMarker) && File.Exists(SeedIso) ? " -drive \"" + file(SeedIso) + ",media=cdrom,readonly=on\"" : "");
    }

    public string ReadConsole(int maxBytes)
    {
        if (!File.Exists(ConsoleLog))
            return "";
        using (var f = new FileStream(ConsoleLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (f.Length > maxBytes)
                f.Seek(-maxBytes, SeekOrigin.End);
            using (var r = new StreamReader(f, Encoding.UTF8))
                return Regex.Replace(Regex.Replace(r.ReadToEnd().Replace("\0", ""), "\r+\n?", "\n"), @"\x1b\[[0-9;?]*[a-zA-Z]", "");
        }
    }

    /// <summary>QEMU memegang file ini selama VM menyala. Yang tertinggal dihapus saat VM dinyalakan lagi.</summary>
    public void RemoveSeed()
    {
        try
        {
            if (!File.Exists(SetupMarker))
                File.Delete(SeedIso);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    static string Version => typeof(QemuService).Assembly.GetName().Version.ToString();

    bool AvoidsAcceleration()
    {
        try { return File.Exists(EmulationMarker) && File.ReadAllText(EmulationMarker) == Version; }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    void AvoidAcceleration()
    {
        try { File.WriteAllText(EmulationMarker, Version); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }

    public static bool HasPanic(string log) => log.Contains("Kernel panic - not syncing");

    public async Task Start(Action<string> log, CancellationToken ct = default(CancellationToken), FirstBoot first = null)
    {
        var patience = first?.Limit ?? TimeSpan.FromMinutes(5);
        bool fast = CanAccelerate() && !AvoidsAcceleration(), launched = false;
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            if (!Running())
            {
                if (!File.Exists(QemuExe))
                    throw new FileNotFoundException(T.QemuMissing(QemuExe));
                if (!File.Exists(Disk))
                    throw new FileNotFoundException(T.DiskMissing(Disk));
                if (first == null && Directory.Exists(Path.GetDirectoryName(SeedIso)))
                    RemoveSeed();
                await GrowDisk(log);
                first?.Prepare();
                log(T.StartingVm(attempt));
                if (fast)
                    log(T.Accelerating);
                Launch(QemuArgs(fast));
                launched = true;
                await Task.Delay(Settle);
            }
            var limit = DateTime.UtcNow + patience;
            bool panic = false, died = false;
            while (DateTime.UtcNow < limit)
            {
                if (ct.IsCancellationRequested)
                {
                    log(T.StoppedWaiting);
                    return;
                }
                if (!Running())
                {
                    if (!fast || !launched)
                        throw new Exception(T.QemuExited);
                    died = true;
                    break;
                }
                // QEMU selalu menerima koneksi walau Ubuntu belum siap, jadi hanya login SSH yang membuktikan VM hidup.
                var r = await Knock();
                if (r.Out.Contains("READY"))
                {
                    await FillDisk(log);
                    log(T.VmReady);
                    return;
                }
                // Pada booting pertama, SSH bisa menjawab sebelum akunnya dibuat.
                if (first == null && r.LoginRefused || r.KeyChanged)
                    throw new Exception(r.Message);
                if (HasPanic(ReadConsole(200000)))
                {
                    panic = true;
                    break;
                }
                await Task.Delay(Pause);
            }
            if (fast && launched && !died)
                AvoidAcceleration();
            // VM yang diam tidak dimatikan paksa: database di dalamnya bisa sedang berjalan.
            if (!panic && !died)
                throw new Exception(T.SshSilent((int)patience.TotalMinutes));
            if (panic)
            {
                log(T.PanicRetry);
                await Kill();
            }
            if (fast && launched)
            {
                log(T.AccelerationFailed);
                fast = false;
                attempt--; // emulasi tetap mendapat tiga percobaan
            }
        }
        throw new Exception(T.PanicAgain);
    }

    /// <summary>true jika VM sudah mati; false jika masih menyala setelah batas waktu.</summary>
    public async Task<bool> Stop(Action<string> log)
    {
        using (var p = FindProcess())
        {
            if (p == null)
                return true;
            log(T.PoweringOff);
            await ssh.Run("poweroff", 30, true);
            return await Task.Run(() => p.WaitForExit(120000));
        }
    }

    public async Task ForceStop()
    {
        using (var p = FindProcess())
        {
            if (p == null)
                return;
            ProcessRunner.TryKill(p);
            if (!await Task.Run(() => p.WaitForExit(15000)))
                throw new Exception(T.QemuStuck);
        }
    }

    // ---------- ukuran disk ----------

    /// <summary>Ukuran disk VM dalam GB, atau 0 jika tidak terbaca. Dibaca langsung dari kepala file qcow2, juga selama VM menyala.</summary>
    public int DiskGb()
    {
        try
        {
            using var f = new FileStream(Disk, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var head = new byte[32];
            return f.ReadAtLeast(head, 32, false) == 32 && BinaryPrimitives.ReadUInt32BigEndian(head) == 0x514649fb // "QFI\xfb"
                ? (int)(BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(24)) >> 30) : 0;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return 0; }
    }

    /// <summary>File di Windows hanya sebesar isinya, jadi menambah ukuran tidak langsung memakan tempat. Kegagalannya tidak menghalangi VM menyala.</summary>
    async Task GrowDisk(Action<string> log)
    {
        int now = DiskGb();
        if (now == 0 || Cfg.DiskGb <= now)
            return;
        var r = await ProcessRunner.Exec(QemuImg, "resize -q -f qcow2 \"" + Disk + "\" " + Cfg.DiskGb + "G", 120000, null, CancellationToken.None);
        log(r.Ok ? T.DiskGrown(now, Cfg.DiskGb) : T.DiskNotGrown(r.Message));
    }

    /// <summary>Partisi dan sistem file Ubuntu mengikuti ukuran disknya. Aman diulang. growpart butuh tempat sementara, juga saat disknya penuh.</summary>
    const string UseWholeDisk = """
        src=$(findmnt -no SOURCE /) && part=$(cat /sys/class/block/${src##*/}/partition) && disk=/dev/$(lsblk -no PKNAME "$src") || exit 1
        TMPDIR=/dev/shm growpart "$disk" "$part" >/dev/null; [ $? -le 1 ] && resize2fs "$src" 2>&1
        """;

    async Task FillDisk(Action<string> log)
    {
        if (Cfg.DiskGb == 0)
            return;
        var r = await InVm(UseWholeDisk);
        if (!r.Ok)
            log(T.DiskNotGrown(r.Message));
    }

    // ---------- snapshot ----------

    public async Task<List<string>> Snapshots()
    {
        var r = await ProcessRunner.Exec(QemuImg, "snapshot -U -l \"" + Disk + "\"", 30000, null, CancellationToken.None);
        if (!r.Ok)
            throw new Exception(r.Message);
        return ParseSnapshots(r.Out);
    }

    public static List<string> ParseSnapshots(string text)
    {
        return text.Split('\n').Select(l => Regex.Match(l, @"^\s*\d+\s+(\S+)\s")).Where(m => m.Success)
            .Select(m => m.Groups[1].Value).ToList();
    }

    public async Task Snapshot(string flag, string name)
    {
        if (IsRunning)
            throw new Exception(T.StopVmForSnapshot);
        if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9_-]{0,60}\z"))
            throw new Exception(T.SnapshotNameRule);
        var r = await ProcessRunner.Exec(QemuImg, "snapshot " + flag + " " + name + " \"" + Disk + "\"", 600000, null, CancellationToken.None);
        if (!r.Ok)
            throw new ExplainedException(T.SnapshotBroken, r.Message);
    }
}
