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
    int misses;
    string blockedPorts = "";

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
        Sync = new SyncService(Ssh, Log);
        status = new StatusService(config, Ssh, Qemu);
        StatusText = "Siap";
    }

    // ---------- status VM ----------

    public VmStatus Status { get; private set; } = new VmStatus();
    /// <summary>Status sudah pernah dibaca.</summary>
    public bool Loaded { get; private set; }
    /// <summary>VM pernah siap sejak dinyalakan: koneksi yang gagal berarti terputus, bukan sedang booting.</summary>
    public bool WasOk { get; private set; }
    public bool Quitting { get; private set; }

    /// <summary>Status atau daftar proyek berubah.</summary>
    public event Action Refreshed;
    public void RaiseRefreshed() => Refreshed?.Invoke();

    public void ShowStatus(VmStatus s)
    {
        Status = s;
        Loaded = true;
        RaiseRefreshed();
    }

    /// <param name="watch">true untuk pengecekan berkala, false setelah aksi pengguna.</param>
    public async Task Refresh(bool watch)
    {
        await polling.WaitAsync();
        try
        {
            var s = await status.Get();
            if (Quitting)
                return;
            if (watch && IsBusy)
                return; // aksi dimulai di tengah pengecekan
            // Satu kegagalan koneksi belum berarti VM bermasalah: tampilkan status baik terakhir dulu.
            misses = s.VmRunning && !s.SshOk ? misses + 1 : 0;
            WasOk = s.VmRunning && (WasOk || s.SshOk);
            if (!(watch && misses == 1 && Status.SshOk && !s.Panic))
                Status = s;
            Loaded = true;
            if (watch)
                foreach (var m in dog.Check(s))
                    Notify(m);
            else
                dog.Reset(s);
            if (s.SshOk)
            {
                var blocked = string.Join(", ", await Task.Run(() => Tunnels.Ensure()));
                if (blocked != blockedPorts && blocked != "")
                    Log("Port " + blocked + " sudah dipakai proses lain. " +
                        "Kalau VM dinyalakan oleh versi lama atau Ubuntu VM.bat, tekan Restart supaya halaman web tidak gagal dimuat.");
                blockedPorts = blocked;
            }
            RaiseRefreshed();
        }
        finally { polling.Release(); }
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
        Log(p.Name + ": " + r.Sent + " file dikirim ke VM.");
        if (r.Conflicts.Count > 0)
            Log(p.Name + ": " + r.Conflicts.Count + " file tidak ditimpa karena lebih baru di VM: " + string.Join(", ", r.Conflicts.Take(10)));
    }

    public List<ContainerInfo> ContainersOf(ProjectConfig p) =>
        Status.Containers.Where(c => c.WorkingDir == p.VmDir).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();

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
        Sync.Dispose();
        Tunnels.Dispose();
    }
}
