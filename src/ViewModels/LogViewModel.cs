using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace VmControl;

public class LogLine
{
    public string Text { get; init; }
    public LogLevel Level { get; init; }
    public bool Has(string q) => Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
}

/// <summary>Log langsung dari satu container atau satu proyek.</summary>
public partial class LogViewModel : ObservableObject
{
    const int MaxLines = 5000;
    readonly AppState app;
    readonly ConcurrentQueue<Tuple<int, string>> incoming = new ConcurrentQueue<Tuple<int, string>>();
    readonly List<LogLine> all = new List<LogLine>();
    LogStream stream;

    public LogViewModel(AppState app)
    {
        this.app = app;
        Lines = new ObservableCollection<LogLine>();
        Search = "";
        Follow = true;
        app.Every(200, Flush);
    }

    /// <summary>Baris yang cocok dengan pencarian.</summary>
    [ObservableProperty] public partial ObservableCollection<LogLine> Lines { get; private set; }
    [ObservableProperty] public partial string Search { get; set; }
    /// <summary>Selalu menampilkan baris terbaru.</summary>
    [ObservableProperty] public partial bool Follow { get; set; }
    [ObservableProperty] public partial string Note { get; private set; }

    /// <summary>Key pilihan yang sedang diikuti.</summary>
    public string Key { get; private set; }
    public bool Streaming => stream != null && !stream.Ended;
    /// <summary>Bertambah tiap kali log diganti, supaya baris dari log sebelumnya diabaikan.</summary>
    public int Generation { get; private set; }
    public int Total => all.Count;

    public void Start(string key, Func<Action<string>, LogStream> open)
    {
        Clear("Memuat log...");
        int gen = Generation;
        Key = key;
        stream = open(l => Receive(gen, l));
    }

    public void Clear(string note)
    {
        Stop();
        all.Clear();
        Lines.Clear();
        Follow = true;
        Note = note;
    }

    public void Stop()
    {
        Generation++;
        Key = null;
        if (stream != null)
        {
            stream.Dispose();
            stream = null;
        }
    }

    /// <summary>Boleh dipanggil dari thread mana pun.</summary>
    public void Receive(int generation, string line) => incoming.Enqueue(Tuple.Create(generation, line));

    public void Flush()
    {
        int n = 0;
        var q = Search.Trim();
        while (n < 1500 && incoming.TryDequeue(out Tuple<int, string> t))
        {
            if (t.Item1 != Generation)
                continue;
            n++;
            var text = DockerInfo.Clean(t.Item2);
            var line = new LogLine { Text = text, Level = DockerInfo.LevelOf(text) };
            all.Add(line);
            if (q.Length == 0 || line.Has(q))
                Lines.Add(line);
        }
        if (n == 0)
        {
            if (stream != null && all.Count == 0 && stream.Ended)
                Note = "Belum ada log.";
            return;
        }
        if (all.Count > MaxLines + 1000)
        {
            all.RemoveRange(0, all.Count - MaxLines);
            Filter();
        }
        else
            UpdateNote();
    }

    partial void OnSearchChanged(string value) { Filter(); }

    void Filter()
    {
        var q = Search.Trim();
        Lines = new ObservableCollection<LogLine>(q.Length == 0 ? all : all.Where(l => l.Has(q)));
        if (all.Count > 0)
            UpdateNote();
    }

    void UpdateNote() => Note = Lines.Count == all.Count ? all.Count + " baris" : Lines.Count + " dari " + all.Count + " baris cocok";

    /// <param name="selected">Baris yang dipilih. Kosong berarti semua yang tampil.</param>
    [RelayCommand]
    void Copy(IList selected)
    {
        var pick = new HashSet<LogLine>(selected == null ? new LogLine[0] : selected.Cast<LogLine>());
        var lines = Lines.Where(l => pick.Count == 0 || pick.Contains(l)).Select(l => l.Text).ToList();
        if (lines.Count == 0)
            return;
        app.StatusText = app.Dialogs.Copy(string.Join("\r\n", lines)) ? lines.Count + " baris log disalin." : "Clipboard sedang dipakai program lain. Coba lagi.";
    }
}
