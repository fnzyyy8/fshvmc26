using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VmControl;

public record WebLink(string Text, string Url);

/// <summary>Satu baris di daftar kiri: proyek, grup Lainnya, atau container.</summary>
public partial class NavRow : ObservableObject
{
    public const string Other = "g:";
    public static string KeyOf(ProjectConfig p) { return "p:" + p.Name; }
    public static string KeyOf(ContainerInfo c) { return "c:" + c.Name; }

    public string Key { get; init; }
    public string Text { get; init; }
    public bool IsContainer { get { return Key.StartsWith("c:"); } }

    [ObservableProperty] public partial string Count { get; set; }
    [ObservableProperty] public partial Health Health { get; set; }
    /// <summary>null jika tidak punya container.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Arrow))] public partial bool? Expanded { get; set; }
    [ObservableProperty] public partial List<WebLink> Links { get; set; }

    public string Arrow { get { return Expanded == null ? "" : Expanded == true ? "▼" : "▶"; } }

    /// <summary>Memperbarui baris yang sudah tampil, supaya pilihan dan tombolnya tidak dibuat ulang.</summary>
    public void CopyFrom(NavRow o)
    {
        Count = o.Count; Health = o.Health; Expanded = o.Expanded;
        if (Links == null || !Links.SequenceEqual(o.Links)) Links = o.Links;
    }
}
