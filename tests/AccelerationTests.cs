using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Memilih antara akselerasi Windows (WHPX) dan emulasi. QEMU dan SSH-nya tiruan.</summary>
static partial class Tests
{
    /// <param name="play">Yang terjadi setelah QEMU dijalankan dengan argumen itu: "siap", "mati", "panic", atau "diam".</param>
    static async Task<(List<string> Args, string Error, List<string> Log)> Boot(QemuService qemu, Func<string, string> play)
    {
        string now = null;
        var args = new List<string>();
        var log = new List<string>();
        qemu.Settle = qemu.Pause = TimeSpan.FromMilliseconds(5);
        qemu.Running = () => now != null && now != "mati";
        qemu.Launch = a =>
        {
            args.Add(a);
            now = play(a);
            File.WriteAllText(qemu.ConsoleLog, now == "panic" ? "Kernel panic - not syncing" : "Linux version 6.8");
        };
        qemu.Knock = () => Task.FromResult(new CmdResult { Out = now == "siap" ? "READY" : "" });
        qemu.Kill = () => { now = null; return Task.CompletedTask; };
        string error = null;
        try { await qemu.Start(log.Add, default, new FirstBoot(TimeSpan.FromMilliseconds(300), () => { })); }
        catch (Exception e) { error = e.Message; }
        return (args, error, log);
    }

    static async Task AccelerationSuite()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vmc-mesin-" + Guid.NewGuid().ToString("N"));
        try
        {
            foreach (var d in new[] { "vm", "qemu" })
                Directory.CreateDirectory(Path.Combine(dir, d));
            Func<bool, QemuService> make = can =>
            {
                var q = new QemuService(new AppConfig { QemuDir = dir }, null) { CanAccelerate = () => can };
                File.WriteAllText(q.QemuExe, "");
                File.WriteAllText(q.Disk, "");
                File.Delete(q.EmulationMarker);
                return q;
            };
            Ok(make(true).StartInfo("").WorkingDirectory == dir, "VM tidak mengunci folder aplikasi, jadi versi baru bisa dipasang saat VM menyala");
            Func<string, bool> fast = a => a.Contains("-accel whpx");
            Func<List<string>, string> kinds = l => string.Join(" ", l.Select(a => fast(a) ? "whpx" : a.Contains("-accel \"tcg,") ? "tcg" : "?"));

            var q = make(true);
            Ok(q.QemuArgs(true).Replace("-accel whpx", "-accel \"tcg,thread=multi,tb-size=1024\"") == q.QemuArgs(), "akselerasi hanya mengganti mesinnya; disk, port, CPU, dan RAM tetap");

            var r = await Boot(q, _ => "siap");
            Ok(kinds(r.Args) == "whpx" && r.Error == null && !File.Exists(q.EmulationMarker), "WHPX tersedia: dipakai");

            r = await Boot(make(false), _ => "siap");
            Ok(kinds(r.Args) == "tcg" && r.Error == null, "WHPX tidak ada: langsung memakai emulasi");

            q = make(true);
            r = await Boot(q, a => fast(a) ? "mati" : "siap");
            Ok(kinds(r.Args) == "whpx tcg" && r.Error == null && r.Log.Contains(VmControl.T.AccelerationFailed), "QEMU mati dengan WHPX: dilanjutkan dengan emulasi, dan alasannya dicatat");
            Ok(!File.Exists(q.EmulationMarker), "QEMU yang mati bisa karena hal lain, jadi WHPX tetap dicoba lain kali");

            q = make(true);
            r = await Boot(q, a => fast(a) ? "panic" : "siap");
            Ok(kinds(r.Args) == "whpx tcg" && r.Error == null, "kernel panic dengan WHPX: dilanjutkan dengan emulasi");
            r = await Boot(q, _ => "siap");
            Ok(kinds(r.Args) == "tcg", "setelah kernel panic, berikutnya langsung emulasi");
            File.WriteAllText(q.EmulationMarker, "versi lain");
            r = await Boot(q, _ => "siap");
            Ok(kinds(r.Args) == "whpx", "setelah VM Control diperbarui, WHPX dicoba lagi");

            q = make(true);
            r = await Boot(q, _ => "diam");
            Ok(kinds(r.Args) == "whpx" && r.Error != null && q.Running(), "VM yang diam tidak dimatikan paksa, karena database bisa sedang berjalan");
            await q.Kill();
            r = await Boot(q, _ => "siap");
            Ok(kinds(r.Args) == "tcg", "setelah VM diam, berikutnya memakai emulasi");

            r = await Boot(make(true), _ => "mati");
            Ok(kinds(r.Args) == "whpx tcg" && r.Error == VmControl.T.QemuExited, "emulasi juga mati: kesalahannya ditampilkan, tidak berulang terus");

            r = await Boot(make(true), _ => "panic");
            Ok(kinds(r.Args) == "whpx tcg tcg tcg" && r.Error == VmControl.T.PanicAgain, "emulasi tetap mendapat tiga percobaan");

            Ok(new LeftoverData(new AppConfig { QemuDir = dir, FilePath = Path.Combine(dir, "config.json") }).Existing().Contains(q.EmulationMarker) == File.Exists(q.EmulationMarker) && File.Exists(q.EmulationMarker), "penandanya ikut terhapus saat semua data dihapus");
        }
        finally { Directory.Delete(dir, true); }
    }
}
