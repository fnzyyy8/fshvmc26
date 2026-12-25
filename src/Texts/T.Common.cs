namespace VmControl;

/// <summary>
/// Nama setiap kalimat yang dibaca pengguna. Isinya di id.json dan en.json dengan nama yang sama.
/// Tes TextsComplete gagal jika salah satunya terlewat.
/// </summary>
public static partial class T
{
    public static string Ready => Lang.Text();
    public static string FilesSent(string project, int count) => Lang.Text([project, count]);
    public static string Start => Lang.Text();
    public static string Stop => Lang.Text();
    public static string Restart => Lang.Text();
    public static string Vm => Lang.Text();
    public static string Cancel => Lang.Text();
    public static string Copy => Lang.Text();
    public static string Delete => Lang.Text();
    public static string Yes => Lang.Text();
    public static string No => Lang.Text();
    public static string Run => Lang.Text();
}
