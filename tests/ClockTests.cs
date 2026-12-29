using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using VmControl;

static partial class Tests
{
    /// <summary>Jam Windows dan jam VM, di memori.</summary>
    sealed class FakeClock
    {
        public DateTime Windows = new DateTime(2026, 12, 27, 2, 0, 0, DateTimeKind.Utc), Vm;
        public double Up = 1000;
        public int Reads, Sets;
        public bool Down, NoSudo;
        /// <summary>Lama perintah sampai ke VM.</summary>
        public double Delay;
        public readonly List<string> Logged = new List<string>();
        public readonly VmClock Clock;

        public FakeClock()
        {
            Vm = Windows;
            Clock = new VmClock(Run, Logged.Add, () => Windows);
        }

        public double Behind => Math.Round((Windows - Vm).TotalSeconds, 3);

        public void Pass(double seconds)
        {
            Windows = Windows.AddSeconds(seconds);
            Vm = Vm.AddSeconds(seconds);
            Up += seconds;
        }

        public void Sleep(double seconds) => Windows = Windows.AddSeconds(seconds);

        Task<CmdResult> Run(string script, bool root)
        {
            Pass(Delay);
            if (Down)
                return Task.FromResult(new CmdResult { Code = 255, Err = "Connection refused" });
            var set = Regex.Match(script, @"date -s @([\d.]+)");
            if (set.Success)
            {
                Sets++;
                if (NoSudo || !root)
                    return Task.FromResult(new CmdResult { Code = 1, Err = "sudo: a password is required" });
                Vm = DateTime.UnixEpoch.AddSeconds(double.Parse(set.Groups[1].Value, CultureInfo.InvariantCulture));
            }
            else
                Reads++;
            var ms = (long)(Vm - DateTime.UnixEpoch).TotalMilliseconds;
            return Task.FromResult(new CmdResult { Out = ms + "\n" + Up.ToString("0.00", CultureInfo.InvariantCulture) + "\n" });
        }
    }

    [DllImport("ntdll.dll")] static extern int NtSuspendProcess(IntPtr process);
    [DllImport("ntdll.dll")] static extern int NtResumeProcess(IntPtr process);

    /// <summary>QEMU dibekukan, seperti yang dilakukan Windows saat laptop tidur. VM uji ini tanpa internet, jadi NTP tidak ikut membetulkan.</summary>
    static async Task ClockLive(SshClient ssh, Process qemu)
    {
        var logged = new List<string>();
        var clock = new VmClock((script, root) => ssh.Run(script, 15, root), m => { logged.Add(m); Console.WriteLine("      " + m); });
        Func<Task<double>> behind = async () =>
        {
            await ssh.Run("true"); // lama login tidak ikut terukur
            var t = DateTime.UtcNow;
            return (t - DateTime.UnixEpoch).TotalSeconds - long.Parse((await ssh.Run("date +%s%3N")).Out.Trim()) / 1000.0;
        };
        await clock.Ready();
        double before = await behind();
        Ok(Math.Abs(before) < 2, "jam VM cocok sebelum tidur: " + before.ToString("0.00") + " dtk");
        logged.Clear();
        NtSuspendProcess(qemu.Handle);
        await Task.Delay(60000);
        NtResumeProcess(qemu.Handle);
        double asleep = await behind();
        // Dengan WHPX, jam VM mengikuti jam Windows walaupun QEMU dibekukan.
        bool fast = Acceleration.Available();
        Ok(fast ? Math.Abs(asleep) < 2 : asleep > 5, "setelah dibekukan 60 detik jam VM tertinggal " + asleep.ToString("0.00") + " dtk" + (fast ? " (WHPX)" : ""));
        for (int i = 0; i < (fast ? 1 : 5) && logged.Count == 0; i++)
            await clock.Ready();
        double after = await behind();
        Ok(Math.Abs(after) < 2 && logged.Count == (fast ? 0 : 1), "jam VM cocok setelahnya, selisihnya " + after.ToString("0.00") + " dtk");
        await ssh.Run("date -s '-5 hours'", 15, true);
        var fresh = new VmClock((script, root) => ssh.Run(script, 15, root), Console.WriteLine);
        await fresh.Ready();
        Ok(Math.Abs(await behind()) < 2, "tertinggal 5 jam saat aplikasi baru dibuka: dibetulkan");
        await ssh.Run("date -s '+1 hour'", 15, true);
        await new VmClock((script, root) => ssh.Run(script, 15, root), Console.WriteLine).Ready();
        Ok(await behind() < -3500, "jam VM yang lebih maju tidak dimundurkan");
    }

    static async Task ClockSuite()
    {
        var c = new FakeClock();
        await c.Clock.Ready();
        await c.Clock.Ready();
        Ok(c.Reads == 1 && c.Sets == 0 && c.Logged.Count == 0, "jam: baru saja dicek, tidak dicek lagi");
        c.Sleep(19151);
        await c.Clock.Ready();
        Ok(c.Behind == 0 && c.Sets == 1 && c.Logged.Single().Contains("5:19:11"), "jam: laptop bangun, jam VM dimajukan: " + string.Join(" | ", c.Logged));
        c.Pass(11);
        await c.Clock.Ready();
        Ok(c.Sets == 1, "jam: sesudahnya tidak diubah lagi");

        c = new FakeClock();
        c.Sleep(600);
        await c.Clock.Ready();
        Ok(c.Behind == 0, "jam: tertinggal sejak sebelum aplikasi dibuka, tetap dibetulkan");

        c = new FakeClock();
        c.Sleep(1.5);
        await c.Clock.Ready();
        Ok(c.Sets == 0, "jam: selisih kecil dibiarkan");
        c.Pass(11);
        c.Sleep(1.5);
        await c.Clock.Ready();
        c.Pass(11);
        c.Sleep(1.5);
        await c.Clock.Ready();
        Ok(c.Behind == 0 && c.Sets == 1, "jam: selisih kecil yang menumpuk akhirnya dibetulkan");

        c = new FakeClock();
        c.Vm = c.Vm.AddSeconds(300);
        await c.Clock.Ready();
        Ok(c.Sets == 0 && c.Behind == -300, "jam: VM yang lebih maju tidak pernah dimundurkan");

        // Jam Windows terlalu maju, lalu NTP di VM mengembalikan jam VM ke waktu yang benar.
        c = new FakeClock();
        await c.Clock.Ready();
        for (int i = 0; i < 5; i++)
        {
            c.Pass(11);
            c.Vm = c.Windows.AddSeconds(-60);
            await c.Clock.Ready();
        }
        Ok(c.Sets == 0, "jam: jam Windows yang salah tidak berebut dengan NTP");
        c.Sleep(500);
        await c.Clock.Ready();
        Ok(c.Sets == 1 && c.Behind == 0, "jam: setelah laptop tidur tetap dibetulkan");

        c = new FakeClock();
        await c.Clock.Ready();
        c.Sleep(500);
        c.Down = true;
        await c.Clock.Ready();
        Ok(c.Sets == 0 && c.Logged.Count == 0, "jam: VM belum menjawab, sinkron tidak digagalkan");
        c.Down = false;
        await c.Clock.Ready();
        Ok(c.Behind == 0, "jam: dicoba lagi begitu VM menjawab");

        c = new FakeClock { NoSudo = true };
        c.Sleep(500);
        await c.Clock.Ready();
        c.Pass(11);
        await c.Clock.Ready();
        Ok(c.Logged.Count == 1 && c.Logged[0].Contains("password is required"), "jam: gagal dibetulkan, alasannya dicatat sekali: " + string.Join(" | ", c.Logged));
        await c.Clock.Ready();
        Ok(c.Sets == 2, "jam: yang ditolak VM tidak dicoba terus-menerus");
        c.NoSudo = false;
        c.Pass(11);
        await c.Clock.Ready();
        Ok(c.Behind == 0, "jam: dibetulkan setelah penyebabnya hilang");

        c = new FakeClock();
        await c.Clock.Ready();
        c.Sleep(500);
        c.Delay = 4;
        await c.Clock.Ready();
        c.Delay = 0;
        c.Pass(11);
        await c.Clock.Ready();
        Ok(c.Behind == 0, "jam: perintah yang terlambat sampai dibetulkan pada pengecekan berikutnya");

        c = new FakeClock();
        await c.Clock.Ready();
        c.Sleep(500);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => c.Clock.Ready()));
        Ok(c.Sets == 1 && c.Reads == 2, "jam: beberapa proyek sekaligus cukup satu kali cek");

        var order = new List<string>();
        var vm = new FakeVm { Before = order.Add };
        var dir = Directory.CreateTempSubdirectory("vmc-jam-").FullName;
        try
        {
            using var sync = new SyncService(new SshClient(new AppConfig { FilePath = Path.Combine(dir, "config.json") }), _ => { })
            {
                Files = _ => vm,
                Ready = () => { order.Add("jam"); return Task.CompletedTask; }
            };
            var p = new ProjectConfig { Name = "Jam", WindowsDir = Directory.CreateDirectory(Path.Combine(dir, "p")).FullName, VmDir = "/home/dev/jam", TwoWay = true };
            await sync.Full(p, false);
            Ok(order.FirstOrDefault() == "jam" && order.Contains("list"), "jam: dicek sebelum sinkron: " + string.Join(",", order));
            order.Clear();
            await sync.Flush(p);
            Ok(order.FirstOrDefault() == "jam" && order.Contains("list"), "jam: dicek sebelum perintah docker");
            order.Clear();
            await sync.Pump(p);
            Ok(order.FirstOrDefault() == "jam" && order.Contains("list"), "jam: dicek sebelum mengirim perubahan");
        }
        finally { Directory.Delete(dir, true); }
    }
}
