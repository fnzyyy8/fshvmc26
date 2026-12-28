using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public enum SetupState { Fresh, Running, Failed, Unfinished, Done }
public enum RowState { Waiting, Now, Done, Failed, Paused }

/// <summary>Satu langkah di layar. Bisa mencakup lebih dari satu SetupStep.</summary>
public partial class SetupRow(Func<string> title, params SetupStep[] steps) : ObservableObject
{
    public string Title => title();
    [ObservableProperty] public partial RowState State { get; set; }
    /// <summary>Persen unduhan, atau sudah berapa menit.</summary>
    [ObservableProperty] public partial string Note { get; set; } = "";

    public bool Has(SetupStep step) => steps.Contains(step);
    public void RefreshTitle() => OnPropertyChanged(nameof(Title));
}

/// <summary>Halaman Siapkan. Hanya dibuat selama VM belum ada atau penyiapannya belum selesai.</summary>
public partial class SetupViewModel : PageViewModel
{
    DateTime since;
    readonly List<string> warnings = new List<string>();

    // Diganti oleh tes.
    internal Func<IProgress<(SetupStep Step, string Text)>, CancellationToken, Task> Work;
    internal Func<DateTime> Now = () => DateTime.UtcNow;

    public SetupViewModel(AppState app, Func<IProgress<(SetupStep Step, string Text)>, CancellationToken, Task> run) : base(app)
    {
        Work = run;
        Rows = new List<SetupRow>
        {
            new SetupRow(() => T.StepCheck, SetupStep.Check),
            new SetupRow(() => T.StepDownload, SetupStep.Download),
            new SetupRow(() => T.StepPrepare, SetupStep.Disk, SetupStep.Identity),
            new SetupRow(() => T.StepBoot, SetupStep.Boot),
            new SetupRow(() => T.StepInstall, SetupStep.Install),
            new SetupRow(() => T.StepVerify, SetupStep.Verify),
            new SetupRow(() => T.StepCommand, SetupStep.Command)
        };
        Problem = Warning = "";
        if (Interrupted() is SetupStep step)
        {
            Reach(step);
            Current.State = RowState.Paused;
            State = SetupState.Unfinished;
        }
        app.Refreshed += RefreshTexts;
        app.PropertyChanged += (s, e) => { if (e.PropertyName == nameof(AppState.ShowDetails)) OnPropertyChanged(nameof(DetailsText)); };
        LockWhileBusy(RunCommand);
    }

    public AppState App => app;
    /// <summary>Pilihan bahasa di halaman ini sama dengan yang ada di Setelan.</summary>
    public SettingsViewModel Settings { get; init; }

    /// <summary>Tercentang sejak awal, tetapi baru dipasang saat Selesai ditekan.</summary>
    [ObservableProperty] public partial bool StartDocker { get; set; } = true;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsFresh), nameof(IsRunning), nameof(IsUnfinished), nameof(IsDone), nameof(ShowRows), nameof(ShowRun), nameof(RunText), nameof(MissingDisk)), NotifyCanExecuteChangedFor(nameof(RunCommand))]
    public partial SetupState State { get; private set; }
    public List<SetupRow> Rows { get; }
    /// <summary>Pesan kegagalan yang utuh. Kosong jika tidak ada.</summary>
    [ObservableProperty] public partial string Problem { get; private set; }
    [ObservableProperty] public partial string Warning { get; private set; }
    /// <summary>Pengguna lama yang disknya tidak ditemukan tidak boleh mengira datanya hilang.</summary>
    public string MissingDisk => State is SetupState.Running or SetupState.Done || app.Config.Projects.Count == 0 || File.Exists(app.Qemu.Disk) ? "" : T.OldDiskMissing(Path.GetDirectoryName(app.Qemu.Disk));

    public bool IsFresh => State == SetupState.Fresh;
    public bool IsRunning => State == SetupState.Running;
    public bool IsUnfinished => State == SetupState.Unfinished;
    public bool IsDone => State == SetupState.Done;
    public bool ShowRows => !IsFresh && !IsDone;
    public bool ShowRun => !IsRunning && !IsDone;
    public string RunText => State switch { SetupState.Failed => T.TryAgain, SetupState.Unfinished => T.Continue, _ => T.SetUp };
    public string DetailsText => app.ShowDetails ? T.HideOutput : T.ShowOutput;
    public string StartLine => "vmc docker compose up -d";

    /// <summary>Selesai ditekan setelah penyiapan berhasil.</summary>
    public event Action Finished;

    /// <summary>Buka Panduan ditekan.</summary>
    public event Action GuideAsked;

    SetupRow Current => Rows.FirstOrDefault(r => r.State is RowState.Now or RowState.Failed or RowState.Paused);

    /// <summary>Langkah tempat penyiapan terakhir terputus, atau null jika belum pernah dimulai.</summary>
    SetupStep? Interrupted()
    {
        if (File.Exists(app.Qemu.SetupMarker))
            return File.Exists(app.Qemu.Disk) ? SetupStep.Boot : SetupStep.Disk;
        var cache = Path.Combine(app.Config.DataDir, "cache");
        return Directory.Exists(cache) && Directory.EnumerateFiles(cache, "*.sebagian").Any() ? SetupStep.Download : null;
    }

    void RefreshTexts()
    {
        foreach (var row in Rows)
            row.RefreshTitle();
        OnPropertyChanged(nameof(RunText));
        OnPropertyChanged(nameof(DetailsText));
        OnPropertyChanged(nameof(MissingDisk));
        Tick();
    }

    /// <summary>Menandai langkah ini sedang berjalan dan semua sebelumnya selesai.</summary>
    /// <returns>false jika langkahnya memang sedang berjalan.</returns>
    bool Reach(SetupStep step)
    {
        int at = Rows.FindIndex(r => r.Has(step));
        if (Rows[at].State == RowState.Now)
            return false;
        for (int i = 0; i < Rows.Count; i++)
        {
            Rows[i].State = i < at ? RowState.Done : i == at ? RowState.Now : RowState.Waiting;
            Rows[i].Note = "";
        }
        since = Now();
        return true;
    }

    void Report(SetupStep step, string text)
    {
        if (!IsRunning)
            return;
        app.LogOutput(text);
        bool title = Reach(step);
        if (step == SetupStep.Check && !title) // setelah judulnya, langkah ini hanya melaporkan yang kurang
        {
            warnings.Add(text);
            Warning = string.Join("\n", warnings);
        }
        if (step == SetupStep.Download && Regex.Match(text, @"\d+%") is { Success: true } percent)
            Current.Note = percent.Value;
    }

    /// <summary>Lamanya langkah yang sedang berjalan. Unduhan sudah menampilkan persennya.</summary>
    internal void Tick()
    {
        if (!IsRunning || Current == null || Current.Has(SetupStep.Download))
            return;
        int minutes = (int)(Now() - since).TotalMinutes;
        Current.Note = minutes == 0 ? "" : T.Minutes(minutes);
    }

    async void Clock()
    {
        while (IsRunning && !app.Quitting)
        {
            Tick();
            await Task.Delay(5000);
        }
    }

    sealed class Reports(Action<SetupStep, string> on) : IProgress<(SetupStep Step, string Text)>
    {
        public void Report((SetupStep Step, string Text) x) => on(x.Step, x.Text);
    }

    [RelayCommand(CanExecute = nameof(CanRun))]
    async Task Run()
    {
        if (app.IsBusy)
            return;
        Problem = Warning = "";
        warnings.Clear();
        foreach (var row in Rows)
        {
            row.State = RowState.Waiting;
            row.Note = "";
        }
        State = SetupState.Running;
        app.SettingUp = true;
        app.Power = PowerPhase.Starting;
        Clock();
        bool done = false;
        string problem = null;
        await app.Run(T.SettingUp, async ct =>
        {
            try
            {
                await Work(new Reports((step, text) => app.OnUi(() => Report(step, text))), ct);
                done = true;
            }
            catch (Exception e) when (!ct.IsCancellationRequested)
            {
                problem = e.Message;
                throw;
            }
        });
        if (Current is SetupRow now && !done)
        {
            now.State = problem == null ? RowState.Paused : RowState.Failed;
            now.Note = "";
        }
        if (done)
            foreach (var row in Rows)
            {
                row.State = RowState.Done;
                row.Note = "";
            }
        Problem = problem ?? "";
        // Yang menghentikan penyiapan sudah ada di Problem.
        Warning = string.Join("\n", warnings.Where(w => !Problem.Contains(w)));
        State = done ? SetupState.Done : problem == null ? SetupState.Unfinished : SetupState.Failed;
        app.SettingUp = false;
        app.Power = PowerPhase.None;
        if (done && !app.WindowVisible && app.Config.Notify)
            app.Dialogs.Notify(T.DockerIsReady + " " + T.SetupDoneHint, true);
    }
    bool CanRun() => IsIdle && !IsDone;

    [RelayCommand]
    void CopyStart() => app.StatusText = app.Dialogs.Copy(StartLine) ? T.CommandCopied : T.ClipboardBusy;

    [RelayCommand]
    void OpenGuide() => GuideAsked?.Invoke();

    [RelayCommand]
    void Finish()
    {
        if (StartDocker && Settings != null)
            Settings.StartDocker = true;
        Finished?.Invoke();
    }
}
