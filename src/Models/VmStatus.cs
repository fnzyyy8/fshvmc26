using System.Collections.Generic;

namespace VmControl;

public class VmStatus
{
    public bool VmRunning, SshOk, DockerOk, Panic;
    /// <summary>Alasan status di dalam VM tidak terbaca, atau null.</summary>
    public string Problem;
    public string Load = "";
    public int MemTotal, MemUsed, DiskTotal, DiskUsed;
    public List<ContainerInfo> Containers = new List<ContainerInfo>();
    /// <summary>Nama proyek -> hasil cek URL. Tidak ada = tidak dicek.</summary>
    public Dictionary<string, bool> Urls = new Dictionary<string, bool>();
    /// <summary>Proyek yang belum bisa dibuka karena container-nya baru dinyalakan.</summary>
    public HashSet<string> Starting = new HashSet<string>();
}
