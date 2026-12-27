using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

/// <summary>Mengingatkan pengguna saat ada versi besar. Tidak ada yang diunduh atau dipasang sendiri.</summary>
public partial class UpdateNotice : ObservableObject
{
    static readonly TimeSpan FirstWait = TimeSpan.FromMinutes(1), Daily = TimeSpan.FromHours(24), Retry = TimeSpan.FromHours(1), Quiet = TimeSpan.FromDays(7);

    /// <param name="Notified">Versi besar terakhir yang sudah diberitahukan Windows.</param>
    /// <param name="Later">Versi besar yang ditunda dengan tombol Nanti.</param>
    record Memory(int Notified = 0, int Later = 0, DateTime LaterAt = default);

    readonly AppState app;
    Memory memory;
    DateTime from;
    TimeSpan wait = FirstWait;
    string problem = "";

    // Diganti oleh tes.
    internal Func<DateTime> Now = () => DateTime.UtcNow;
    internal Version Mine = Version.Parse(AppRelease.Version);
    /// <summary>null: halaman rilisnya tidak ada, jadi tidak ada permintaan yang dikirim.</summary>
    internal Func<CancellationToken, Task<Version>> Read;

    public UpdateNotice(AppState app)
    {
        this.app = app;
        Read = AppRelease.PageUrl == null ? null : new ReleaseCheck(AppRelease.PageUrl).Latest;
        memory = Load();
        Restart();
        app.Refreshed += Show;
    }

    internal void Restart() => from = Now();
    internal void Forget() => memory = new Memory();
    string FilePath => Path.Combine(app.Config.DataDir, "pembaruan.json");
    Version latest;
    DateTime checkedAt;

    /// <summary>Kosong jika tidak ada yang perlu diingatkan.</summary>
    [ObservableProperty] public partial string Text { get; private set; } = "";
    /// <summary>Untuk Setelan: versi terbaru, atau alasan belum bisa diperiksa.</summary>
    [ObservableProperty] public partial string Summary { get; private set; } = "";

    Memory Load()
    {
        try
        {
            return JsonSerializer.Deserialize<Memory>(File.ReadAllText(FilePath)) ?? new Memory();
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException) { return new Memory(); }
    }

    void Remember(Memory next)
    {
        memory = next;
        try
        {
            File.WriteAllText(FilePath, JsonSerializer.Serialize(memory));
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { } // paling buruk diingatkan sekali lagi
    }

    /// <summary>Dipanggil berkala. Memakai jam sebenarnya, supaya laptop yang tidur tidak menunda pengecekan; jam yang mundur dianggap waktunya memeriksa.</summary>
    internal async Task Tick()
    {
        Show(); // masa Nanti bisa habis tanpa pengecekan baru
        var passed = Now() - from;
        if (passed >= wait || passed < -Retry)
            await CheckNow();
    }

    [RelayCommand]
    internal async Task CheckNow()
    {
        if (Read == null)
            return;
        from = Now();
        wait = Retry;
        try
        {
            latest = await Read(CancellationToken.None);
            checkedAt = Now();
            wait = Daily;
            problem = "";
        }
        catch (Exception e)
        {
            if (problem != e.Message)
                app.Log(T.UpdateCheckFailed(e.Message));
            problem = e.Message;
        }
        Show();
        if (Text.Length == 0 || memory.Notified >= latest.Major || !app.Config.Notify)
            return;
        Remember(memory with { Notified = latest.Major });
        app.Dialogs.Notify(Text, true);
    }

    bool Postponed => memory.Later >= latest.Major && Now() - memory.LaterAt is var passed && passed >= TimeSpan.Zero && passed < Quiet;

    void Show()
    {
        Text = latest == null || !ReleaseCheck.IsBig(Mine, latest) || Postponed ? "" : T.BigUpdate(latest.ToString(3), Mine.ToString(3));
        Summary = problem.Length > 0 ? T.UpdateCheckFailed(problem) : latest == null ? ""
            : (latest > Mine ? T.NewerVersion(latest.ToString(3)) : T.NewestInstalled) + " " + T.CheckedAt(checkedAt.ToLocalTime().ToString("g", Lang.Culture));
    }

    [RelayCommand]
    void Later()
    {
        if (latest != null)
            Remember(memory with { Later = latest.Major, LaterAt = Now() });
        Show();
    }
}
