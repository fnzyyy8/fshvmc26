using System.Collections.Generic;
using System.Linq;

namespace VmControl;

/// <summary>Membandingkan dua status dan menghasilkan pesan masalah. Hanya memberi tahu, tidak me-restart.</summary>
public class Watchdog
{
    VmStatus prev;
    int sshFails, dockerFails;
    readonly Dictionary<string, int> urlFails = new Dictionary<string, int>();
    readonly HashSet<string> urlWasOk = new HashSet<string>();

    /// <summary>Dipakai setelah aksi pengguna, supaya perubahan yang disengaja tidak dilaporkan.</summary>
    public void Reset(VmStatus s)
    {
        prev = s;
        sshFails = dockerFails = 0;
        urlFails.Clear();
    }

    /// <param name="timed">false untuk pembaruan di luar jadwal, yang tidak boleh mempercepat hitungan "gagal tiga kali".</param>
    public List<string> Check(VmStatus s, bool timed = true)
    {
        var m = new List<string>();
        var old = prev;
        if (!s.VmRunning)
        {
            if (old != null && old.VmRunning)
                m.Add(T.VmDied);
            sshFails = 0;
            prev = s;
            return m;
        }
        if (!s.SshOk)
        {
            if (timed && ++sshFails == 3)
                m.Add(s.Panic ? T.VmPanicked : T.VmSilent);
            return m; // prev dipertahankan agar container dibandingkan dengan status baik terakhir
        }
        sshFails = 0;
        if (old != null && old.SshOk && old.DockerOk && !s.DockerOk)
        {
            if (timed && ++dockerFails == 2) // sekali bisa hanya karena VM sedang sibuk
                m.Add(T.DockerSilent);
            return m;
        }
        dockerFails = 0;
        if (old != null && old.SshOk)
        {
            if (old.DockerOk && s.DockerOk)
                foreach (var o in old.Containers)
                {
                    var n = s.Containers.FirstOrDefault(c => c.Name == o.Name);
                    if (o.Running && (n == null || !n.Running))
                        m.Add(n == null ? T.ContainerStopped(o.Name) : T.ContainerStoppedWith(o.Name, n.Status));
                    else if (n != null && n.Unhealthy && !o.Unhealthy)
                        m.Add(T.ContainerUnhealthy(o.Name));
                }
        }
        prev = s;
        if (!timed)
            return m;
        foreach (var u in s.Urls)
        {
            if (u.Value)
            {
                urlWasOk.Add(u.Key);
                urlFails[u.Key] = 0;
                continue;
            }
            if (s.Starting.Contains(u.Key))
            {
                urlFails[u.Key] = 0;
                continue;
            }
            urlFails.TryGetValue(u.Key, out int k);
            urlFails[u.Key] = ++k;
            if (k == 3 && urlWasOk.Contains(u.Key))
                m.Add(T.AppUnreachable(u.Key));
        }
        return m;
    }
}
