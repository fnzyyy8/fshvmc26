using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

/// <summary>
/// Memajukan jam VM yang tertinggal setelah laptop tidur. Penghitung waktu buatan QEMU berputar tiap 43 detik,
/// jadi putaran yang terlewat selama tidur hilang dari jam VM. Ubuntu mencocokkannya sendiri lewat internet, tetapi jedanya bisa 34 menit.
/// </summary>
public class VmClock
{
    /// <summary>Selisih yang dibiarkan, dalam detik.</summary>
    const double Allowed = 2;
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(10);
    const string Read = "date +%s%3N; cut -d' ' -f1 /proc/uptime";

    /// <summary>Jam Windows saat perintah dikirim, serta jam dan lama hidup VM saat menjawab. Semuanya dalam detik.</summary>
    record Reading(double Windows, double Vm, double Up)
    {
        /// <summary>Paling sedikit sekian detik: perjalanan perintahnya membuat VM terlihat lebih maju, bukan lebih tertinggal.</summary>
        public double Behind => Windows - Vm;
    }

    readonly Func<string, bool, Task<CmdResult>> run;
    readonly Action<string> log;
    readonly Func<DateTime> now;
    readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
    /// <summary>Pembacaan terakhir saat jam VM cocok, atau sudah dicocokkan.</summary>
    Reading good;
    DateTime checkedAt;
    string lastProblem;

    /// <param name="run">Menjalankan skrip di VM; true berarti sebagai root.</param>
    public VmClock(Func<string, bool, Task<CmdResult>> run, Action<string> log, Func<DateTime> now = null)
    {
        this.run = run;
        this.log = log;
        this.now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>
    /// Setelah ini jam VM cocok, kecuali VM tidak menjawab. Tidak pernah melempar: jam yang belum cocok tidak boleh menggagalkan pekerjaan lain.
    /// Murah dipanggil berulang, karena VM hanya ditanya jika pengecekan terakhir sudah lebih dari 10 detik.
    /// </summary>
    public async Task Ready()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if ((now() - checkedAt).Duration() < Fresh)
                return;
            var seen = await Ask(Read, false).ConfigureAwait(false);
            if (seen == null)
                return;
            if (seen.Behind > Allowed && Stopped(seen))
            {
                checkedAt = now(); // juga jika ditolak VM: dicoba lagi pada pengecekan berikutnya
                var set = await Ask(null, true).ConfigureAwait(false);
                if (set == null || set.Behind > Allowed)
                    return;
                log(T.ClockFixed(Length(seen.Behind)));
                seen = set;
            }
            if (seen.Behind <= Allowed)
            {
                good = seen;
                lastProblem = null;
            }
            checkedAt = now();
        }
        catch (Exception e) { Problem(e.Message); }
        finally { gate.Release(); }
    }

    /// <summary>
    /// VM hidup lebih sebentar daripada waktu yang berlalu di Windows. Tanpa syarat ini, jam Windows yang salah
    /// akan terus berebut dengan NTP di VM. Pengecekan pertama dan VM yang baru dinyalakan ulang belum punya pembanding.
    /// </summary>
    bool Stopped(Reading seen) => good == null || seen.Up < good.Up || seen.Windows - good.Windows - (seen.Up - good.Up) > Allowed;

    /// <param name="script">null untuk memajukan jam VM ke jam Windows.</param>
    async Task<Reading> Ask(string script, bool root)
    {
        double sent = (now() - DateTime.UnixEpoch).TotalSeconds;
        if (script == null)
        {
            // Diperiksa lagi di VM: perintah yang terlambat sampai tidak boleh memundurkan jam.
            script = "[ " + ((long)(sent * 1000)).ToString(CultureInfo.InvariantCulture) + " -le $(date +%s%3N) ] || date -s @" +
                sent.ToString("0.000", CultureInfo.InvariantCulture) + " >/dev/null || exit 1\n" + Read;
        }
        var r = await run(script, root).ConfigureAwait(false);
        var f = r.Out.Split('\n');
        if (r.Ok && f.Length >= 2 && long.TryParse(f[0].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long vm)
            && double.TryParse(f[1].Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double up))
            return new Reading(sent, vm / 1000.0, up);
        if (root) // gagal membaca biasanya berarti VM belum siap, dan itu sudah dilaporkan pengecekan status
            Problem(r.Message);
        return null;
    }

    void Problem(string message)
    {
        if (message != lastProblem)
            log(T.ClockNotFixed(message));
        lastProblem = message;
    }

    static string Length(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return (int)t.TotalHours + t.ToString(@"\:mm\:ss", CultureInfo.InvariantCulture);
    }
}
