using System.Collections.Generic;
using System.Linq;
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

    static GuideBlock Say(string text) => new GuideBlock(text, null);
    static GuideBlock Title(string text) => new GuideBlock(text, null, true);
    static GuideBlock Run(string command) => new GuideBlock(null, command);

    // Nama tombol dan halaman diambil dari teksnya sendiri, supaya Panduan tidak tertinggal saat namanya berganti.
    static List<GuideSection> Build() => new List<GuideSection>
    {
        new GuideSection(Start, T.GuideStart, [
            Say(T.GuideStartTerminal),
            Say(T.GuideStartRun), Run("docker compose up -d"),
            Say(T.GuideStartWait),
            Say(T.GuideStartOpen(T.Projects)),
            Say(T.GuideStartUnknown(T.Settings, T.DockerCommandLabel))]),
        new GuideSection("harian", T.GuideDaily, [
            Say(T.GuideDailyWhere(T.Projects)),
            Say(T.GuideDailyLog), Run("docker compose logs -f"),
            Say(T.GuideDailyStop), Run("docker compose stop"),
            Say(T.GuideDailyShell), Run("docker compose exec app bash"),
            Say(T.GuideDailyEdit),
            Say(T.GuideDailyClose)]),
        new GuideSection("github", T.GuideGit, [
            Say(T.GuideGitPull),
            Say(T.GuideGitBuild), Run("docker compose up -d --build"),
            Say(T.GuideGitMigrate), Run("docker compose exec app php artisan migrate"),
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
            Title(T.GuideHelpDiskTitle), Say(T.GuideHelpDisk), Run("docker system df"), Say(T.GuideHelpPrune(T.Advanced, T.System, T.PruneDocker)),
            Title(T.GuideHelpFilesTitle), Say(T.GuideHelpFiles(T.Edit, T.MoreSettings, T.TwoWay))])
    };
}
