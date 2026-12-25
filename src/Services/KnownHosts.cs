using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace VmControl;

/// <summary>Kunci server SSH yang dikenal. Filenya dipakai bersama ssh.exe.</summary>
public static class KnownHosts
{
    static string Host(int port) => port == 22 ? "127.0.0.1" : "[127.0.0.1]:" + port;

    static List<string[]> Entries(string file, int port)
    {
        if (!File.Exists(file))
            return new List<string[]>();
        return File.ReadAllLines(file).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(f => f.Length >= 3 && f[0].Split(',').Contains(Host(port))).ToList();
    }

    public static List<string> Types(string file, int port) => Entries(file, port).Select(f => f[1]).Distinct().ToList();

    /// <summary>Hanya untuk VM baru, yang pasti memakai kunci lain.</summary>
    public static void Forget(string file, int port)
    {
        if (!File.Exists(file))
            return;
        var keep = File.ReadAllLines(file).Where(l => !l.Split(' ')[0].Split(',').Contains(Host(port))).ToList();
        File.WriteAllText(file, string.Concat(keep.Select(l => l + "\n")));
    }

    /// <summary>Kunci pertama disimpan. Setelah itu hanya kunci yang sama yang diterima.</summary>
    public static bool Trust(string file, int port, byte[] key)
    {
        var known = Entries(file, port);
        var text = Convert.ToBase64String(key);
        if (known.Count > 0)
            return known.Any(f => f[2] == text);
        int length = key[0] << 24 | key[1] << 16 | key[2] << 8 | key[3];
        var line = Host(port) + " " + Encoding.ASCII.GetString(key, 4, length) + " " + text + "\n";
        Directory.CreateDirectory(Path.GetDirectoryName(file));
        if (File.Exists(file) && File.ReadAllText(file) is { Length: > 0 } old && !old.EndsWith('\n'))
            line = "\n" + line;
        File.AppendAllText(file, line);
        return true;
    }
}
