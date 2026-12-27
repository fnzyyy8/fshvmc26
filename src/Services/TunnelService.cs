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
/// <param name="Port">Port di VM.</param>
/// <param name="Local">Port di Windows. Berbeda dari Port jika port itu dipakai program lain.</param>
public record PortState(int Port, bool Open, string Problem, int Local)
{
    public PortState(int port, bool open, string problem) : this(port, open, problem, port) { }
    /// <summary>Port yang diminta file compose. Berbeda dari Port jika port itu dipakai proyek lain di VM.</summary>
    public int Asked { get => field == 0 ? Port : field; init; }
    /// <summary>Pemakai port yang diminta itu sekarang. null jika tidak dialihkan, atau port aslinya sudah bebas.</summary>
    public string Holder { get; init; }
}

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
    /// <summary>Tidak pernah dipilih sebagai port pengganti, walaupun sedang tidak dipakai.</summary>
    internal static readonly int[] Reserved = { DockerPort, Portainer, Desktop };
    const string AppName = "VM Control";

    readonly AppConfig Cfg;
    readonly SshClient ssh;
    /// <summary>Kuncinya port di Windows.</summary>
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
    /// <param name="owner">Proyek pemilik port VM ini, atau null. Hanya port milik proyek yang dialihkan, karena hanya di sana port barunya bisa diingat.</param>
    /// <returns>Keadaan tiap port, berurutan.</returns>
    public List<PortState> Ensure(IEnumerable<PublishedPort> wanted, Func<int, ProjectConfig> owner = null)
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
            var owners = new Dictionary<int, ProjectConfig>();
            foreach (var (p, project) in Manual().Where(m => !own.Contains(m.Port)))
            {
                want[p] = "127.0.0.1:" + p;
                owners[p] = project;
            }
            foreach (var p in wanted)
            {
                want[p.Port] = (p.Host.Contains(':') ? "[" + p.Host + "]" : p.Host) + ":" + p.Port;
                owners[p.Port] = owner?.Invoke(p.Port);
            }
            Func<int, bool> movable = p => owners.GetValueOrDefault(p) is ProjectConfig o && !o.FixedPorts;
            var problems = new Dictionary<int, string>();
            foreach (var p in want.Keys.Where(own.Contains).ToList())
                if (p == Portainer || !movable(p))
                    problems[p] = p == Portainer ? null : T.PortReserved(p);
            foreach (var p in want.Keys.Where(p => !problems.ContainsKey(p)).Skip(MaxPorts))
                problems[p] = T.TooManyPorts(p, MaxPorts);

            // Yang sudah terbuka dan masih sesuai dibiarkan.
            var local = new Dictionary<int, int>();
            foreach (var p in want.Keys.Where(p => !problems.ContainsKey(p)))
            {
                int now = open.FirstOrDefault(t => t.Value.To == want[p] && !t.Value.Process.HasExited).Key;
                if (now != 0 && !own.Contains(now) && (movable(p) ? owners[p].PortMap.GetValueOrDefault(p, now) == now : now == p))
                    local[p] = now;
            }
            var keep = local.Values.ToHashSet();
            if (Cfg.DockerTunnel && open.TryGetValue(DockerPort, out var socket) && !socket.Process.HasExited)
                keep.Add(DockerPort);
            Close(open.Keys.Where(port => !keep.Contains(port)).ToList());

            var used = Listening();
            foreach (var p in want.Keys.Where(p => !problems.ContainsKey(p) && !local.ContainsKey(p)))
            {
                var problem = own.Contains(p) ? T.PortReserved(p) : used.Contains(p) ? Taken(p) : CanBind(IPAddress.Loopback, p) ? null : T.PortRefused(p);
                int to = p;
                if (movable(p) && problem != T.PortHeldByOldVm(p))
                {
                    var o = owners[p];
                    Func<int, bool> free = x => !own.Contains(x) && !used.Contains(x) && !local.ContainsValue(x) && CanBind(IPAddress.Loopback, x) &&
                        (x == p || !Reserved.Contains(x) && !want.ContainsKey(x)) && Cfg.Projects.All(other => other == o || !(x == p ? other.PortMap.ContainsValue(x) : other.Claims().Contains(x)));
                    to = PortPlan.Pick(p, o.PortMap.TryGetValue(p, out int before) ? before : null, free);
                    problem = to == 0 ? problem ?? T.PortRefused(p) : null;
                }
                if (problem == null)
                {
                    local[p] = to;
                    Open(to, want[p]);
                }
                else
                    problems[p] = problem;
            }
            if (Cfg.DockerTunnel && !open.ContainsKey(DockerPort) && !used.Contains(DockerPort) && CanBind(IPAddress.Loopback, DockerPort))
                Open(DockerPort, "/var/run/docker.sock");
            return want.Keys.Select(p => new PortState(p, problems.GetValueOrDefault(p) == null && used.Contains(local.GetValueOrDefault(p, p)), problems.GetValueOrDefault(p), local.GetValueOrDefault(p, p))
            {
                Asked = AskedOf(p, owners) == p ? 0 : AskedOf(p, owners),
                Holder = local.TryGetValue(p, out int at) && at != AskedOf(p, owners) ? Holder(AskedOf(p, owners), owners.GetValueOrDefault(p), own, used, local, owners) : null
            }).ToList();
        }
    }

    static int AskedOf(int port, Dictionary<int, ProjectConfig> owners) => owners.GetValueOrDefault(port)?.AskedPort(port) ?? port;

    /// <summary>Pemakai port ini, atau null jika bebas.</summary>
    string Holder(int port, ProjectConfig project, HashSet<int> own, HashSet<int> used, Dictionary<int, int> local, Dictionary<int, ProjectConfig> owners)
    {
        if (own.Contains(port))
            return AppName;
        var mine = local.Where(l => l.Value == port).Select(l => owners.GetValueOrDefault(l.Key)?.Name).FirstOrDefault();
        if (mine != null)
            return mine;
        var claims = Cfg.Projects.FirstOrDefault(p => p != project && p.Claims().Contains(port));
        if (claims != null)
            return claims.Name;
        return used.Contains(port) ? PortOwner.Find(port) ?? T.AnotherProgram : CanBind(IPAddress.Loopback, port) ? null : T.ReservedByWindows;
    }

    IEnumerable<(int Port, ProjectConfig Project)> Manual()
    {
        foreach (var p in Cfg.Projects)
        {
            foreach (var port in p.PortList())
                yield return (p.VmPort(port), p);
            if (Uri.TryCreate(p.Url, UriKind.Absolute, out Uri u) && u.IsLoopback)
                yield return (p.VmPort(u.Port), p);
        }
    }

    static string Taken(int port)
    {
        var name = PortOwner.Find(port);
        if (name == "qemu-system-x86_64")
            return T.PortHeldByOldVm(port);
        return T.PortTaken(port, name ?? T.AnotherProgram);
    }

    /// <summary>Port pertama yang kosong untuk SSH, mulai dari nomor ini.</summary>
    public static int FreePort(int from)
    {
        var used = Listening();
        used.UnionWith(Reserved);
        for (int p = from; p <= 65535; p++)
            if (!used.Contains(p) && CanBind(IPAddress.Loopback, p))
                return p;
        throw new InvalidOperationException(T.NoFreePort(from));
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
