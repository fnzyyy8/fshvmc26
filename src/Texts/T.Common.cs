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
    public static string Run => Lang.Text();
    public static string VmNotReady => Lang.Text();
    public static string WaitForJob => Lang.Text();
    public static string AndMore(string names, int count) => Lang.Text([names, count]);
    public static string Error(string message) => Lang.Text([message]);
    public static string ConfigEmpty(string path) => Lang.Text([path]);
    public static string ForceOff => Lang.Text();
    public static string KeepWaiting => Lang.Text();
    public static string ReplaceFiles => Lang.Text();
    public static string RemoveIt => Lang.Text();
    public static string DeleteContainer => Lang.Text();
    public static string DeleteInWindows => Lang.Text();
    public static string SendBackToVm => Lang.Text();
    public static string Quit => Lang.Text();
    public static string StopIt => Lang.Text();
    public static string Update => Lang.Text();
    public static string MoreSettings => Lang.Text();
    public static string Details(string text) => Lang.Text([text]);
    public static string FailedBecause(string what, string reason) => Lang.Text([what, reason]);
    public static string ConfigBroken(string path) => Lang.Text([path]);
}
