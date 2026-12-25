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

    class Content { public string Source; public Dictionary<string, FileEntry> Files; }

    string path;
    /// <summary>Folder Windows asal catatan ini.</summary>
    public string Source = "";
    public Dictionary<string, FileEntry> Files { get; private set; } = new Dictionary<string, FileEntry>(StringComparer.Ordinal);

    /// <summary>Kosong jika belum ada atau rusak.</summary>
    public static SyncRecord Load(string path)
    {
        var r = new SyncRecord { path = path };
        try
        {
            if (File.Exists(path))
            {
                var c = JsonSerializer.Deserialize<Content>(File.ReadAllText(path), Json);
                if (c?.Files != null && c.Files.Values.All(f => f != null))
                {
                    r.Source = c.Source ?? "";
                    r.Files = new Dictionary<string, FileEntry>(c.Files, StringComparer.Ordinal);
                }
            }
        }
        catch (JsonException) { }
        return r;
    }

    public static string PathFor(string dataDir, string vmDir) => Path.Combine(dataDir, "sync", vmDir.Trim('/').Replace('/', '_') + ".json");

    public bool IsFrom(string windowsDir) => Source.Length > 0 && Source.Equals(windowsDir.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(new Content { Source = Source, Files = Files }, Json));
        File.Move(tmp, path, true);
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
