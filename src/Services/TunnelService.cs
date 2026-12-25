using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.JobObjects;

namespace VmControl;

/// <param name="Open">Sudah menerima koneksi di Windows.</param>
/// <param name="Problem">Penjelasan untuk pengguna, atau null. Belum terbuka tanpa masalah berarti masih disambungkan.</param>
public record PortState(int Port, bool Open, string Problem);

/// <summary>
/// Membuka port VM di laptop ini lewat SSH, satu ssh.exe untuk tiap port. Penerus port QEMU menolak koneksi yang datang bersamaan,
/// sedangkan browser membuka banyak koneksi sekaligus. Port tidak pernah dibuka ke jaringan.
/// </summary>
public class TunnelService : IDisposable
{
    /// <summary>Tiap port memakai satu ssh.exe, jadi rentang port yang besar dibatasi.</summary>
    const int MaxPorts = 40;
    const int DockerPort = 2375;
    const int CloseMs = 3000;
    /// <summary>Portainer dan Remote Desktop, diteruskan langsung oleh QEMU.</summary>
    const int Portainer = 9443, Desktop = 3390;

    readonly AppConfig Cfg;
    readonly SshClient ssh;
    readonly Dictionary<int, Tunnel> open = new Dictionary<int, Tunnel>();
    readonly SafeFileHandle job = NewJob();
    bool disposed;
    sealed record Tunnel(Process Process, string To);

    readonly int idle;
    readonly System.Threading.Timer alive;

    /// <param name="idle">Sesi di VM berakhir sendiri setelah sekian detik tanpa tanda hidup, misalnya karena aplikasi mati mendadak.</param>
    public TunnelService(AppConfig cfg, SshClient ssh, int idle = 90)
    {
        Cfg = cfg;
        this.ssh = ssh;
        this.idle = idle;
        alive = new System.Threading.Timer(x => Beat(), null, 25000, 25000);
    }

    /// <summary>Jika aplikasi mati mendadak, Windows ikut mematikan ssh.exe-nya, sehingga portnya tidak terus terpakai.</summary>
    static unsafe SafeFileHandle NewJob()
    {
        SafeFileHandle job = PInvoke.CreateJobObject(null, null);
        var limit = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
        limit.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT.JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        PInvoke.SetInformationJobObject((HANDLE)job.DangerousGetHandle(), JOBOBJECTINFOCLASS.JobObjectExtendedLimitInformation, &limit, (uint)Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>());
        return job;
    }

    public static HashSet<int> Listening() => new HashSet<int>(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port));

    /// <summary>Membuka port container dan port yang diisi manual, dan menutup yang tidak dipakai lagi.</summary>
    /// <returns>Keadaan tiap port, berurutan.</returns>
    public List<PortState> Ensure(IEnumerable<PublishedPort> wanted)
    {
        lock (open)
        {
            if (disposed)
                return new List<PortState>();
            var own = new HashSet<int> { Cfg.SshPort };
            if (Cfg.Extras)
                own.UnionWith(new[] { Portainer, Desktop });
            if (Cfg.DockerTunnel)
                own.Add(DockerPort);
            var want = new SortedDictionary<int, string>();
            foreach (var p in Manual().Where(p => !own.Contains(p)))
                want[p] = "127.0.0.1:" + p;
            foreach (var p in wanted)
                want[p.Port] = (p.Host.Contains(':') ? "[" + p.Host + "]" : p.Host) + ":" + p.Port;
            var problems = new Dictionary<int, string>();
            foreach (var p in want.Keys.Where(own.Contains).ToList())
                problems[p] = p == Portainer ? null : "Port " + p + " dipakai VM Control sendiri. Pakai port lain di file compose.";
            foreach (var p in want.Keys.Where(p => !own.Contains(p)).Skip(MaxPorts))
                problems[p] = "Port " + p + " tidak dibuka, karena paling banyak " + MaxPorts + " port bisa dibuka sekaligus.";

            var targets = want.Where(w => !problems.ContainsKey(w.Key)).ToDictionary(w => w.Key, w => w.Value);
            if (Cfg.DockerTunnel)
                targets[DockerPort] = "/var/run/docker.sock";
            Close(open.Keys.Where(port => open[port].Process.HasExited || !targets.TryGetValue(port, out var to) || to != open[port].To).ToList());
            var used = Listening();
            foreach (var t in targets.Where(t => !open.ContainsKey(t.Key)))
            {
                var problem = used.Contains(t.Key) ? Taken(t.Key) : CanBind(IPAddress.Loopback, t.Key) ? null
                    : "Windows menolak membuka port " + t.Key + ", biasanya karena dicadangkan. Pakai port lain di file compose.";
                if (problem == null)
                    Open(t.Key, t.Value);
                else
                    problems[t.Key] = problem;
            }
            return want.Keys.Select(p => new PortState(p, used.Contains(p) && problems.GetValueOrDefault(p) == null, problems.GetValueOrDefault(p))).ToList();
        }
    }

    IEnumerable<int> Manual()
    {
        foreach (var p in Cfg.Projects)
        {
            foreach (var port in p.PortList())
                yield return port;
            if (Uri.TryCreate(p.Url, UriKind.Absolute, out Uri u) && u.IsLoopback)
                yield return u.Port;
        }
    }

    static string Taken(int port)
    {
        var name = PortOwner.Find(port);
        if (name == "qemu-system-x86_64")
            return "Port " + port + " masih dipegang VM yang dinyalakan versi lama atau Ubuntu VM.bat. Tekan Restart supaya halaman web tidak gagal dimuat.";
        return "Port " + port + " sudah dipakai " + (name ?? "program lain") + ". Tutup program itu, atau pakai port lain di file compose.";
    }

    /// <summary>Port pertama yang kosong untuk SSH, mulai dari nomor ini.</summary>
    public static int FreePort(int from)
    {
        var used = Listening();
        used.UnionWith(new[] { DockerPort, Portainer, Desktop });
        for (int p = from; p <= 65535; p++)
            if (!used.Contains(p) && CanBind(IPAddress.Loopback, p))
                return p;
        throw new InvalidOperationException("Tidak ada port kosong mulai " + from + ". Tutup program yang memakai banyak port, lalu coba lagi.");
    }

    static bool CanBind(IPAddress address, int port)
    {
        try
        {
            using (var s = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { ExclusiveAddressUse = true })
                s.Bind(new IPEndPoint(address, port));
            return true;
        }
        catch (SocketException) { return false; }
    }

    void Open(int port, string to)
    {
        var forward = " -L 127.0.0.1:" + port + ":" + to;
        // localhost bisa berarti ::1. Laptop tanpa IPv6 cukup memakai 127.0.0.1. Soket Docker tidak perlu.
        if (port != DockerPort && CanBind(IPAddress.IPv6Loopback, port))
            forward += " -L [::1]:" + port + ":" + to;
        // QEMU tidak meneruskan koneksi yang diputus paksa ke VM, sehingga sesinya akan tertinggal di sana.
        // Karena itu sesi ini diakhiri dari sisi VM: begitu stdin tertutup, atau tidak ada tanda hidup lagi.
        var script = ": vmcontrol-port " + port + "\nwhile read -r -t " + idle + " _; do :; done\nkill $PPID";
        var p = Process.Start(new ProcessStartInfo(SshClient.SshExe, ssh.Options(true) + " -T -o ExitOnForwardFailure=yes" + forward + " " + ssh.Target + " " + SshClient.TerminalCommand(script))
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true });
        PInvoke.AssignProcessToJobObject(job, p.SafeHandle);
        open[port] = new Tunnel(p, to);
    }

    void Beat()
    {
        lock (open)
            foreach (var t in open.Values)
                Input(t, s => { s.Write('\n'); s.Flush(); });
    }

    static void Input(Tunnel t, Action<StreamWriter> use)
    {
        try
        {
            use(t.Process.StandardInput);
        }
        catch (IOException) { } // ssh.exe sudah berhenti
        catch (ObjectDisposedException) { }
    }

    /// <summary>Menunggu portnya benar-benar bebas, supaya bisa langsung dibuka lagi. ssh.exe yang tidak mau berhenti dimatikan.</summary>
    void Close(List<int> ports)
    {
        foreach (var port in ports)
            Input(open[port], s => s.Close());
        var limit = Stopwatch.StartNew();
        foreach (var port in ports)
        {
            var p = open[port].Process;
            if (!p.WaitForExit((int)Math.Max(0, CloseMs - limit.ElapsedMilliseconds)))
            {
                ProcessRunner.TryKill(p);
                p.WaitForExit(1000);
            }
            p.Dispose();
            open.Remove(port);
        }
    }

    public void Dispose()
    {
        lock (open)
        {
            disposed = true;
            alive.Dispose();
            Close(open.Keys.ToList());
            job.Dispose();
        }
    }
}
