using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;

namespace VmControl;

/// <summary>Membuka port VM di 127.0.0.1 lewat SSH, untuk port yang belum diteruskan QEMU.</summary>
public class TunnelService : IDisposable
{
    readonly AppConfig Cfg;
    readonly SshClient ssh;
    readonly Dictionary<int, Process> procs = new Dictionary<int, Process>();
    public bool UseWebPorts = true;
    public TunnelService(AppConfig cfg, SshClient ssh)
    {
        Cfg = cfg;
        this.ssh = ssh;
    }

    /// <summary>
    /// Port web selalu lewat tunnel SSH. Penerus port QEMU menolak koneksi yang datang bersamaan,
    /// sedangkan browser membuka banyak koneksi sekaligus (ERR_CONNECTION_REFUSED di Vite).
    /// </summary>
    static readonly int[] WebPorts = { 8000, 5173, 8080 };

    public static HashSet<int> Listening() => new HashSet<int>(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port));

    /// <summary>Mengembalikan port yang tidak bisa dibuka karena sudah dipakai proses lain.</summary>
    public List<int> Ensure()
    {
        lock (procs)
        {
            var want = new HashSet<int>(Cfg.Projects.SelectMany(p => p.PortList()));
            if (UseWebPorts)
                want.UnionWith(WebPorts);
            foreach (var p in Cfg.Projects)
            {
                if (Uri.TryCreate(p.Url, UriKind.Absolute, out Uri u) && u.Host == "127.0.0.1" && u.Port >= 1024)
                    want.Add(u.Port);
            }
            want.Remove(Cfg.SshPort);
            want.Remove(9443);
            want.Remove(3390); // diteruskan QEMU
            if (Cfg.DockerTunnel)
                want.Add(2375);
            foreach (var port in procs.Keys.ToList())
            {
                bool dead = procs[port].HasExited;
                if (!dead && want.Contains(port))
                    continue;
                ProcessRunner.TryKill(procs[port]);
                procs[port].Dispose();
                procs.Remove(port);
            }
            var used = Listening();
            foreach (var port in want.Where(p => !procs.ContainsKey(p) && !used.Contains(p)))
            {
                var dest = port == 2375 && Cfg.DockerTunnel ? "/var/run/docker.sock" : "127.0.0.1:" + port;
                procs[port] = Process.Start(new ProcessStartInfo(SshClient.SshExe,
                    ssh.Options(true) + " -N -n -o ExitOnForwardFailure=yes -L 127.0.0.1:" + port + ":" + dest + " " + ssh.Target)
                { UseShellExecute = false, CreateNoWindow = true });
            }
            return want.Where(p => p != 2375 && !procs.ContainsKey(p)).ToList();
        }
    }

    public void Dispose()
    {
        lock (procs)
        {
            foreach (var p in procs.Values)
            {
                ProcessRunner.TryKill(p);
                p.Dispose();
            }
            procs.Clear();
        }
    }
}
