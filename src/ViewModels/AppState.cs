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
/// Hanya satu pekerjaan dalam satu waktu; selama IsBusy, semua tombol terkunci kecuali Batalkan.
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

    public AppState(AppConfig config, IDialogs dialogs)
    {
        Config = config;
        Dialogs = dialogs;
        Ssh = new SshClient(config);
        Qemu = new QemuService(config, Ssh);
        Docker = new DockerService(Ssh);
        System = new SystemService(Ssh);
        Tunnels = new TunnelService(config, Ssh);
        Sync = new SyncService(Ssh, Log) { Changed = () => OnUi(Config.Save) };
        status = new StatusService(config, Ssh, Qemu);
        events = new DockerEvents(Ssh, ContainersChanged);
        StatusText = "Siap";
    }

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
            // Satu kegagalan koneksi belum berarti VM bermasalah: tampilkan status baik terakhir dulu.
            misses = s.VmRunning && !s.SshOk ? misses + 1 : 0;
            WasOk = s.VmRunning && (WasOk || s.SshOk);
            if (!(watch && misses == 1 && Status.SshOk && !s.Panic))
                Status = s;
            Loaded = true;
            if (s.Problem != null && s.Problem != lastProblem)
                Log("Status VM belum terbaca: " + s.Problem);
            lastProblem = s.Problem;
            Observe(s, watch, !quick && !RetrySoon);
            if (s.DockerOk) // Docker yang sesaat tidak menjawab bukan alasan menutup port
                published = DockerPorts.Of(s.Containers);
            if (s.SshOk)
            {
                ShowPorts(await Task.Run(() => Tunnels.Ensure(published)));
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
                var open = ports.Where(p => p.Open).Select(p => p.Port).ToHashSet();
                if (await Web.Update(Status.Containers, open) && !Quitting)
                    RaiseRefreshed();
            }
        }
        catch (Exception e) { Log("Gagal mengenali port web: " + e.Message); }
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
            catch (Exception e) { Log("Gagal membaca status: " + e.Message); }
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
            var now = Ports.Where(p => ports.Contains(p.Port)).Select(p => p with { Open = p.Problem == null && listening.Contains(p.Port) }).ToList();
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
    public PowerPhase Power { get; set; }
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
    public string CommandWarning => ActiveCommands == 0 ? "" : "\n\n" + ActiveCommands + " perintah docker dari terminal masih berjalan dan akan terputus.";

    /// <summary>Menunggu sampai VM dan Docker siap; menyalakan VM jika mati. Proyek AutoStart tidak ikut dijalankan.</summary>
    public async Task EnsureVm(Action<string> info, CancellationToken ct)
    {
        if (!Loaded)
            await Refresh(false);
        for (bool told = false; ; await Task.Delay(200, ct))
        {
            ct.ThrowIfCancellationRequested();
            if (Power == PowerPhase.Stopping)
                throw new InvalidOperationException("VM sedang dimatikan. Tunggu sampai selesai, lalu ulangi perintahnya.");
            if (Power == PowerPhase.None && Status.SshOk && await Task.Run(() => Qemu.IsRunning))
                break;
            if (Power == PowerPhase.None && !IsBusy)
            {
                bool on = await Task.Run(() => Qemu.IsRunning);
                if (Power != PowerPhase.None || IsBusy)
                    continue; // pekerjaan lain dimulai selama pengecekan
                info(on ? "VM sudah menyala. Menunggu VM menjawab..." : "Menyalakan VM, biasanya sekitar satu menit...");
                Power = PowerPhase.Starting;
                try
                {
                    await Run(on ? "Menunggu VM" : "Menyalakan VM", c => Qemu.Start(Log, c));
                }
                finally { Power = PowerPhase.None; }
                if (!Status.SshOk)
                    throw new InvalidOperationException(StatusDetail);
                break;
            }
            if (!told)
                info("Menunggu VM siap...");
            told = true;
        }
        if (Status.DockerOk)
            return;
        info("Menunggu Docker di VM siap...");
        for (var limit = DateTime.UtcNow.AddMinutes(2); !Status.DockerOk; await Task.Delay(1000, ct))
        {
            if (DateTime.UtcNow > limit)
                throw new InvalidOperationException("Docker di VM belum merespons setelah 2 menit. Buka VM Control, lalu periksa halaman VM.");
            await Refresh(false);
        }
    }

    /// <summary>Dipakai di awal aksi yang butuh VM.</summary>
    public bool NeedVm()
    {
        if (Status.SshOk)
            return true;
        StatusText = "VM belum siap. Tekan Start dulu.";
        Log(StatusText);
        return false;
    }

    // ---------- jendela ----------

    [ObservableProperty] public partial bool WindowVisible { get; set; }

    // ---------- pekerjaan ----------

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsIdle))] public partial bool IsBusy { get; private set; }
    public bool IsIdle => !IsBusy;
    /// <summary>Tombol Batalkan ditampilkan.</summary>
    [ObservableProperty] public partial bool CanCancel { get; private set; }
    /// <summary>Panel progres di bawah ditampilkan.</summary>
    [ObservableProperty] public partial bool ShowJobLog { get; private set; }
    [ObservableProperty] public partial string StatusText { get; set; }
    [ObservableProperty] public partial string StatusDetail { get; private set; }

    /// <summary>Menjalankan satu pekerjaan, menampilkan progres dan kesalahannya.</summary>
    public async Task Run(string name, Func<CancellationToken, Task> work, bool cancellable = true, bool console = false)
    {
        if (IsBusy)
        {
            Log("Tunggu pekerjaan sebelumnya selesai.");
            return;
        }
        IsBusy = true;
        cancel = new CancellationTokenSource();
        CanCancel = cancellable;
        CancelCommand.NotifyCanExecuteChanged();
        JobLog.Set("");
        ShowJobLog = !console;
        StatusText = name + "...";
        string end = name + ": selesai";
        try
        {
            await work(cancel.Token);
            if (cancel.IsCancellationRequested)
                end = name + ": dibatalkan";
        }
        catch (Exception e)
        {
            end = name + ": gagal. " + e.Message;
            if (!WindowVisible)
                Notify(end);
        }
        try
        {
            await Refresh(false);
        }
        catch (Exception e) { Log("Gagal membaca status: " + e.Message); }
        IsBusy = false;
        CanCancel = false;
        ShowJobLog = false;
        StatusText = end.Split('\n')[0];
        StatusDetail = end;
        Log(end);
    }

    [RelayCommand(CanExecute = nameof(NotCancelled))]
    void Cancel()
    {
        StatusText = "Membatalkan..."; // sebelum Cancel(), karena pekerjaannya bisa langsung selesai di situ
        cancel.Cancel();
        CancelCommand.NotifyCanExecuteChanged();
    }
    bool NotCancelled() => IsBusy && cancel != null && !cancel.IsCancellationRequested;

    /// <summary>Setelah titik ini pekerjaan tidak bisa ditarik kembali.</summary>
    public void DisallowCancel(string text)
    {
        CanCancel = false;
        StatusText = text;
    }

    // ---------- proyek ----------

    public async Task Up(ProjectConfig p, ComposeCommand command, CancellationToken ct)
    {
        if (p.AutoSync)
            await SyncProject(p, false);
        if (ct.IsCancellationRequested)
            return;
        Log(p.Name + ": docker compose " + DockerService.Arguments(command) + ". Pertama kali bisa lama.");
        await Docker.Compose(p, command, LogOutput, ct);
    }

    public async Task SyncProject(ProjectConfig p, bool force)
    {
        var r = await Sync.Full(p, force);
        if (p.TwoWay)
            return; // sudah dicatat oleh sinkronisasinya
        Log(p.Name + ": " + r.Sent + " file dikirim ke VM.");
        if (r.Conflicts.Count > 0)
            Log(p.Name + ": " + r.Conflicts.Count + " file tidak ditimpa karena lebih baru di VM: " + string.Join(", ", r.Conflicts.Take(10)));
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
                Notify(files.Count + " file proyek " + p.Name + " dihapus di VM. Buka VM Control untuk memutuskan apakah versi Windows ikut dihapus.");
            reviewTold = files;
            return;
        }
        Sync.Answer(p, files, Dialogs.Ask(files.Count + " file proyek " + p.Name + " dihapus di VM, misalnya " + string.Join(", ", files.Take(3)) + ".\n\n" +
            "Hapus juga di Windows? Filenya dipindahkan ke folder cadangan dan disimpan 14 hari.\nPilih No untuk mengirimnya kembali ke VM."));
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
        Log("PERINGATAN: " + s);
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
            catch (Exception e) { Log("Kesalahan: " + e.Message); }
        }
    }

    public void Shutdown()
    {
        Quitting = true;
        events.Dispose();
        Sync.Dispose();
        Tunnels.Dispose();
        Ssh.Dispose();
    }
}
