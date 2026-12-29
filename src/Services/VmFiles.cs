using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl;

public class VmListing
{
    public bool Exists;
    /// <summary>Tanda pengenal folder. Berubah jika foldernya dibuat ulang.</summary>
    public string Folder = "";
    public string Token = "";
    public Dictionary<string, FileEntry> Files = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
    /// <summary>Tautan simbolik. Tidak disinkronkan.</summary>
    public List<string> Links = new List<string>();
    /// <summary>Folder paket yang dilewati karena pola "nama@file".</summary>
    public List<string> Packages = new List<string>();
}

/// <summary>Folder paket proyek di VM: di folder proyek, di volume Docker, atau di dalam image.</summary>
public class PackageListing
{
    /// <summary>Tanda isi seluruhnya. Berubah jika ada file yang berubah.</summary>
    public string Key = "";
    /// <summary>Isinya masih sama dengan Key yang ditanyakan, jadi daftarnya tidak dikirim.</summary>
    public bool Same;
    /// <summary>Folder paket yang tidak kosong, misalnya "vendor". Semua path relatif terhadap akar proyek.</summary>
    public HashSet<string> Roots = new HashSet<string>(StringComparer.Ordinal);
    public Dictionary<string, FileEntry> Files = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
    /// <summary>Tautan ke folder lain di proyek ini, beserta tujuannya.</summary>
    public Dictionary<string, string> Links = new Dictionary<string, string>(StringComparer.Ordinal);
}

public class VmWriteResult
{
    /// <summary>File yang berhasil, dengan waktunya di VM.</summary>
    public Dictionary<string, double> Done = new Dictionary<string, double>(StringComparer.Ordinal);
    /// <summary>Tidak disentuh, karena di VM sudah berbeda dari yang diperkirakan.</summary>
    public List<string> Changed = new List<string>();
    public Dictionary<string, string> Failed = new Dictionary<string, string>(StringComparer.Ordinal);
}

/// <summary>Pola "vendor@composer.json": folder vendor di sebelah composer.json. Folder vendor lain, misalnya di resources/views, tidak ikut dilewati.</summary>
public sealed record PackageRule(string Name, string File)
{
    /// <summary>null jika bukan pola seperti itu.</summary>
    public static PackageRule Of(string pattern)
    {
        int at = pattern.IndexOf('@');
        return at < 1 || at == pattern.Length - 1 || pattern.Contains('/') ? null : new PackageRule(pattern.Substring(0, at), pattern.Substring(at + 1));
    }
}

/// <summary>File satu proyek di VM. Dipisah supaya sinkronisasi bisa diuji tanpa VM.</summary>
public interface IVmFiles
{
    /// <summary>Folder proyek sudah ada dan tidak kosong.</summary>
    Task<bool> HasFiles();
    /// <param name="scope">null untuk semuanya, atau path beserta isinya.</param>
    /// <param name="prune">Format sama dengan ProjectConfig.Exclude.</param>
    Task<VmListing> List(IReadOnlyCollection<string> scope, IReadOnlyList<string> prune);
    /// <summary>Folder yang dilewati oleh prune, dengan ukurannya dalam KB.</summary>
    Task<List<(string Folder, long Kb)>> Folders(IReadOnlyList<string> prune);
    /// <param name="known">Key yang terakhir diterima, atau kosong.</param>
    Task<PackageListing> Packages(string known);
    /// <summary>Seperti Pull, untuk file dari Packages.</summary>
    Task PullPackages(IReadOnlyList<string> files, Func<Stream, Task> read);
    /// <summary>SHA-256. File yang tidak bisa dibaca tidak disertakan.</summary>
    Task<Dictionary<string, string>> Hashes(IReadOnlyList<string> files);
    /// <summary>File yang pasti tidak ada, bukan sekadar tidak bisa dibaca.</summary>
    Task<HashSet<string>> Missing(IReadOnlyList<string> files);
    /// <summary>Mengirim isi file sebagai tar ke "read".</summary>
    Task Pull(IReadOnlyList<string> files, Func<Stream, Task> read);
    /// <param name="expected">Keadaan di VM saat diputuskan (null = belum ada). File yang sudah berbeda tidak ditimpa.</param>
    /// <param name="write">Bisa dipanggil ulang jika koneksinya ditolak.</param>
    Task<VmWriteResult> Send(IReadOnlyDictionary<string, FileEntry> expected, Action<TarWriter> write);
    /// <param name="folders">Dihapus juga jika sudah kosong, dari yang terdalam.</param>
    Task<VmWriteResult> Delete(IReadOnlyDictionary<string, FileEntry> expected, IReadOnlyList<string> folders);
    /// <summary>Membuat folder proyek, dan mengizinkan semua pengguna di VM menulis di dalamnya.</summary>
    Task OpenAccess(IReadOnlyList<string> prune);
    /// <summary>Menandai keadaan VM sekarang. Tanda ini ikut mundur jika snapshot dikembalikan.</summary>
    Task SetToken(string token);
}

public class VmFiles : IVmFiles
{
    readonly SshClient ssh;
    readonly ProjectConfig p;

    public VmFiles(SshClient ssh, ProjectConfig p)
    {
        this.ssh = ssh;
        this.p = p;
    }

    string Home => "/home/" + ssh.User + "/.vmcontrol";
    string TokenFile => Home + "/sinkron/" + p.VmDir.Trim('/').Replace('/', '_');
    static string N(double d) => d.ToString("F6", CultureInfo.InvariantCulture);
    static string Quoted(IEnumerable<string> items) => string.Join(" ", items.Select(Shell.Quote));

    async Task<string> Run(string script, int timeout, string what)
    {
        var r = await ssh.Run(script, timeout);
        if (!r.Ok)
            throw ssh.Failure(what, r);
        return r.Out;
    }

    public async Task<bool> HasFiles()
    {
        // Folder yang tidak boleh dibaca tidak dianggap kosong.
        var dir = Shell.Quote(p.VmDir);
        var r = await Run("if [ ! -e " + dir + " ] && [ ! -L " + dir + " ] || [ -n \"$(find " + dir + " -maxdepth 0 -empty)\" ]; then echo KOSONG; else echo ISI; fi", 60, T.CheckFolderFailed);
        return !r.Contains("KOSONG");
    }

    /// <summary>Folder langsung di bawah home yang tidak kosong.</summary>
    public static async Task<HashSet<string>> UsedFolders(SshClient ssh)
    {
        var home = "/home/" + ssh.User;
        var r = await ssh.Run("find " + Shell.Quote(home) + " -mindepth 1 -maxdepth 1 ! -empty -printf '%f\\n' 2>/dev/null; echo @@END");
        if (!r.Out.Contains("@@END"))
            throw ssh.Failure(T.ReadFolderFailed, r);
        return r.Out.Split('\n').Where(x => x.Length > 0 && x != "@@END").Select(x => home + "/" + x).ToHashSet();
    }

    /// <summary>Bagian find yang melewati folder tertentu, diakhiri "-o" jika ada.</summary>
    /// <param name="tell">Folder dari pola "nama@file" juga ditulis, dengan jenis "p".</param>
    public static string PruneExpression(IReadOnlyList<string> prune, bool tell = false)
    {
        Func<IEnumerable<string>, string, string> group = (tests, then) => tests.Any() ? "\\( " + string.Join(" -o ", tests) + " \\) " + then + "-prune -o " : "";
        var beside = prune.Select(PackageRule.Of).Where(r => r != null).Select(r => "-type d -name " + Shell.Quote(r.Name) + " -execdir test -f " + Shell.Quote(r.File) + " \\;");
        var plain = prune.Where(x => PackageRule.Of(x) == null).Select(x => x.StartsWith("/") ? "-path " + Shell.Quote("." + x.TrimEnd('/')) : "-name " + Shell.Quote(x.TrimEnd('/')));
        return tell ? group(beside, "-printf 'p\\t0\\t0\\t%p\\0' ") + group(plain, "") : group(beside.Concat(plain), "");
    }

    public async Task<VmListing> List(IReadOnlyCollection<string> scope, IReadOnlyList<string> prune)
    {
        var from = scope == null ? "." : Quoted(scope.Select(s => "./" + s));
        var o = await Run("cd " + Shell.Quote(p.VmDir) + " 2>/dev/null || { echo @@NODIR; exit 0; }\n" +
            "printf '%s\\t%s\\0' \"$(stat -c '%i:%W' .)\" \"$(cat " + Shell.Quote(TokenFile) + " 2>/dev/null)\"\n" +
            "find " + from + " " + PruneExpression(prune, true) + "\\( -type f -o -type l \\) -printf '%y\\t%s\\t%T@\\t%p\\0' 2>/dev/null\n" +
            "printf '@@END\\0'", 180, T.ReadFolderFailed);
        var list = new VmListing();
        if (o.StartsWith("@@NODIR"))
            return list;
        var rows = o.Split('\0');
        if (rows.Length < 3 || rows[^2] != "@@END")
            throw new Exception(T.ListCut);
        list.Exists = true;
        var head = rows[0].Split('\t');
        list.Folder = head[0];
        list.Token = head[1];
        foreach (var row in rows.Skip(1).Take(rows.Length - 3))
        {
            var f = row.Split('\t', 4);
            var name = f[3].Substring(2);
            if (f[0] == "l")
                list.Links.Add(name);
            else if (f[0] == "p")
                list.Packages.Add(name);
            else
                list.Files[name] = new FileEntry { Size = long.Parse(f[1], CultureInfo.InvariantCulture), Mtime = double.Parse(f[2], CultureInfo.InvariantCulture) };
        }
        return list;
    }

    public async Task<List<(string Folder, long Kb)>> Folders(IReadOnlyList<string> prune)
    {
        var found = new List<(string, long)>();
        if (prune.Count == 0)
            return found;
        var match = PruneExpression(prune);
        var o = await Run("cd " + Shell.Quote(p.VmDir) + " && { find . " + match.Substring(0, match.Length - 3) + "-type d -print0 2>/dev/null | head -z -n 200 | du -skl0 --files0-from=- 2>/dev/null; true; }", 180, T.ReadDependenciesFailed);
        foreach (var row in o.Split('\0').Select(r => r.Trim('\n').Split('\t', 2)).Where(r => r.Length == 2 && r[1].StartsWith("./")))
            found.Add((row[1].Substring(2), long.Parse(row[0], CultureInfo.InvariantCulture)));
        return found;
    }

    static readonly Lazy<string> PackageScript = new(() =>
    {
        using var r = new StreamReader(typeof(VmFiles).Assembly.GetManifestResourceStream("paket.py"));
        return r.ReadToEnd().Replace("\r\n", "\n");
    });

    string PackageCommand(string mode) => "sudo -n python3 -c " + Shell.Quote(PackageScript.Value) + " " + mode + " " + Shell.Quote(p.VmDir);

    public async Task<PackageListing> Packages(string known)
    {
        var rows = (await Run(PackageCommand("daftar") + " " + Shell.Quote(known), 300, T.ReadDependenciesFailed)).Split('\0');
        if (rows.Length < 3 || rows[^2] != "@@END")
            throw new Exception(T.ListCut);
        var list = new PackageListing { Key = rows[0], Same = rows[1] == "SAMA" };
        foreach (var f in rows.Skip(1).Take(rows.Length - 3).Select(r => r.Split('\t')).Where(f => f.Length == 5)) // nama yang berisi tab tidak didukung Windows
            if (f[0] == "d")
                list.Roots.Add(f[3]);
            else if (f[0] == "l")
                list.Links[f[3]] = f[4];
            else
                list.Files[f[3]] = new FileEntry { Size = long.Parse(f[1], CultureInfo.InvariantCulture), Mtime = double.Parse(f[2], CultureInfo.InvariantCulture) };
        return list;
    }

    public Task PullPackages(IReadOnlyList<string> files, Func<Stream, Task> read) => Pull(PackageCommand("ambil"), string.Concat(files.Select(f => f + "\0")), read);

    public async Task<Dictionary<string, string>> Hashes(IReadOnlyList<string> files)
    {
        var all = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var c in ProjectSync.Chunks(files, 8000))
        {
            var o = await Run("cd " + Shell.Quote(p.VmDir) + " && { sha256sum -z -- " + Quoted(c.Select(x => "./" + x)) + " 2>/dev/null; true; }", 300, T.CompareFailed);
            foreach (var row in o.Split('\0').Where(r => r.Length > 68))
                all[row.Substring(68)] = row.Substring(0, 64); // hash, dua karakter, "./"
        }
        return all;
    }

    public async Task<HashSet<string>> Missing(IReadOnlyList<string> files)
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in ProjectSync.Chunks(files, 8000))
            // 2 = tidak ada, 20 = foldernya sudah menjadi file
            all.UnionWith((await Run("cd " + Shell.Quote(p.VmDir) + " && perl -e 'for (@ARGV) { print \"$_\\0\" if !lstat(\"./$_\") && ($! == 2 || $! == 20) }' -- " + Quoted(c), 60, T.CheckFilesFailed))
                .Split('\0').Where(x => x != "" && x != "\n"));
        return all;
    }

    // ---------- menulis di VM ----------

    /// <summary>
    /// Argumen: "kirim" atau "hapus", folder proyek, folder sementara. Daftarnya: path, ukuran, dan waktu yang diperkirakan.
    /// Folder induk yang berupa tautan ditolak, supaya tidak ada yang tertulis di luar proyek.
    /// Folder milik root dibuka dengan sudo, hanya jika penulisan biasa ditolak.
    /// </summary>
    public const string Writer = """
        use strict; use Time::HiRes ();
        my ($mode, $root, $stage) = @ARGV;
        umask 0;
        open(my $in, "<", "$stage/daftar") or die "daftar: $!"; binmode $in; binmode STDOUT;
        my @list = do { local $/; split /\0/, <$in>, -1 };
        my $open = sub { system("sudo", "-n", "chmod", "a+rwX", "--", $_[0]) == 0 };
        my $parent = sub {
            my @part = split m{/}, $_[0]; pop @part; my $d = $root;
            for (@part) {
                my $n = "$d/$_";
                if (lstat $n) {
                    return (undef, "TAUTAN") if -l _;
                    return (undef, "INDUK-FILE") if !-d _;
                } elsif ($mode eq "hapus") { return ($d, "") }
                else { mkdir($n) or ($open->($d) && mkdir($n)) or return (undef, "FOLDER $!") }
                $d = $n;
            }
            return ($d, "");
        };
        my $say = sub { print join("\0", @_), "\0" };
        while (@list >= 3) {
            my ($f, $size, $time) = splice(@list, 0, 3);
            my ($dir, $bad) = $parent->($f);
            if ($bad) { $say->("GAGAL", $f, $bad); next }
            my $to = "$root/$f";
            my @s = Time::HiRes::lstat($to);
            if (!@s && $! != 2 && $! != 20) { $say->("GAGAL", $f, "BACA $!"); next }
            if (@s && ($s[2] & 0170000) != 0100000) { $say->("GAGAL", $f, "BUKAN-FILE"); next }
            if ($mode eq "hapus" && !@s) { $say->("OK", $f, 0); next }
            if (@s ? ($size eq "" || $s[7] != $size || abs($s[9] - $time) > 0.000003) : $size ne "") { $say->("BERUBAH", $f, ""); next }
            my $do = $mode eq "hapus" ? sub { unlink $to } : sub { rename "$stage/f/$f", $to };
            my $ok = $do->();
            $ok = $open->($dir) && $do->() if !$ok && ($! == 13 || $! == 1);
            $ok = system("mv", "-fT", "--", "$stage/f/$f", $to) == 0 if !$ok && $! == 18 && $mode eq "kirim";
            if (!$ok) { $say->("GAGAL", $f, "TOLAK $!"); next }
            if ($mode eq "hapus") { $say->("OK", $f, 0); next }
            @s = Time::HiRes::lstat($to);
            $say->("OK", $f, sprintf("%.6f", $s[9]));
        }
        $say->("\@\@END", "", "");
        """;

    static byte[] Listed(IEnumerable<KeyValuePair<string, FileEntry>> files) =>
        Encoding.UTF8.GetBytes(string.Concat(files.Select(f => f.Key + "\0" + (f.Value == null ? "\0" : f.Value.Size + "\0" + N(f.Value.Mtime)) + "\0")));

    /// <summary>Kode alasan dari Writer menjadi kalimat.</summary>
    public static string Reason(string answer)
    {
        var part = answer.Split(' ', 2);
        var error = part.Length > 1 ? part[1] : "";
        return part[0] switch
        {
            "TAUTAN" => T.ParentLinkInVm,
            "INDUK-FILE" => T.ParentFileInVm,
            "FOLDER" => T.FolderNotCreated(error),
            "BACA" => T.UnreadableBecause(error),
            "BUKAN-FILE" => T.NotAFileInVm,
            "TOLAK" => T.RefusedByVm(error),
            _ => answer
        };
    }

    static VmWriteResult Parse(string output)
    {
        var r = new VmWriteResult();
        var x = output.Split('\0');
        int i = 0;
        for (; i + 2 < x.Length && x[i] != "@@END"; i += 3)
            if (x[i] == "OK")
                r.Done[x[i + 1]] = double.Parse(x[i + 2], CultureInfo.InvariantCulture);
            else if (x[i] == "BERUBAH")
                r.Changed.Add(x[i + 1]);
            else
                r.Failed[x[i + 1]] = Reason(x[i + 2].Trim());
        if (i >= x.Length || x[i] != "@@END")
            throw new Exception(T.WriteAnswerCut);
        return r;
    }

    string Staged(string mode, string fill) =>
        "umask 077; mkdir -p " + Shell.Quote(Home) + " " + Shell.Quote(p.VmDir) + " || exit 1\n" +
        "s=$(mktemp -d " + Shell.Quote(Home) + "/tulis-XXXXXXXX) || exit 1\ntrap 'rm -rf -- \"$s\"' EXIT\n" +
        "umask 000\n" + fill + " || exit 1\n" +
        "perl -e " + Shell.Quote(Writer) + " " + mode + " " + Shell.Quote(p.VmDir) + " \"$s\"";

    public async Task<VmWriteResult> Send(IReadOnlyDictionary<string, FileEntry> expected, Action<TarWriter> write)
    {
        for (int attempt = 1; ; attempt++)
        {
            var output = new MemoryStream();
            var end = await Pipe(Staged("kirim", "tar --warning=no-timestamp -xf - -C \"$s\""), input =>
            {
                var tar = new TarWriter(input) { Prefix = "f/" };
                write(tar);
                tar.Add("daftar", Listed(expected.Where(e => tar.Sent.ContainsKey(e.Key))));
                tar.Finish();
            }, o => o.CopyToAsync(output));
            if (end.Code == 0)
                return Parse(Encoding.UTF8.GetString(output.ToArray()));
            if (attempt == 4 || !SshClient.Refused(end.Code, end.Err))
                throw ssh.Failure(T.CopyFailed, end.Code, end.Err);
            await Task.Delay(500 * attempt);
        }
    }

    public async Task<VmWriteResult> Delete(IReadOnlyDictionary<string, FileEntry> expected, IReadOnlyList<string> folders)
    {
        var all = new VmWriteResult();
        foreach (var c in ProjectSync.Chunks(expected.Keys, 8000))
        {
            var list = Convert.ToBase64String(Listed(c.Select(f => new KeyValuePair<string, FileEntry>(f, expected[f]))));
            var r = Parse(await Run(Staged("hapus", "echo " + list + " | base64 -d > \"$s/daftar\""), 120, T.DeleteFailed));
            foreach (var f in r.Done)
                all.Done[f.Key] = f.Value;
            all.Changed.AddRange(r.Changed);
            foreach (var f in r.Failed)
                all.Failed[f.Key] = f.Value;
        }
        foreach (var c in ProjectSync.Chunks(folders, 8000))
            await ssh.Run("cd " + Shell.Quote(p.VmDir) + " && rmdir -- " + Quoted(c.Select(x => "./" + x)) + " 2>/dev/null", 60);
        return all;
    }

    // ---------- membaca dari VM ----------

    public Task Pull(IReadOnlyList<string> files, Func<Stream, Task> read) => Pull(
        "cd " + Shell.Quote(p.VmDir) + " && tar --format=posix --hard-dereference --no-recursion --ignore-failed-read -cf - --null -T -", string.Concat(files.Select(f => "./" + f + "\0")), read);

    async Task Pull(string script, string names, Func<Stream, Task> read)
    {
        var list = Encoding.UTF8.GetBytes(names);
        for (int attempt = 1; ; attempt++)
        {
            bool started = false;
            Exception broken = null;
            var end = await Pipe(script, input => input.Write(list), async o =>
            {
                var first = new byte[512];
                int n = await o.ReadAtLeastAsync(first, 512, false);
                started = n > 0;
                if (!started)
                    return;
                try
                {
                    await read(new Joined(first, n, o));
                }
                catch (Exception e) { broken = e; }
                await o.CopyToAsync(Stream.Null); // tar menulis ganjalan setelah penanda akhir
            });
            if (broken != null)
                throw new IOException(T.PullFailed + ": " + broken.Message, broken);
            if (started && end.Code != 255)
                return;
            if (attempt == 4 || started || !SshClient.Refused(end.Code, end.Err))
                throw ssh.Failure(T.PullFailed, end.Code, end.Err);
            await Task.Delay(500 * attempt);
        }
    }

    /// <summary>ssh.exe tersendiri untuk data biner. SSH.NET hanya dipakai untuk perintah pendek.</summary>
    async Task<(int Code, string Err)> Pipe(string script, Action<Stream> write, Func<Stream, Task> read)
    {
        using (var x = Process.Start(ProcessRunner.Hidden(SshClient.SshExe, ssh.Options(true) + " " + ssh.Target + " " + SshClient.RemoteCommand(script, false))))
        using (new Timer(_ => ProcessRunner.TryKill(x), null, 1800000, Timeout.Infinite))
        {
            var err = x.StandardError.ReadToEndAsync();
            var reading = Task.Run(() => read(x.StandardOutput.BaseStream));
            try
            {
                await Task.Run(() =>
                {
                    write(x.StandardInput.BaseStream);
                    x.StandardInput.BaseStream.Flush();
                });
                x.StandardInput.Close();
            }
            catch (IOException)
            {
                if (!x.WaitForExit(3000)) // VM berhenti membaca di tengah jalan
                    ProcessRunner.TryKill(x);
            }
            await reading;
            await x.WaitForExitAsync();
            return (x.ExitCode, await err);
        }
    }

    /// <summary>Potongan yang sudah terbaca, disambung sisanya.</summary>
    sealed class Joined : Stream
    {
        readonly byte[] head;
        readonly int length;
        readonly Stream rest;
        int at;
        public Joined(byte[] head, int length, Stream rest) { this.head = head; this.length = length; this.rest = rest; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (at >= length)
                return rest.Read(buffer, offset, count);
            int n = Math.Min(count, length - at);
            Array.Copy(head, at, buffer, offset, n);
            at += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // ---------- hak akses dan tanda ----------

    public async Task OpenAccess(IReadOnlyList<string> prune)
    {
        var find = "find . " + PruneExpression(prune);
        // Subfolder mewarisi ACL bawaan, jadi file baru dari container tanpa root maupun dari root bisa ditulis semua.
        var set = "set -o pipefail; cd " + Shell.Quote(p.VmDir) + " && " + find + "-type d -print0 | xargs -0 -r chmod a+rwX -- && " +
            "{ ! command -v setfacl >/dev/null || " + find + "-type d -print0 | xargs -0 -r setfacl -d -m o::rwX --; } && " +
            find + "-type f -print0 | xargs -0 -r chmod a+rwX --";
        await Run("mkdir -p " + Shell.Quote(p.VmDir) + " && { bash -c " + Shell.Quote(set) + " 2>/dev/null || sudo -n bash -c " + Shell.Quote(set) + "; }", 300, T.OpenAccessFailed);
    }

    public Task SetToken(string token)
    {
        var f = Shell.Quote(TokenFile);
        // File yang baru ditulis harus sampai ke disk lebih dulu. Jika VM mati sebelum itu, tandanya masih yang lama.
        return Run("mkdir -p " + Shell.Quote(Home + "/sinkron") + " && sync -f " + Shell.Quote(p.VmDir) + " && printf %s " + token + " > " + f + ".tmp && mv " + f + ".tmp " + f + " && sync -f " + f, 120, T.MarkFailed);
    }
}
