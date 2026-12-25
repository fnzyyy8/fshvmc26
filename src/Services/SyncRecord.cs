using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace VmControl;

/// <summary>
/// Catatan file yang terakhir dikirim. Tanpa catatan, file yang hanya ada di VM tidak bisa dibedakan antara
/// "dihapus di Windows" dan "dibuat container", jadi tidak pernah dihapus.
/// </summary>
public class SyncRecord
{
    static readonly JsonSerializerOptions Json = new JsonSerializerOptions { IncludeFields = true };

    class Content { public string Source, Folder, Token; public bool Open; public Dictionary<string, FileEntry> Files; }

    string path;
    /// <summary>Folder Windows asal catatan ini.</summary>
    public string Source = "";
    /// <summary>Hanya sinkronisasi dua arah. Harus sama dengan yang ada di VM; jika tidak, folder atau disk VM sudah diganti dan catatan ini tidak berlaku.</summary>
    public string Folder = "", Token = "";
    /// <summary>Hak akses folder di VM sudah dibuka untuk container.</summary>
    public bool Open;
    public Dictionary<string, FileEntry> Files { get; private set; } = new Dictionary<string, FileEntry>(StringComparer.Ordinal);

    /// <summary>Kosong jika belum ada atau rusak.</summary>
    public static SyncRecord Load(string path)
    {
        var r = new SyncRecord { path = path };
        r.Reload();
        return r;
    }

    /// <summary>Kembali ke isi yang terakhir disimpan.</summary>
    public void Reload()
    {
        Reset("");
        try
        {
            if (File.Exists(path))
            {
                var c = JsonSerializer.Deserialize<Content>(File.ReadAllText(path), Json);
                if (c?.Files != null && c.Files.Values.All(f => f != null))
                {
                    Source = c.Source ?? "";
                    Folder = c.Folder ?? "";
                    Token = c.Token ?? "";
                    Open = c.Open;
                    Files = new Dictionary<string, FileEntry>(c.Files, StringComparer.Ordinal);
                }
            }
        }
        catch (JsonException) { }
    }

    public void Reset(string source)
    {
        Source = source;
        Folder = Token = "";
        Open = false;
        Files = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
    }

    public static string PathFor(string dataDir, string vmDir) => Path.Combine(dataDir, "sync", vmDir.Trim('/').Replace('/', '_') + ".json");

    public bool IsFrom(string windowsDir) => Source.Length > 0 && Source.Equals(windowsDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    /// <param name="oneWay">Waktu file di VM tidak ikut tercatat, jadi sinkronisasi dua arah harus membandingkan semuanya lagi.</param>
    public void Save(bool oneWay = false)
    {
        if (oneWay)
            Token = "";
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Content { Source = Source, Folder = Folder, Token = Token, Open = Open, Files = Files }, Json));
        for (int i = 1; ; i++)
            try
            {
                File.Move(tmp, path, true);
                return;
            }
            catch (Exception e) when (i < 10 && (e is IOException || e is UnauthorizedAccessException)) { System.Threading.Thread.Sleep(50 * i); } // pemindai Windows bisa memegang file sesaat
    }

    /// <summary>Waktu di VM hanya sampai detik.</summary>
    public static bool Same(FileEntry a, FileEntry b) => a.Size == b.Size && Math.Abs(a.Mtime - b.Mtime) <= 2;

    /// <summary>File yang tercatat, sudah tidak ada di Windows, dan belum berubah di VM. Yang berubah di VM masuk "kept".</summary>
    public List<string> Deleted(Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, Func<string, bool> skipped, out List<string> kept)
    {
        var gone = new List<string>();
        kept = new List<string>();
        foreach (var f in Files)
            if (!local.ContainsKey(f.Key) && !skipped(f.Key) && remote.TryGetValue(f.Key, out FileEntry vm))
                (Same(f.Value, vm) ? gone : kept).Add(f.Key);
        return gone;
    }
}
