namespace VmControl;

public static partial class T
{
    public static string TerminalUnavailable(string message) => Lang.Text([message]);
    public static string VersionMismatch => Lang.Text();
    public static string VmcOption(string option) => Lang.Text([option]);
    public static string VmcNoProject(string folder) => Lang.Text([folder]);
    public static string VmcVmOff => Lang.Text();
    public static string VmcNoContainer(string project) => Lang.Text([project]);
    public static string VmcContainerOff(string container) => Lang.Text([container]);
    public static string VmcRestarting(string container, string service) => Lang.Text([container, service]);
    public static string VmcNoService(string service, string all) => Lang.Text([service, all]);
    public static string VmcManyServices(string all, string first) => Lang.Text([all, first]);
    public static string VmcWhichService(string project) => Lang.Text([project]);
    public static string VmcNotChosen => Lang.Text();
    public static string VmcChosen(string project, string service) => Lang.Text([project, service]);
    public static string FolderTaken(string taken, string used) => Lang.Text([taken, used]);
    public static string FromTerminal(string arguments) => Lang.Text([arguments]);
    public static string StillConnecting(string address) => Lang.Text([address]);
    public static string Addresses(string list) => Lang.Text([list]);
    public static string CopySize(int files, long mb, string folder) => Lang.Text([files, mb, folder]);
    public static string BigProject(string size) => Lang.Text([size]);
    public static string AskCopy(string size) => Lang.Text([size]);
    public static string CopyDeclined => Lang.Text();
    public static string NewProject(string name, string size) => Lang.Text([name, size]);
    public static string SkippedByGitIgnore(string folders) => Lang.Text([folders]);
    public static string AutoSyncOff(string project) => Lang.Text([project]);
    public static string FilesLocked(string files) => Lang.Text([files]);
    public static string NewerInVm(int count, string files) => Lang.Text([count, files]);
    public static string KeptInVm(int count, string files) => Lang.Text([count, files]);
    public static string CrlfScripts(string files) => Lang.Text([files]);
    public static string FetchFailed(string message) => Lang.Text([message]);
    public static string ChangedOnBothSides(int count, string project, string files) => Lang.Text([count, project, files]);
    public static string MovedToRecovery(int count, string files) => Lang.Text([count, files]);
    public static string WaitingForAnswer(int count) => Lang.Text([count]);
    public static string NotSynced(int count, string files) => Lang.Text([count, files]);
    public static string UnknownReply => Lang.Text();
    public static string SetupFirst => Lang.Text();
    public static string SetupRunning => Lang.Text();
    public static string AddressAsked(string address, int asked) => Lang.Text([address, asked]);
}
