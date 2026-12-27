using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace VmControl;

/// <summary>Mencari folder yang punya file compose. Hanya membaca nama, dan hanya saat diminta.</summary>
public static class ProjectScan
{
    const int MaxDepth = 3;
    static readonly HashSet<string> Skipped = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "node_modules", "vendor", ".git" };

    /// <summary>Folder di dalam sebuah proyek tidak dicari lagi. Folder yang tidak bisa dibaca dilewati.</summary>
    public static List<string> Find(string root, CancellationToken ct)
    {
        var found = new List<string>();
        Look(new DirectoryInfo(root), 0, found, ct);
        return found;
    }

    static void Look(DirectoryInfo dir, int depth, List<string> found, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (ComposeLook.Names.Any(n => File.Exists(Path.Combine(dir.FullName, n))))
        {
            found.Add(dir.FullName);
            return;
        }
        if (depth == MaxDepth)
            return;
        List<DirectoryInfo> inside;
        try
        {
            // Folder OneDrive juga bertanda ReparsePoint, tetapi bukan tautan.
            inside = dir.EnumerateDirectories().Where(d => !Skipped.Contains(d.Name) && ((d.Attributes & FileAttributes.ReparsePoint) == 0 || d.LinkTarget == null)).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return; }
        foreach (var d in inside)
            Look(d, depth + 1, found, ct);
    }
}
