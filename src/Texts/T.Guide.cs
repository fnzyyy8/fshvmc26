namespace VmControl;

public static partial class T
{
    public static string GuideMenu => Lang.Text();
    public static string LearnMore => Lang.Text();
    public static string OpenGuide => Lang.Text();
    public static string GuideStart => Lang.Text();
    public static string GuideStartTerminal => Lang.Text();
    public static string GuideStartRun => Lang.Text();
    public static string GuideStartWait => Lang.Text();
    public static string GuideStartOpen(string projects) => Lang.Text([projects]);
    public static string GuideStartUnknown(string settings, string option) => Lang.Text([settings, option]);
    public static string GuideDaily => Lang.Text();
    public static string GuideDailyWhere(string projects) => Lang.Text([projects]);
    public static string GuideDailyLog => Lang.Text();
    public static string GuideDailyStop => Lang.Text();
    public static string GuideDailyShell => Lang.Text();
    public static string GuideDailyEdit => Lang.Text();
    public static string GuideDailyClose => Lang.Text();
    public static string GuideGit => Lang.Text();
    public static string GuideGitPull => Lang.Text();
    public static string GuideGitBuild => Lang.Text();
    public static string GuideGitMigrate => Lang.Text();
    public static string GuideGitEndings => Lang.Text();
    public static string GuideDiffer => Lang.Text();
    public static string GuideDifferWhyTitle => Lang.Text();
    public static string GuideDifferWhy => Lang.Text();
    public static string GuideDifferSpeedTitle => Lang.Text();
    public static string GuideDifferSpeed => Lang.Text();
    public static string GuideDifferNetworkTitle => Lang.Text();
    public static string GuideDifferNetwork => Lang.Text();
    public static string GuideDifferFoldersTitle => Lang.Text();
    public static string GuideDifferFolders(string copy) => Lang.Text([copy]);
    public static string GuideDifferLoginTitle => Lang.Text();
    public static string GuideDifferLogin => Lang.Text();
    public static string GuideHelp => Lang.Text();
    public static string GuideHelpPortTitle => Lang.Text();
    public static string GuideHelpPort => Lang.Text();
    public static string GuideHelpDockerTitle => Lang.Text();
    public static string GuideHelpDocker(string turnOn, string restart, string advanced, string vm, string log) => Lang.Text([turnOn, restart, advanced, vm, log]);
    public static string GuideHelpDiskTitle => Lang.Text();
    public static string GuideHelpDisk => Lang.Text();
    public static string GuideHelpPrune(string advanced, string system, string prune) => Lang.Text([advanced, system, prune]);
    public static string GuideHelpFilesTitle => Lang.Text();
    public static string GuideHelpFiles(string edit, string more, string option) => Lang.Text([edit, more, option]);
}
