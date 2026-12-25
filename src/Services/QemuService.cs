using System;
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
    }

    public string QemuExe => Path.Combine(Cfg.QemuDir, "qemu", "qemu-system-x86_64.exe");
    public string QemuImg => Path.Combine(Cfg.QemuDir, "qemu", "qemu-img.exe");
    public string Disk => Path.Combine(Cfg.QemuDir, "vm", "ubuntu.qcow2");
    /// <summary>Ada sejak sebelum disk dibuat sampai penyiapan selesai, supaya penyiapan yang terputus bisa dikenali.</summary>
    public string SetupMarker => Path.Combine(Cfg.QemuDir, "vm", "penyiapan.belum-selesai");
    public string SeedIso => Path.Combine(Cfg.QemuDir, "vm", "penyiapan.iso");
    public string ConsoleLog => Path.Combine(Cfg.QemuDir, "vm", "console.log");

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

    public string QemuArgs()
    {
        var fwd = new List<string> { Cfg.SshPort + "-:22" };
        if (Cfg.Extras)
            fwd.AddRange(new[] { "9443-:9443", "3390-:3389" });
        Func<string, string> file = path => "file=" + path.Replace(",", ",,"); // koma memisahkan pilihan QEMU
        return "-name ubuntu-vm -accel \"tcg,thread=multi,tb-size=1024\" -cpu max -smp " + Cfg.Cpus + " -m " + Cfg.MemoryMb +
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

    public static bool HasPanic(string log) => log.Contains("Kernel panic - not syncing");

    public async Task Start(Action<string> log, CancellationToken ct = default(CancellationToken), FirstBoot first = null)
    {
        var patience = first?.Limit ?? TimeSpan.FromMinutes(5);
        for (int attempt = 1; attempt <= 3; attempt++)
        {
            if (!IsRunning)
            {
                if (!File.Exists(QemuExe))
                    throw new FileNotFoundException("QEMU tidak ditemukan: " + QemuExe);
                if (!File.Exists(Disk))
                    throw new FileNotFoundException("Disk VM tidak ditemukan: " + Disk);
                if (first == null && Directory.Exists(Path.GetDirectoryName(SeedIso)))
                    RemoveSeed();
                first?.Prepare();
                log("Menyalakan VM (percobaan " + attempt + " dari 3)...");
                // ShellExecute: VM tidak mewarisi pipa aplikasi ini dan tetap hidup saat aplikasi ditutup.
                Process.Start(new ProcessStartInfo(QemuExe, QemuArgs()) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                await Task.Delay(3000);
            }
            var limit = DateTime.UtcNow + patience;
            bool panic = false;
            while (DateTime.UtcNow < limit)
            {
                if (ct.IsCancellationRequested)
                {
                    log("Berhenti menunggu. VM tetap menyala.");
                    return;
                }
                if (!IsRunning)
                    throw new Exception("QEMU berhenti sendiri. Port mungkin sudah dipakai program lain, atau RAM tidak cukup.");
                // QEMU selalu menerima koneksi walau Ubuntu belum siap, jadi hanya login SSH yang membuktikan VM hidup.
                var r = await ssh.Run("echo READY", 25);
                if (r.Out.Contains("READY"))
                {
                    log("VM siap.");
                    return;
                }
                // Pada booting pertama, SSH bisa menjawab sebelum akunnya dibuat.
                if (first == null && r.Err.Contains("Permission denied") || r.Err.Contains("HOST IDENTIFICATION"))
                    throw new Exception("SSH menolak koneksi: " + r.Message);
                if (HasPanic(ReadConsole(200000)))
                {
                    panic = true;
                    break;
                }
                await Task.Delay(2000);
            }
            if (!panic)
                throw new Exception("VM menyala, tetapi SSH belum merespons setelah " + (int)patience.TotalMinutes + " menit. Lihat log booting.");
            log("Kernel panic saat booting. VM dihentikan untuk dicoba lagi.");
            await ForceStop();
        }
        throw new Exception("VM tetap mengalami kernel panic setelah 3 percobaan. Lihat log booting.");
    }

    /// <summary>true jika VM sudah mati; false jika masih menyala setelah batas waktu.</summary>
    public async Task<bool> Stop(Action<string> log)
    {
        using (var p = FindProcess())
        {
            if (p == null)
                return true;
            log("Mematikan VM dengan rapi...");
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
                throw new Exception("Proses QEMU tidak bisa dihentikan.");
        }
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
            throw new Exception("Matikan VM dulu. Snapshot saat VM menyala bisa merusak disk.");
        if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9_-]{0,60}\z"))
            throw new Exception("Nama snapshot: diawali huruf, lalu huruf, angka, minus, atau garis bawah.");
        var r = await ProcessRunner.Exec(QemuImg, "snapshot " + flag + " " + name + " \"" + Disk + "\"", 600000, null, CancellationToken.None);
        if (!r.Ok)
            throw new Exception(r.Message);
    }
}
