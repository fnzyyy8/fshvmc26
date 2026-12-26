namespace VmControl;

public static partial class T
{
    public static string VmTerminal => Lang.Text();
    public static string RootTerminal => Lang.Text();
    public static string Portainer => Lang.Text();
    public static string UbuntuDesktop => Lang.Text();
    public static string Activity => Lang.Text();
    public static string SystemLog => Lang.Text();
    public static string AutoRefresh => Lang.Text();
    public static string Reload => Lang.Text();
    public static string AsRoot => Lang.Text();
    public static string InteractiveHint => Lang.Text();
    public static string ViewLog => Lang.Text();
    public static string ReloadList => Lang.Text();
    public static string UpgradeUbuntu => Lang.Text();
    public static string PruneDocker => Lang.Text();
    public static string DiskDetails => Lang.Text();
    public static string Service => Lang.Text();
    public static string Status => Lang.Text();
    public static string Description => Lang.Text();
    public static string BootLog => Lang.Text();
    public static string UbuntuLog => Lang.Text();
    public static string AppLog => Lang.Text();
    public static string Crashed => Lang.Text();
    public static string On => Lang.Text();
    public static string Off => Lang.Text();
    public static string Active => Lang.Text();
    public static string Trouble => Lang.Text();
    public static string LogFailed(string message) => Lang.Text([message]);
    public static string ServicesFailed(string message) => Lang.Text([message]);
    public static string PickService => Lang.Text();
    public static string ServiceProtectedLog(string service) => Lang.Text([service]);
    public static string ServiceProtected => Lang.Text();
    public static string AskStopService(string service) => Lang.Text([service]);
    public static string AskRestartService(string service) => Lang.Text([service]);
    public static string AskUpgrade => Lang.Text();
    public static string AskPrune => Lang.Text();
    public static string CommandJob => Lang.Text();
    public static string CpuLoad => Lang.Text();
}
