using System.Collections.Generic;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;

namespace VmControl;

public record WebLink(string Text, string Url);

/// <param name="Url">null jika bukan web.</param>
/// <param name="Problem">Alasan port tidak bisa dibuka, atau null.</param>
public record PortRow(string Text, string Url, string Problem);

/// <summary>Port yang dialihkan.</summary>
/// <param name="Restore">Tulisan tombol untuk kembali ke port asli, atau null jika port itu masih dipakai.</param>
public record PortMove(int Port, string Text, string Restore);

/// <summary>Satu baris di daftar kiri: proyek, grup Lainnya, atau container.</summary>
public partial class NavRow : ObservableObject
{
    public const string Other = "g:";
    public static string KeyOf(ProjectConfig p) => "p:" + p.Name;
    public static string KeyOf(ContainerInfo c) => "c:" + c.Name;

    public string Key { get; init; }
    /// <summary>Hanya nama grup Lainnya yang bisa berganti, mengikuti bahasa.</summary>
    [ObservableProperty] public partial string Text { get; set; }
    public bool IsContainer => Key.StartsWith("c:");

    [ObservableProperty] public partial string Count { get; set; }
    [ObservableProperty] public partial Health Health { get; set; }
    /// <summary>null jika tidak punya container.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Arrow))] public partial bool? Expanded { get; set; }
    [ObservableProperty] public partial List<WebLink> Links { get; set; }

    /// <summary>Port yang tidak bisa dibuka, atau null.</summary>
    [ObservableProperty] public partial string Problem { get; set; }

    public string Arrow => Expanded == null ? "" : Expanded == true ? "▼" : "▶";

    /// <summary>Memperbarui baris yang sudah tampil, supaya pilihan dan tombolnya tidak dibuat ulang.</summary>
    public void CopyFrom(NavRow o)
    {
        Text = o.Text;
        Count = o.Count;
        Health = o.Health;
        Expanded = o.Expanded;
        Problem = o.Problem;
        if (Links == null || !Links.SequenceEqual(o.Links))
            Links = o.Links;
    }
}
