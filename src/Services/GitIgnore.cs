using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VmControl;

/// <summary>Folder mana yang dilewati menurut .gitignore. File yang cocok tetap disalin, karena aplikasi membutuhkannya (misalnya .env).</summary>
public class GitIgnore
{
    static readonly string[] Common = { "node_modules", ".venv", "__pycache__" };

    /// <summary>Satu file .gitignore. Folder "" berarti akar proyek.</summary>
    class Rules
    {
        public string Folder;
        public List<string> Lines;
        readonly Ignore.Ignore ignored = new Ignore.Ignore(), kept = new Ignore.Ignore();

        public Rules(string folder, IEnumerable<string> lines)
        {
            Folder = folder;
            Lines = lines.Select(l => l.TrimEnd()).Where(l => l.Length > 0 && l[0] != '#').ToList();
            // Didahului "*", hanya pola "!" yang cocok bisa membuat folder tidak diabaikan.
            kept.Add("*");
            foreach (var l in Lines)
            {
                ignored.Add(l);
                kept.Add(l);
            }
        }

        /// <summary>null jika file ini tidak mengatur folder itu.</summary>
        public bool? Skips(string folder)
        {
            if (Folder.Length > 0 && !folder.StartsWith(Folder + "/", StringComparison.Ordinal))
                return null;
            var rel = (Folder.Length > 0 ? folder.Substring(Folder.Length + 1) : folder) + "/";
            return ignored.IsIgnored(rel) ? true : !kept.IsIgnored(rel) ? false : null;
        }
    }

    readonly List<Rules> rules = new List<Rules>(); // dari akar ke subfolder
    readonly Dictionary<string, bool> known = new Dictionary<string, bool>();
    readonly SortedSet<string> literal = new SortedSet<string>(StringComparer.Ordinal);

    /// <summary>Format sama dengan Exclude. Hanya untuk mempercepat find di VM; keputusan akhirnya di SkipsFolder.</summary>
    public IReadOnlyList<string> LiteralFolders { get; private set; }

    public static GitIgnore Load(string root)
    {
        var g = new GitIgnore();
        g.Walk(root, "");
        g.known.Clear();
        g.AddLiterals();
        return g;
    }

    void Walk(string full, string rel)
    {
        var file = Path.Combine(full, ".gitignore");
        if (File.Exists(file))
        {
            var r = new Rules(rel, File.ReadAllLines(file));
            if (r.Lines.Count > 0)
            {
                rules.Add(r);
                known.Clear();
            }
        }
        foreach (var d in new DirectoryInfo(full).EnumerateDirectories())
        {
            if (d.Name == ".git" || (d.Attributes & FileAttributes.ReparsePoint) != 0)
                continue;
            var sub = rel.Length == 0 ? d.Name : rel + "/" + d.Name;
            if (!SkipsFolder(sub))
                Walk(d.FullName, sub);
            else if (!sub.Contains('[')) // bagi find, kurung siku adalah pola
                literal.Add("/" + sub);
        }
    }

    /// <summary>Nama folder tanpa pola juga dicari di VM, karena di Windows foldernya sering tidak ada.</summary>
    void AddLiterals()
    {
        if (rules.Count == 0)
            foreach (var c in Common)
                literal.Add(c);
        var cancels = rules.SelectMany(r => r.Lines).Where(l => l[0] == '!').ToList();
        foreach (var r in rules)
            foreach (var line in r.Lines)
            {
                var name = line.TrimEnd('/');
                if (name.Length == 0 || line[0] == '!' || name.IndexOfAny(new[] { '*', '?', '[', '\\' }) >= 0)
                    continue;
                if (r.Folder.Length == 0 && !name.Contains('/'))
                {
                    if (SkipsFolder(name) && !cancels.Any(c => c.Contains(name) || c.Contains('*')))
                        literal.Add(name);
                    continue;
                }
                var path = (r.Folder.Length > 0 ? r.Folder + "/" : "") + name.TrimStart('/');
                if (SkipsFolder(path))
                    literal.Add("/" + path);
            }
        LiteralFolders = literal.ToList();
    }

    /// <param name="relativeFolder">Dipisah "/". Isi folder yang dilewati ikut dilewati, seperti di Git.</param>
    public bool SkipsFolder(string relativeFolder)
    {
        if (string.IsNullOrEmpty(relativeFolder))
            return false;
        lock (known)
        {
            if (known.TryGetValue(relativeFolder, out bool skip))
                return skip;
        }
        int slash = relativeFolder.LastIndexOf('/');
        bool result = slash > 0 && SkipsFolder(relativeFolder.Substring(0, slash));
        if (!result && rules.Count == 0)
            result = Common.Contains(relativeFolder.Substring(slash + 1));
        else if (!result)
            foreach (var r in rules)
                result = r.Skips(relativeFolder) ?? result;
        lock (known)
            known[relativeFolder] = result;
        return result;
    }
}
