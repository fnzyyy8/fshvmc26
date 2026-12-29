using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <param name="Command">null untuk paragraf.</param>
/// <param name="IsHeading">Judul kecil di dalam satu bagian.</param>
public record GuideBlock(string Text, string Command, bool IsHeading = false);

public record GuideSection(string Key, string Title, List<GuideBlock> Blocks);

/// <summary>Halaman Panduan. Bisa dibaca kapan saja, termasuk sebelum Docker disiapkan.</summary>
public partial class GuideViewModel : PageViewModel
{
    public const string Start = "mulai", Help = "masalah";
    Language shownIn = Lang.Current;

    public GuideViewModel(AppState app) : base(app)
    {
        Sections = Build();
        Selected = Sections[0];
        Check = ct => new LaptopCheck(app.Config.QemuDir, File.Exists(app.Qemu.QemuExe) ? app.Qemu.QemuExe : Path.Combine(AppContext.BaseDirectory, "qemu", Path.GetFileName(app.Qemu.QemuExe))).Run(ct);
        app.Refreshed += () =>
        {
            if (shownIn == Lang.Current)
                return;
            shownIn = Lang.Current;
            var key = Selected?.Key ?? Start; // daftar yang diganti mengosongkan pilihannya
            Sections = Build();
            Open(key);
        };
    }

    [ObservableProperty] public partial List<GuideSection> Sections { get; private set; }
    [ObservableProperty] public partial GuideSection Selected { get; set; }

    public void Open(string key) => Selected = Sections.First(s => s.Key == key);

    [RelayCommand]
    void Copy(string command) => app.StatusText = app.Dialogs.Copy(command) ? T.CommandCopied : T.ClipboardBusy;

    // ---------- laporan diagnosa ----------

    // Diganti oleh tes.
    internal Func<CancellationToken, Task<List<CheckResult>>> Check;

    /// <summary>Ada di Panduan karena halaman ini juga bisa dibuka sebelum Docker disiapkan, dan selama pekerjaan berjalan.</summary>
    [RelayCommand]
    async Task MakeReport()
    {
        app.StatusText = T.MakingReport;
        List<CheckResult> checks;
        try
        {
            checks = await Check(CancellationToken.None);
        }
        catch (Exception e) { checks = [new CheckResult("VM Control", false, false, e.Message)]; }
        try
        {
            var state = StatusHead.Of(app.Status, app.Loaded, app.WasOk, app.Power, app.Config.Projects);
            var files = await Task.Run(() => new DiagnosticReport(app.Config).Files(app, state.Title + ". " + state.Detail, checks));
            app.StatusText = T.Ready;
            if (!app.Dialogs.Ask(T.AskReport(string.Join("\n", files.Select(f => f.Name + "  (" + (f.Text.Length / 1024 + 1) + " KB)"))), T.SaveReport))
                return;
            var path = app.Dialogs.PickSaveFile("vm-control-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".zip");
            if (path == null)
                return;
            await Task.Run(() => DiagnosticReport.Save(path, files));
            app.StatusText = T.ReportSaved(path);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { app.StatusText = T.ReportNotSaved(e.Message); }
    }

    static GuideBlock Say(string text) => new GuideBlock(text, null);
    static GuideBlock Title(string text) => new GuideBlock(text, null, true);
    static GuideBlock Run(string command) => new GuideBlock(null, command);

    // Nama tombol dan halaman diambil dari teksnya sendiri, supaya Panduan tidak tertinggal saat namanya berganti.
    static List<GuideSection> Build() => new List<GuideSection>
    {
        new GuideSection(Start, T.GuideStart, [
            Say(T.GuideStartTerminal),
            Say(T.GuideStartRegister), Run("vmc init"),
            Say(T.GuideStartRun), Run("vmc docker compose up -d"),
            Say(T.GuideStartWait),
            Say(T.GuideStartOpen(T.Projects)),
            Say(T.GuideStartUnknown(T.Settings, T.DockerCommandLabel))]),
        new GuideSection("harian", T.GuideDaily, [
            Say(T.GuideDailyWhere(T.Projects)),
            Say(T.GuideDailyLog), Run("vmc docker compose logs -f"),
            Say(T.GuideDailyStop), Run("vmc docker compose stop"),
            Say(T.GuideDailyShell), Run("vmc bash"),
            Say(T.GuideDailyEdit),
            Say(T.GuideDailyClose)]),
        new GuideSection("github", T.GuideGit, [
            Say(T.GuideGitPull),
            Say(T.GuideGitBuild), Run("vmc docker compose up -d --build"),
            Say(T.GuideGitMigrate), Run("vmc php artisan migrate"),
            Say(T.GuideGitEndings), Run("*.sh text eol=lf")]),
        new GuideSection("berbeda", T.GuideDiffer, [
            Title(T.GuideDifferWhyTitle), Say(T.GuideDifferWhy),
            Title(T.GuideDifferSpeedTitle), Say(T.GuideDifferSpeed),
            Title(T.GuideDifferNetworkTitle), Say(T.GuideDifferNetwork),
            Title(T.GuideDifferFoldersTitle), Say(T.GuideDifferFolders(T.CopyDependencies)),
            Title(T.GuideDifferLoginTitle), Say(T.GuideDifferLogin)]),
        new GuideSection(Help, T.GuideHelp, [
            Title(T.GuideHelpPortTitle), Say(T.GuideHelpPort),
            Title(T.GuideHelpDockerTitle), Say(T.GuideHelpDocker(T.TurnOn, T.TurnOnAgain, T.Advanced, T.Vm, T.SystemLog)),
            Title(T.GuideHelpDiskTitle), Say(T.GuideHelpDisk), Run("vmc docker system df"), Say(T.GuideHelpPrune(T.Advanced, T.System, T.PruneDocker)),
            Title(T.GuideHelpFilesTitle), Say(T.GuideHelpFiles(T.Edit, T.MoreSettings, T.TwoWay)),
            Title(T.GuideHelpReportTitle), Say(T.GuideHelpReport(T.MakeReport))])
    };
}
