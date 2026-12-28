using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public enum PowerPhase { None, Starting, Stopping }

/// <summary>
/// Keadaan yang dipakai bersama semua halaman: status VM, log aktivitas, dan pekerjaan yang sedang berjalan.
/// Hanya satu pekerjaan dalam satu waktu; selama IsBusy, perintah yang mengubah sesuatu terkunci, sedangkan halaman tetap bisa dibaca.
/// </summary>
public partial class AppState : ObservableObject
{
    readonly StatusService status;
    readonly Watchdog dog = new Watchdog();
    readonly SemaphoreSlim polling = new SemaphoreSlim(1, 1);
    readonly SynchronizationContext ui = SynchronizationContext.Current;
    readonly int uiThread = Environment.CurrentManagedThreadId;
    CancellationTokenSource cancel;
    int misses, hurried;
    string lastProblem;
    TaskCompletionSource hurry = new TaskCompletionSource();
    readonly DockerEvents events;
    List<PublishedPort> published = new List<PublishedPort>();

    public AppConfig Config { get; }
    public IDialogs Dialogs { get; }
    public SshClient Ssh { get; }
    public QemuService Qemu { get; }
    public DockerService Docker { get; }
    public SystemService System { get; }
    public TunnelService Tunnels { get; }
    public SyncService Sync { get; }
    public VmClock Clock { get; }
    public PortKeeper Keeper { get; }

    public AppState(AppConfig config, IDialogs dialogs)
    {
        Config = config;
        Dialogs = dialogs;
        Ssh = new SshClient(config);
        Ssh.Trouble += detail => Log(T.Details(detail));
        Qemu = new QemuService(config, Ssh);
        Docker = new DockerService(Ssh);
        Keeper = new PortKeeper(config, Ssh, () => Status);
        Docker.Ports = (p, creating) => CliPlan.SetOf(p) is ComposeSet set && Keeper.FileFor(p, set, creating) is PortFile file ? (file, set) : null;
        System = new SystemService(Ssh);
        Tunnels = new TunnelService(config, Ssh);
        Clock = new VmClock((script, root) => Ssh.Run(script, 15, root), Log);
        Sync = new SyncService(Ssh, Log) { Changed = () => OnUi(Config.Save), Ready = Clock.Ready };
        status = new StatusService(config, Ssh, Qemu);
        events = new DockerEvents(Ssh, ContainersChanged);
        StatusText = T.Ready;
        Failure = "";
        Lang.Changed += LanguageChanged;
    }

    /// <summary>Semua halaman menyusun ulang teksnya saat Refreshed.</summary>
    void LanguageChanged() => OnUi(() =>
    {
        if (!IsBusy)
            StatusText = T.Ready;
        RaiseRefreshed();
    });

    // ---------- status VM ----------

    public VmStatus Status { get; private set; } = new VmStatus();
    /// <summary>Status sudah pernah dibaca.</summary>
    public bool Loaded { get; private set; }
    /// <summary>VM pernah siap sejak dinyalakan: koneksi yang gagal berarti terputus, bukan sedang booting.</summary>
    public bool WasOk { get; private set; }
    public bool Quitting { get; private set; }

    /// <summary>Port yang dibuka, atau seharusnya dibuka, di laptop ini.</summary>
    public List<PortState> Ports { get; private set; } = new List<PortState>();

    /// <summary>Port mana yang bisa dibuka di browser.</summary>
    public WebProbe Web { get; } = new WebProbe();
    bool finding;

    /// <summary>Status atau daftar proyek berubah.</summary>
    public event Action Refreshed;
    public void RaiseRefreshed() => Refreshed?.Invoke();

    /// <summary>Kegagalan pertama sebelum VM pernah menjawab. Biasanya VM hanya sedang sibuk.</summary>
    bool RetrySoon => misses == 1 && !WasOk;
    /// <summary>Jeda sampai pengecekan berkala berikutnya, dalam milidetik.</summary>
    public int PollDelay => RetrySoon ? 1000 : WindowVisible ? 10000 : 30000;

    public void ShowStatus(VmStatus s)
    {
        Status = s;
        Loaded = true;
        RaiseRefreshed();
    }

    static bool Missed(VmStatus s) => s.VmRunning && !(s.SshOk && s.DockerOk);

    /// <summary>
    /// Satu jawaban yang terlambat belum berarti VM atau Docker bermasalah: status baik terakhir tetap ditampilkan.
    /// Tanpa ini, daftar container yang kosong membuat semua proyek tampak berhenti saat VM sedang sibuk.
    /// </summary>
    internal static bool StillGood(VmStatus last, VmStatus now) => Missed(now) && !now.Panic && (now.SshOk ? last.DockerOk : last.SshOk);

    /// <param name="watch">true untuk pengecekan berkala, false setelah aksi pengguna.</param>
    /// <param name="quick">true untuk pembaruan yang ditunggu: alamat aplikasi tidak dicek ulang.</param>
    public async Task Refresh(bool watch, bool quick = false)
    {
        if (quick)
        {
            hurried++;
            hurry.TrySetResult(); // pengecekan yang sedang berjalan tidak menunggu alamat yang lambat
        }
        await polling.WaitAsync();
        if (quick)
            hurried--;
        try
        {
            hurry = new TaskCompletionSource();
            if (quick || hurried > 0)
                hurry.SetResult();
            var s = await status.Get(Status, hurry.Task);
            if (Quitting || quick && watch && !s.SshOk)
                return;
            if (watch && IsBusy)
                return; // aksi dimulai di tengah pengecekan
            misses = Missed(s) ? misses + 1 : 0;
            WasOk = s.VmRunning && (WasOk || s.SshOk);
            if (!(watch && misses == 1 && StillGood(Status, s)))
                Status = s;
            Loaded = true;
            if (s.Problem != null && s.Problem != lastProblem)
                Log(T.StatusProblem(s.Problem));
            lastProblem = s.Problem;
            Observe(s, watch, !quick && !RetrySoon);
            if (s.DockerOk) // Docker yang sesaat tidak menjawab bukan alasan menutup port
            {
                published = DockerPorts.Of(s.Containers);
                published.AddRange(s.Apps.Where(a => Config.Projects.Any(p => p.Owns(a.Dir))).Select(a => a.Port).DistinctBy(a => a.Port).Where(a => published.All(p => p.Port != a.Port)).ToList());
                if (Keeper.Observe(s))
                    Config.Save();
            }
            if (s.SshOk)
            {
                var owners = published.ToDictionary(p => p.Port, p => OwnerOf(p.Port)); // dibaca di thread tampilan
                ShowPorts(await Task.Run(() => Tunnels.Ensure(published, owners.GetValueOrDefault)));
                await Task.Run(events.Ensure);
            }
            RaiseRefreshed();
            if (s.DockerOk)
                _ = FindWeb(); // tidak ditunggu: aplikasi yang baru menyala bisa lama menjawab
        }
        finally { polling.Release(); }
    }

    /// <summary>Mengenali port web yang baru terbuka, lalu menampilkannya.</summary>
    internal async Task FindWeb()
    {
        if (finding)
            return;
        finding = true;
        try
        {
            using (var limit = new CancellationTokenSource(5000))
            {
                var ports = await WaitPorts(Ports.Select(p => p.Port).ToHashSet(), limit.Token);
                var open = ports.Where(p => p.Open).ToDictionary(p => p.Port, p => p.Local);
                if (await Web.Update(Status.Containers, open, Status.Apps) && !Quitting)
                    RaiseRefreshed();
            }
        }
        catch (Exception e) { Log(T.WebPortsFailed(e.Message)); }
        finally { finding = false; }
    }

    Task ContainersChanged()
    {
        var done = new TaskCompletionSource();
        OnUi(async () =>
        {
            try
            {
                if (!Quitting && !IsBusy) // pekerjaan yang berjalan memperbarui statusnya sendiri
                    await Refresh(true, true);
            }
            catch (Exception e) { Log(T.StatusFailed(e.Message)); }
            done.SetResult();
        });
        return done.Task;
    }

    /// <summary>Keadaan port ini setelah semuanya terbuka atau bermasalah, atau setelah waktunya habis.</summary>
    public async Task<List<PortState>> WaitPorts(ICollection<int> ports, CancellationToken limit)
    {
        while (true)
        {
            var listening = await Task.Run(TunnelService.Listening);
            var now = Ports.Where(p => ports.Contains(p.Port)).Select(p => p with { Open = p.Problem == null && listening.Contains(p.Local) }).ToList();
            if (limit.IsCancellationRequested || now.All(p => p.Open || p.Problem != null))
                return now;
            await Task.Delay(100);
        }
    }

    internal void ShowPorts(List<PortState> ports)
    {
        foreach (var p in ports.Where(p => p.Problem != null && Ports.All(o => o.Problem != p.Problem)))
            Log(p.Problem);
        Ports = ports;
        RememberPorts();
    }

    /// <summary>Proyek yang container-nya membuka port VM ini, atau yang menyebut port ini di setelannya.</summary>
    public ProjectConfig OwnerOf(int vmPort)
    {
        var c = Status.Containers.FirstOrDefault(c => c.Running && DockerPorts.Parse(c.Ports).Any(p => p.Port == vmPort));
        var dir = c?.WorkingDir ?? Status.Apps.FirstOrDefault(a => a.Port.Port == vmPort).Dir;
        return dir != null && Config.Projects.FirstOrDefault(p => p.Owns(dir)) is ProjectConfig owner ? owner : c != null ? null : Config.Projects.LastOrDefault(p => p.WebLinks(x => x).Any(l => l.Key == vmPort));
    }

    /// <summary>Port aplikasi proyek ini yang berjalan langsung di VM, tanpa container.</summary>
    public List<int> AppPorts(ProjectConfig p) => Status.Apps.Where(a => p.Owns(a.Dir)).Select(a => a.Port.Port).Distinct().Order().ToList();

    /// <summary>Port di Windows untuk port VM ini.</summary>
    public int LocalPort(int vmPort) => Ports.FirstOrDefault(p => p.Port == vmPort)?.Local ?? OwnerOf(vmPort)?.LocalPort(vmPort) ?? vmPort;

    /// <summary>Port pengganti tetap dipakai besok, supaya bookmark tidak berganti isi.</summary>
    void RememberPorts()
    {
        bool changed = false;
        foreach (var p in Ports.Where(p => p.Problem == null))
        {
            var owner = OwnerOf(p.Port);
            if (owner == null || owner.FixedPorts || owner.PortMap.GetValueOrDefault(p.Port, 0) == (p.Local == p.Port ? 0 : p.Local))
                continue;
            var map = new Dictionary<int, int>(owner.PortMap);
            map.Remove(p.Port);
            if (p.Local != p.Port)
            {
                map[p.Port] = p.Local;
                if (p.Holder != null)
                    Log(T.PortMoved(p.Port, p.Holder, owner.Name, p.Local));
            }
            owner.PortMap = map;
            changed = true;
        }
        if (changed)
            Config.Save();
    }

    /// <summary>Melaporkan perubahan yang tidak disengaja. Selama terminal menjalankan down atau stop, container yang hilang memang disengaja.</summary>
    public void Observe(VmStatus s, bool watch, bool timed = true)
    {
        if (watch && changing == 0)
            foreach (var m in dog.Check(s, timed))
                Notify(m);
        else
            dog.Reset(s);
    }

    // ---------- perintah terminal ----------

    int changing;
    /// <summary>Diisi selama VM dinyalakan atau dimatikan.</summary>
    public PowerPhase Power
    {
        get => power;
        set
        {
            if (power == value)
                return;
            power = value;
            RaiseRefreshed(); // judul di atas menyebut Docker sedang dinyalakan atau dimatikan
        }
    }
    PowerPhase power;
    /// <summary>Penyiapan sedang berjalan.</summary>
    public bool SettingUp { get; set; }
    /// <summary>Perintah terminal yang sedang berjalan.</summary>
    public int ActiveCommands { get; private set; }

    sealed class Running : IDisposable
    {
        public Action End;
        public void Dispose() => End();
    }

    /// <param name="changes">Perintahnya bisa menghentikan atau menghapus container.</param>
    public IDisposable BeginCommand(bool changes)
    {
        ActiveCommands++;
        if (changes)
            changing++;
        return new Running
        {
            End = () =>
            {
                ActiveCommands--;
                if (changes)
                    changing--;
            }
        };
    }

    /// <summary>Kalimat tambahan untuk pertanyaan yang akan memutus terminal. Kosong jika tidak ada yang berjalan.</summary>
    public string CommandWarning => ActiveCommands == 0 ? "" : "\n\n" + T.CommandsRunning(ActiveCommands);

    /// <summary>Menunggu sampai VM dan Docker siap; menyalakan VM jika mati. Proyek AutoStart tidak ikut dijalankan.</summary>
    public async Task EnsureVm(Action<string> info, CancellationToken ct)
    {
        // Juga setelah penyiapan dibatalkan: VM yang setengah jadi bisa masih menyala.
        if (SetupService.Needed(Config))
            throw new InvalidOperationException(SettingUp ? T.SetupRunning : T.SetupFirst);
        if (!Loaded)
            await Refresh(false);
        for (bool told = false; ; await Task.Delay(200, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (Power == PowerPhase.Stopping)
                throw new InvalidOperationException(T.VmShuttingDown);
            if (Power == PowerPhase.None && Status.SshOk && await Task.Run(() => Qemu.IsRunning))
                break;
            if (Power == PowerPhase.None && !IsBusy)
            {
                bool on = await Task.Run(() => Qemu.IsRunning);
                if (Power != PowerPhase.None || IsBusy)
                    continue; // pekerjaan lain dimulai selama pengecekan
                info(on ? T.VmOnWaiting : T.TurningOnVmHint);
                Power = PowerPhase.Starting;
                try
                {
                    await Run(on ? T.WaitingForVm : T.TurningOnDocker, c => Qemu.Start(Log, c));
                }
                finally { Power = PowerPhase.None; }
                if (!Status.SshOk)
                    throw new InvalidOperationException(StatusDetail);
                break;
            }
            if (!told)
                info(T.WaitingVmReady);
            told = true;
        }
        if (Status.DockerOk)
            return;
        info(T.WaitingDockerReady);
        for (var limit = DateTime.UtcNow.AddMinutes(2); !Status.DockerOk; await Task.Delay(1000, ct))
        {
            if (DateTime.UtcNow > limit)
                throw new InvalidOperationException(T.DockerNotAnswering);
            await Refresh(false);
        }
    }

    /// <summary>Dipakai di awal aksi yang butuh VM.</summary>
    public bool NeedVm()
    {
        if (Status.SshOk)
            return true;
        StatusText = T.PressStartFirst;
        Log(StatusText);
        return false;
    }

    // ---------- jendela ----------

    [ObservableProperty] public partial bool WindowVisible { get; set; }

    // ---------- pekerjaan ----------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle), nameof(BarText), nameof(HasDetails), nameof(DetailsVisible))] public partial bool IsBusy { get; private set; }
    public bool IsIdle => !IsBusy;

    /// <summary>Tombolnya membaca ulang CanExecute saat pekerjaan dimulai dan selesai. CanExecute-nya sendiri yang memeriksa IsIdle.</summary>
    public void LockWhileBusy(params IRelayCommand[] commands) => PropertyChanged += (s, e) =>
    {
        if (e.PropertyName != nameof(IsIdle))
            return;
        foreach (var command in commands)
            command.NotifyCanExecuteChanged();
    };

    /// <summary>Tombol Batal ditampilkan.</summary>
    [ObservableProperty] public partial bool CanCancel { get; private set; }
    [ObservableProperty, NotifyPropertyChangedFor(nameof(BarText))] public partial string StatusText { get; set; }
    /// <summary>Tulisan di bilah bawah. Pesan lain, misalnya baris disalin, tidak menghilangkan nama pekerjaannya.</summary>
    public string BarText => !IsBusy && Failure.Length > 0 && StatusText == FirstLine(Failure) ? "" : !IsBusy || StatusText == jobText ? StatusText : jobText + "  ·  " + StatusText;
    string jobText = "";

    /// <summary>Pesan kegagalan terakhir. Tetap ada sampai ditutup atau pekerjaan berikutnya dimulai. Kosong jika tidak ada.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasDetails), nameof(DetailsVisible), nameof(BarText))] public partial string Failure { get; private set; }
    /// <summary>Kegagalan di luar pekerjaan. Pesan dari pekerjaannya sendiri, yang lebih rinci, tidak ditimpa.</summary>
    public void Fail(string name, string message)
    {
        if (Failure.Length > 0)
            return;
        Failure = T.JobFailed(name, message);
        StatusText = FirstLine(Failure);
        Log(Failure);
        if (!WindowVisible)
            Notify(Failure);
    }

    /// <summary>Jumlah pekerjaan yang dibatalkan sejak aplikasi dibuka.</summary>
    public int Cancelled { get; private set; }
    static string FirstLine(string text) => text.Split('\n')[0];

    [RelayCommand]
    void DismissFailure()
    {
        if (StatusText == FirstLine(Failure))
            StatusText = T.Ready;
        Failure = "";
    }

    /// <summary>Pilihan pengguna: keluaran pekerjaan ditampilkan.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(DetailsVisible))] public partial bool ShowDetails { get; private set; }
    [RelayCommand] void ToggleDetails() => ShowDetails = !ShowDetails;
    /// <summary>Ada keluaran untuk dibuka. Keluaran perintah Konsol sudah tampil di halamannya sendiri.</summary>
    public bool HasDetails => !inConsole && (IsBusy || Failure.Length > 0);
    public bool DetailsVisible => ShowDetails && HasDetails;
    bool inConsole;

    [ObservableProperty] public partial string StatusDetail { get; private set; }

    /// <summary>Menjalankan satu pekerjaan, menampilkan progres dan kesalahannya.</summary>
    public async Task Run(string name, Func<CancellationToken, Task> work, bool cancellable = true, bool console = false)
    {
        if (IsBusy)
        {
            Log(T.WaitForJob);
            return;
        }
        inConsole = console;
        Failure = "";
        SayJob(T.JobRunning(name));
        IsBusy = true;
        cancel = new CancellationTokenSource();
        CanCancel = cancellable;
        CancelCommand.NotifyCanExecuteChanged();
        JobLog.Set("");
        string end = T.JobDone(name);
        try
        {
            await work(cancel.Token);
            if (cancel.IsCancellationRequested)
                end = T.JobCancelled(name);
        }
        catch (Exception e) when (cancel.IsCancellationRequested)
        {
            end = T.JobCancelled(name);
            if (e is not OperationCanceledException)
                Log(e.Message);
        }
        catch (Exception e)
        {
            end = T.JobFailed(name, e.Message);
            if (e is ExplainedException known)
                Log(T.Details(known.Detail));
            Failure = end;
            if (!WindowVisible)
                Notify(end);
        }
        try
        {
            await Refresh(false);
        }
        catch (Exception e) { Log(T.StatusFailed(e.Message)); }
        if (cancel.IsCancellationRequested)
            Cancelled++;
        IsBusy = false;
        CanCancel = false;
        StatusText = FirstLine(end);
        StatusDetail = end;
        Log(end);
    }

    [RelayCommand(CanExecute = nameof(NotCancelled))]
    void Cancel()
    {
        SayJob(T.Cancelling); // sebelum Cancel(), karena pekerjaannya bisa langsung selesai di situ
        cancel.Cancel();
        CancelCommand.NotifyCanExecuteChanged();
    }
    bool NotCancelled() => IsBusy && cancel != null && !cancel.IsCancellationRequested;

    /// <summary>Setelah titik ini pekerjaan tidak bisa ditarik kembali.</summary>
    public void DisallowCancel(string text)
    {
        CanCancel = false;
        SayJob(text);
    }

    void SayJob(string text)
    {
        jobText = text;
        StatusText = text;
    }

    // ---------- proyek ----------

    public async Task Up(ProjectConfig p, ComposeCommand command, CancellationToken ct)
    {
        if (p.AutoSync)
            await SyncProject(p, false);
        if (ct.IsCancellationRequested)
            return;
        await Keeper.Prepare(p, CliPlan.SetOf(p), Log, ct);
        Log(T.FirstTimeSlow(p.Name, DockerService.Arguments(command)));
        await Docker.Compose(p, command, LogOutput, ct);
        Sync.PackagesSoon(p);
    }

    public async Task SyncProject(ProjectConfig p, bool force)
    {
        var r = await Sync.Full(p, force);
        if (p.TwoWay)
            return; // sudah dicatat oleh sinkronisasinya
        Log(T.FilesSent(p.Name, r.Sent));
        if (r.Conflicts.Count > 0)
            Log(T.NotOverwritten(p.Name, r.Conflicts.Count, string.Join(", ", r.Conflicts.Take(10))));
    }

    /// <summary>Banyak file dihapus di VM: hanya pengguna yang tahu apakah itu disengaja.</summary>
    public void ReviewDeletes(ProjectConfig p)
    {
        var files = Sync.Waiting(p);
        if (files.Count == 0)
            return;
        if (!WindowVisible)
        {
            if (reviewTold != files)
                Notify(T.DeletedInVmNotice(files.Count, p.Name));
            reviewTold = files;
            return;
        }
        Sync.Answer(p, files, Dialogs.Ask(T.AskDeleteInWindows(files.Count, p.Name, string.Join(", ", files.Take(3))), T.DeleteInWindows, T.SendBackToVm, true));
    }
    IReadOnlyList<string> reviewTold;

    public List<ContainerInfo> ContainersOf(ProjectConfig p) =>
        Status.Containers.Where(c => p.Owns(c.WorkingDir)).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();

    // ---------- log ----------

    public TextLog Activity { get; } = new TextLog();
    public TextLog JobLog { get; } = new TextLog();
    public string LogFile => Path.Combine(Config.DataDir, "app.log");

    /// <summary>Menjalankan aksi di thread tampilan. Boleh dipanggil dari thread mana pun.</summary>
    public void OnUi(Action action)
    {
        if (ui == null || Environment.CurrentManagedThreadId == uiThread)
            action();
        else
            ui.Post(_ => action(), null);
    }

    public void Log(string s) => OnUi(() => Write(s));

    /// <summary>Keluaran perintah VM, menjorok di Aktivitas.</summary>
    public void LogOutput(string line) => Log("  " + line);

    void Write(string s)
    {
        var line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
        Activity.Append(line);
        if (IsBusy)
            JobLog.Append(line);
        try
        {
            var f = new FileInfo(LogFile);
            if (f.Exists && f.Length > 5000000)
                f.Delete();
            File.AppendAllText(f.FullName, DateTime.Now.ToString("yyyy-MM-dd ") + line + "\r\n", Encoding.UTF8);
        }
        catch (IOException) { }
    }

    public void Notify(string s)
    {
        Log(T.Warning(s));
        if (Config.Notify)
            Dialogs.Notify(s);
    }

    // ---------- lain-lain ----------

    /// <summary>Memanggil aksi berkala di thread tampilan sampai aplikasi keluar.</summary>
    public async void Every(int milliseconds, Action tick)
    {
        while (!Quitting)
        {
            await Task.Delay(milliseconds);
            try
            {
                if (!Quitting)
                    tick();
            }
            catch (Exception e) { Log(T.Error(e.Message)); }
        }
    }

    public void Shutdown()
    {
        Quitting = true;
        Lang.Changed -= LanguageChanged;
        events.Dispose();
        Sync.Dispose();
        Tunnels.Dispose();
        Ssh.Dispose();
    }
}
