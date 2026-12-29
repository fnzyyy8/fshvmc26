using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace VmControl;

/// <summary>
/// Data yang tertinggal setelah aplikasi dicopot. Hanya nama yang dibuat VM Control yang dihapus:
/// QemuDir bisa dipilih pengguna, jadi foldernya bisa berisi file lain.
/// </summary>
public class LeftoverData
{
    static readonly string[] Settings = { "config.json", "config.json.bak", "config.json.tmp", "app.log", "known_hosts", "pembaruan.json", "bin", "cache", "sync", "pulih" };
    readonly List<string> items;
    readonly string[] folders;

    public LeftoverData(AppConfig config)
    {
        items = Settings.Select(n => Path.Combine(config.DataDir, n)).ToList();
        folders = new[] { config.DataDir };
        if (Path.IsPathFullyQualified(config.QemuDir ?? ""))
        {
            var q = new QemuService(config, null);
            string vm = Path.GetDirectoryName(q.Disk), key = Path.Combine(vm, "id_ed25519");
            items.AddRange(new[] { q.Disk, q.SetupMarker, q.SeedIso, q.ConsoleLog, q.EmulationMarker, key, key + ".pub" });
            if (File.Exists(q.QemuExe))
                items.Add(Path.GetDirectoryName(q.QemuExe));
            folders = new[] { config.DataDir, vm, config.QemuDir };
        }
    }

    public List<string> Existing() => items.Where(Path.Exists).ToList();

    public long Bytes() => Existing().Sum(SizeOf);

    static long SizeOf(string path)
    {
        try
        {
            var all = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
            return File.Exists(path) ? new FileInfo(path).Length : new DirectoryInfo(path).EnumerateFiles("*", all).Sum(f => f.Length);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Tautan folder hanya dilepas, isinya tidak diikuti.</summary>
    /// <returns>Yang tidak bisa dihapus.</returns>
    public List<string> Delete(int tries = 20)
    {
        var left = Existing();
        for (int i = 0; i < tries && left.Count > 0; i++)
        {
            if (i > 0)
                Thread.Sleep(250); // program yang baru ditutup bisa masih memegang filenya sebentar
            left = left.Where(p => !Remove(p)).ToList();
        }
        foreach (var f in folders)
            try
            {
                if (Directory.Exists(f) && !Directory.EnumerateFileSystemEntries(f).Any())
                    Directory.Delete(f);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        return left;
    }

    static bool Remove(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
            else if (Directory.Exists(path))
                Directory.Delete(path, true);
            return true;
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return false; }
    }
}
