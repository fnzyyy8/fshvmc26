using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public record Tile(string Title, string Value, Health Health);

public enum LogKind { Boot, Ubuntu, App }

/// <summary>Satu pilihan di Log sistem. Namanya mengikuti bahasa, pilihannya tidak.</summary>
public class LogChoice(LogKind kind) : ObservableObject
{
    public LogKind Kind => kind;
    public string Name => kind switch { LogKind.Boot => T.BootLog, LogKind.Ubuntu => T.UbuntuLog, _ => T.AppLog };
    public void RefreshName() => OnPropertyChanged(nameof(Name));
}

public partial class VmViewModel : PageViewModel
{
    bool loading;

    public VmViewModel(AppState app) : base(app)
    {
        LogSource = LogSources[0];
        Follow = true;
        app.Refreshed += RefreshTiles;
        RefreshTiles();
        app.Every(4000, () => { if (Follow && app.WindowVisible) _ = LoadLog(); });
    }

    public TextLog Activity => app.Activity;
    public TextLog SystemLog { get; } = new TextLog();
    public LogChoice[] LogSources { get; } = Enum.GetValues<LogKind>().Select(k => new LogChoice(k)).ToArray();

    [ObservableProperty] public partial List<Tile> Tiles { get; set; }
    /// <summary>0 = Aktivitas, 1 = Log sistem.</summary>
    [ObservableProperty] public partial int SelectedTab { get; set; }
    [ObservableProperty] public partial LogChoice LogSource { get; set; }
    [ObservableProperty] public partial bool Follow { get; set; }

    void RefreshTiles()
    {
        foreach (var l in LogSources)
            l.RefreshName();
        OnPropertyChanged(nameof(HasExtras)); // berubah saat VM baru selesai disiapkan
        var s = app.Status;
        Tiles = new List<Tile> {
            new Tile("VM", s.VmRunning ? s.Panic ? T.Crashed : T.On : T.Off, s.VmRunning ? s.Panic ? Health.Bad : Health.Ok : Health.Off),
            new Tile("Docker", s.DockerOk ? T.Active : s.SshOk ? T.Trouble : "-", s.DockerOk ? Health.Ok : s.SshOk ? Health.Bad : Health.Off),
            new Tile(T.CpuLoad, string.IsNullOrEmpty(s.Load) ? "-" : s.Load, Health.Off),
            new Tile("RAM", s.SshOk ? Gb(s.MemUsed) + " / " + Gb(s.MemTotal) + " GB" : "-", Level(s.MemUsed, s.MemTotal)),
            new Tile("Disk", s.SshOk ? Gb(s.DiskUsed) + " / " + Gb(s.DiskTotal) + " GB" : "-", Level(s.DiskUsed, s.DiskTotal)) };
    }

    static string Gb(int mb) => (mb / 1024.0).ToString("0.0", Lang.Culture);
    static Health Level(int used, int total) => total == 0 ? Health.Off : used > total * 0.92 ? Health.Bad : used > total * 0.8 ? Health.Warn : Health.Ok;

    [RelayCommand] void Terminal() => app.Ssh.OpenTerminal(null);
    [RelayCommand] void RootTerminal() => app.Ssh.OpenTerminal("sudo -i");
    /// <summary>Portainer dan desktop Ubuntu tidak ada di VM hasil penyiapan otomatis.</summary>
    public bool HasExtras => app.Config.Extras;

    [RelayCommand] void Portainer() => Desktop.OpenUrl("https://127.0.0.1:9443");
    [RelayCommand] void RemoteDesktop() => Desktop.OpenRemoteDesktop();

    protected override void OnSelected() => _ = LoadLog();
    partial void OnSelectedTabChanged(int value) { _ = LoadLog(); }
    partial void OnLogSourceChanged(LogChoice value) { _ = LoadLog(); }

    [RelayCommand]
    async Task LoadLog()
    {
        if (loading || LogSource == null || SelectedTab != 1 || !IsSelected)
            return;
        loading = true;
        LogChoice source;
        string text;
        do
        {
            source = LogSource;
            try
            {
                text = await Read(source.Kind);
            }
            catch (Exception e) { text = T.LogFailed(e.Message); }
        } while (source != LogSource); // sumbernya diganti saat sedang dibaca
        loading = false;
        SystemLog.Set(text);
    }

    async Task<string> Read(LogKind source)
    {
        if (source == LogKind.Boot)
            return await Task.Run(() => app.Qemu.ReadConsole(60000));
        if (source == LogKind.App)
            return string.Join("\n", File.ReadAllLines(app.LogFile).TakeLast(400));
        return app.Status.SshOk ? await app.System.Journal() : T.VmNotReady;
    }
}
