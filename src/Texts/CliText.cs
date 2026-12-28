namespace VmControl;

/// <summary>Teks docker.exe dan vmc.exe, yang selalu berbahasa Inggris di terminal. Terpisah dari T, supaya docker.exe tidak membawa teks seluruh aplikasi.</summary>
public static partial class CliText
{
    public static string CliCannotRun(string message) => Lang.Text([message]);
    public static string CliUnreachable(string message) => Lang.Text([message]);
    public static string CliNotRunning => Lang.Text();
    public static string CliOpening => Lang.Text();
    public static string CliNotReady => Lang.Text();
    public static string CliYesNo => Lang.Text();
    public static string CliConnectionLost => Lang.Text();
    public static string CliNumber(int last) => Lang.Text([last]);
    public static string VmcUsage => Lang.Text();
}
