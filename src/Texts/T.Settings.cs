namespace VmControl;

public static partial class T
{
    public static string CpuCount => Lang.Text();
    public static string CapacityHint => Lang.Text();
    public static string NotifyLabel => Lang.Text();
    public static string DockerTunnelLabel => Lang.Text();
    public static string OpenAtLoginLabel => Lang.Text();
    public static string DockerCommandLabel => Lang.Text();
    public static string DiskSnapshots => Lang.Text();
    public static string SnapshotHint => Lang.Text();
    public static string SnapshotName => Lang.Text();
    public static string CreateSnapshot => Lang.Text();
    public static string Restore => Lang.Text();
    public static string CpuRange(int max) => Lang.Text([max]);
    public static string MemoryRange(string min, string max) => Lang.Text([min, max]);
    public static string OtherDocker(string path) => Lang.Text([path]);
    public static string SnapshotsFailed(string message) => Lang.Text([message]);
    public static string BadCpu(int max) => Lang.Text([max]);
    public static string BadMemory(string min, string max) => Lang.Text([min, max]);
    public static string Saved => Lang.Text();
    public static string SavedNewTerminal => Lang.Text();
    public static string CommandInstallFailed(string message) => Lang.Text([message]);
    public static string SnapshotNameFirst => Lang.Text();
    public static string SnapshotNameTaken => Lang.Text();
    public static string CreatingSnapshot => Lang.Text();
    public static string RestoringSnapshot => Lang.Text();
    public static string DeletingSnapshot => Lang.Text();
    public static string AskRestoreSnapshot(string name) => Lang.Text([name]);
    public static string AskDeleteSnapshot(string name) => Lang.Text([name]);
    public static string PickSnapshot => Lang.Text();
    public static string LanguageLabel => Lang.Text();
    public static string LanguageNotSaved(string message) => Lang.Text([message]);
    public static string General => Lang.Text();
    public static string Capacity => Lang.Text();
    public static string RamGb => Lang.Text();
    public static string DockerTunnelWarning => Lang.Text();
    public static string SettingsNotSaved(string message) => Lang.Text([message]);
    public static string Updates => Lang.Text();
    public static string InstalledVersion(string version) => Lang.Text([version]);
    public static string UpdateHint => Lang.Text();
    public static string OpenReleases => Lang.Text();
    public static string PageNotOpened(string url, string message) => Lang.Text([url, message]);
    public static string StartDockerAtLoginLabel => Lang.Text();
    public static string StartDockerAtLoginHint => Lang.Text();
}
