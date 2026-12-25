namespace VmControl;

/// <summary>
/// Nama setiap kalimat yang dibaca pengguna. Isinya di id.json dan en.json dengan nama yang sama.
/// Tes TextsComplete gagal jika salah satunya terlewat.
/// </summary>
public static partial class T
{
    public static string Ready => Lang.Text();
    public static string FilesSent(string project, int count) => Lang.Text([project, count]);
}
