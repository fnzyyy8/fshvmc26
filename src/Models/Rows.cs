namespace VmControl;

/// <summary>Satu baris keterangan di tab Info.</summary>
public class InfoRow { public string Name { get; set; } public string Value { get; set; } }

public class StatRow
{
    public string Name { get; set; }
    public string Cpu { get; set; }
    public string Mem { get; set; }
    public string MemPercent { get; set; }
    public string Net { get; set; }
    public string Disk { get; set; }
    public string Pids { get; set; }
}

public class ServiceRow { public string Name { get; set; } public string State { get; set; } public string Desc { get; set; } }
