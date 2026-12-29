using System.Text.RegularExpressions;

namespace VmControl;

public class ContainerInfo
{
    public string Name { get; set; }
    public string Image { get; set; }
    public string State { get; set; }
    public string Status { get; set; }
    public string WorkingDir { get; set; }
    public string Ports { get; set; }
    public string Project { get; set; }
    /// <summary>Nama layanan di file compose, atau kosong.</summary>
    public string Service { get; set; } = "";
    public bool Running => State == "running";
    /// <summary>Baru menyala kurang dari 10 menit: dependensi atau migrasi mungkin masih berjalan.</summary>
    public bool Young => Regex.IsMatch(Status ?? "", @"^Up (Less than a second|\d+ seconds?|About a minute|\d minutes)\b");
    public bool Unhealthy => (Status ?? "").Contains("(unhealthy)");
}
