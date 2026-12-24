using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl
{
    public class FileEntry { public long Size; public double Mtime; }

    public class SyncResult { public int Sent; public List<string> Conflicts = new List<string>(); }

    /// <summary>Menyalin satu proyek dari Windows ke VM. Arahnya hanya Windows ke VM.</summary>
    public class ProjectSync : IDisposable
    {
        readonly SshClient client;
        public readonly ProjectConfig P;
        readonly Action<string> log;
        readonly List<string> exclude, firstOnly;
        readonly SemaphoreSlim gate = new SemaphoreSlim(1, 1);
        readonly Dictionary<string, DateTime> pending = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        FileSystemWatcher watcher;
        volatile bool needFull, disposed;
        public volatile string State = "Belum disinkronkan";
        public bool Watching { get { return watcher != null; } }

        public ProjectSync(SshClient client, ProjectConfig p, Action<string> log)
        {
            this.client = client; P = p; this.log = log;
            exclude = ProjectConfig.Split(p.Exclude);
            firstOnly = ProjectConfig.Split(p.FirstCopyOnly);
        }

        string Src { get { return P.WindowsDir.TrimEnd('\\', '/'); } }

        public static bool Matches(string rel, List<string> patterns)
        {
            var seg = rel.Split('/');
            foreach (var raw in patterns)
            {
                var pat = raw.Replace('\\', '/').TrimEnd('/');
                if (pat.StartsWith("/"))
                {
                    pat = pat.Substring(1);
                    if (rel.Equals(pat, StringComparison.OrdinalIgnoreCase) || rel.StartsWith(pat + "/", StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (seg.Any(s => s.Equals(pat, StringComparison.OrdinalIgnoreCase))) return true;
            }
            return false;
        }

        static double Unix(DateTime utc) { return (utc - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds; }

        void ListDir(string relDir, List<string> skip, Dictionary<string, FileEntry> into)
        {
            var d = new DirectoryInfo(relDir.Length == 0 ? Src : Path.Combine(Src, relDir.Replace('/', '\\')));
            foreach (var e in d.EnumerateFileSystemInfos())
            {
                var rel = relDir.Length == 0 ? e.Name : relDir + "/" + e.Name;
                if ((e.Attributes & FileAttributes.ReparsePoint) != 0 || Matches(rel, skip)) continue;
                var f = e as FileInfo;
                if (f != null) into[rel] = new FileEntry { Size = f.Length, Mtime = Unix(f.LastWriteTimeUtc) };
                else ListDir(rel, skip, into);
            }
        }

        /// <summary>Hanya mengirim yang baru atau lebih baru di Windows. File yang lebih baru di VM tidak ditimpa, kecuali force.</summary>
        public async Task<SyncResult> Full(bool force)
        {
            Guard();
            await gate.WaitAsync();
            try
            {
                State = "Membandingkan file...";
                needFull = false;
                var prune = string.Join(" -o ", exclude.Select(x => x.StartsWith("/") ? "-path " + Shell.Quote("." + x.TrimEnd('/')) : "-name " + Shell.Quote(x)));
                var find = "cd " + Shell.Quote(P.VmDir) + " 2>/dev/null || { echo '@@NODIR'; exit 0; }\n" +
                    "find . " + (prune.Length > 0 ? "\\( " + prune + " \\) -prune -o " : "") + "-type f -printf '%P\\t%s\\t%T@\\n' 2>/dev/null\necho '@@END'";
                var r = await client.Run(find, 180);
                bool noDir = r.Out.StartsWith("@@NODIR");
                if (!noDir && !r.Out.Contains("@@END")) throw new Exception("Gagal membaca folder di VM: " + r.Message);
                var remote = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
                foreach (var line in r.Out.Split('\n'))
                {
                    var f = line.Split('\t');
                    if (f.Length != 3) continue;
                    remote[f[0]] = new FileEntry { Size = long.Parse(f[1], CultureInfo.InvariantCulture), Mtime = double.Parse(f[2], CultureInfo.InvariantCulture) };
                }
                var local = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
                var skip = remote.Count == 0 ? exclude : exclude.Concat(firstOnly).ToList();
                await Task.Run(() => ListDir("", skip, local));

                var res = new SyncResult();
                List<string> newer;
                var send = Plan(local, remote, force, out newer);
                if (newer.Count > 0) res.Conflicts = await ReallyDifferent(newer);
                await Send(send);
                res.Sent = send.Count;
                State = "Sinkron " + DateTime.Now.ToString("HH:mm:ss") + (res.Conflicts.Count > 0 ? " (" + res.Conflicts.Count + " file lebih baru di VM)" : "");
                return res;
            }
            catch { needFull = true; State = "Gagal sinkron"; throw; }
            finally { gate.Release(); }
        }

        public static List<string> Plan(Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, bool force, out List<string> newer)
        {
            var send = new List<string>(); newer = new List<string>();
            foreach (var l in local)
            {
                FileEntry v;
                if (!remote.TryGetValue(l.Key, out v)) { send.Add(l.Key); continue; }
                double diff = l.Value.Mtime - v.Mtime;
                if (Math.Abs(diff) <= 2 && v.Size == l.Value.Size) continue;
                if (diff >= -2 || force) send.Add(l.Key); else newer.Add(l.Key);
            }
            return send;
        }

        async Task<List<string>> ReallyDifferent(List<string> files)
        {
            var hashes = new Dictionary<string, string>();
            foreach (var chunk in Chunks(files, 8000))
            {
                var r = await client.Run("cd " + Shell.Quote(P.VmDir) + " && for f in " + string.Join(" ", chunk.Select(Shell.Quote)) +
                    "; do printf '%s\\t%s\\n' \"$(sha256sum < \"$f\" | cut -c1-64)\" \"$f\"; done", 180);
                foreach (var line in r.Out.Split('\n'))
                {
                    var i = line.IndexOf('\t');
                    if (i == 64) hashes[line.Substring(65)] = line.Substring(0, 64);
                }
            }
            return await Task.Run(() => files.Where(f =>
            {
                string h;
                return !hashes.TryGetValue(f, out h) || h != Sha(Path.Combine(Src, f.Replace('/', '\\')));
            }).ToList());
        }

        static string Sha(string path)
        {
            using (var s = System.Security.Cryptography.SHA256.Create())
            using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return BitConverter.ToString(s.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
        }

        static IEnumerable<List<string>> Chunks(IEnumerable<string> items, int maxChars)
        {
            var cur = new List<string>(); int n = 0;
            foreach (var i in items)
            {
                int len = Encoding.UTF8.GetByteCount(i) + 4;
                if (cur.Count > 0 && n + len > maxChars) { yield return cur; cur = new List<string>(); n = 0; }
                cur.Add(i); n += len;
            }
            if (cur.Count > 0) yield return cur;
        }

        async Task Send(List<string> files)
        {
            if (files.Count == 0) return;
            State = "Mengirim " + files.Count + " file...";
            List<string> missed = null;
            for (int attempt = 1; missed == null; attempt++)
            {
                missed = await Task.Run(() => Pipe(files, attempt == 4));
                if (missed == null) await Task.Delay(500 * attempt);
            }
            if (missed.Count == 0) return;
            // File terkunci sesaat (editor, antivirus): coba lagi lewat antrean.
            lock (pending) foreach (var m in missed) pending[m] = DateTime.UtcNow.AddSeconds(5);
            log(P.Name + ": " + missed.Count + " file belum terbaca, akan dicoba lagi (" + string.Join(", ", missed.Take(3)) + ").");
        }

        /// <summary>null jika koneksi ditolak sebelum login dan boleh diulang.</summary>
        List<string> Pipe(List<string> files, bool last)
        {
            var missed = new List<string>();
            var remote = SshClient.RemoteCommand("mkdir -p " + Shell.Quote(P.VmDir) + " && tar --warning=no-timestamp -xf - -C " + Shell.Quote(P.VmDir), false);
            using (var ssh = Process.Start(ProcessRunner.Hidden(SshClient.SshExe, client.Options(true) + " " + client.Target + " " + remote)))
            using (var limit = new Timer(_ => ProcessRunner.TryKill(ssh), null, 1800000, Timeout.Infinite))
            {
                var err = ssh.StandardError.ReadToEndAsync();
                var output = ssh.StandardOutput.ReadToEndAsync();
                bool broken = false;
                try
                {
                    var tar = new TarWriter(ssh.StandardInput.BaseStream);
                    foreach (var f in files)
                        if (!tar.Add(f, Path.Combine(Src, f.Replace('/', '\\')))) missed.Add(f);
                    tar.Finish();
                    ssh.StandardInput.Close();
                }
                catch (IOException) { broken = true; if (!ssh.WaitForExit(3000)) ProcessRunner.TryKill(ssh); }
                ssh.WaitForExit();
                if (!last && SshClient.Refused(ssh.ExitCode, err.Result)) return null;
                if (broken || ssh.ExitCode != 0) throw new Exception("Gagal menyalin ke VM: " + (err.Result + output.Result).Trim());
            }
            return missed;
        }

        void Guard()
        {
            if (!ProjectConfig.IsSafeVmDir(P.VmDir, client.User)) throw new Exception("Folder VM tidak aman untuk sinkronisasi: " + P.VmDir);
            if (!Directory.Exists(Src)) throw new DirectoryNotFoundException("Folder Windows tidak ditemukan: " + Src);
        }

        // ---------- pantau perubahan ----------

        public void Watch()
        {
            if (watcher != null) return;
            Guard();
            needFull = true;
            var w = new FileSystemWatcher(Src)
            {
                IncludeSubdirectories = true, InternalBufferSize = 65536,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size
            };
            w.Changed += (s, e) => Queue(e.FullPath);
            w.Created += (s, e) => Queue(e.FullPath);
            w.Deleted += (s, e) => Queue(e.FullPath);
            w.Renamed += (s, e) => { Queue(e.OldFullPath); Queue(e.FullPath); };
            w.Error += (s, e) => needFull = true; // antrean penuh: bandingkan semuanya
            w.EnableRaisingEvents = true;
            watcher = w;
        }

        void Queue(string full)
        {
            if (full.Length <= Src.Length + 1) return;
            var rel = full.Substring(Src.Length + 1).Replace('\\', '/');
            if (Matches(rel, exclude) || Matches(rel, firstOnly)) return;
            lock (pending) pending[rel] = DateTime.UtcNow;
        }

        /// <summary>Dipanggil berkala saat VM siap. Yang gagal tetap di antrean.</summary>
        public async Task Pump()
        {
            if (disposed || watcher == null) return;
            List<string> due;
            lock (pending)
            {
                var limit = DateTime.UtcNow.AddMilliseconds(-600);
                due = pending.Where(x => x.Value < limit).Select(x => x.Key).ToList();
                foreach (var d in due) pending.Remove(d);
            }
            try
            {
                if (due.Count > 0) await Apply(due);
                if (needFull)
                {
                    var r = await Full(false);
                    log(P.Name + ": " + r.Sent + " file dikirim ke VM" + (r.Conflicts.Count > 0
                        ? "; " + r.Conflicts.Count + " file tidak ditimpa karena lebih baru di VM: " + string.Join(", ", r.Conflicts.Take(5)) : "") + ".");
                }
            }
            catch
            {
                lock (pending) foreach (var d in due) if (!pending.ContainsKey(d)) pending[d] = DateTime.UtcNow;
                State = "Gagal sinkron, akan dicoba lagi";
                throw;
            }
        }

        async Task Apply(List<string> due)
        {
            Guard();
            await gate.WaitAsync();
            try
            {
                var send = new Dictionary<string, FileEntry>(StringComparer.Ordinal);
                var gone = new List<string>();
                foreach (var rel in due)
                {
                    var full = Path.Combine(Src, rel.Replace('/', '\\'));
                    if (File.Exists(full)) send[rel] = null;
                    else if (Directory.Exists(full)) ListDir(rel, exclude.Concat(firstOnly).ToList(), send);
                    else gone.Add(rel);
                }
                // Folder sumber hilang (drive dicabut) bukan berarti semua file dihapus.
                if (gone.Count > 0 && Directory.Exists(Src))
                    foreach (var c in Chunks(gone, 8000))
                    {
                        var r = await client.Run("cd " + Shell.Quote(P.VmDir) + " && rm -rf -- " + string.Join(" ", c.Select(x => Shell.Quote("./" + x))), 60);
                        if (!r.Ok) throw new Exception("Gagal menghapus di VM: " + r.Message);
                    }
                await Send(send.Keys.ToList());
                State = "Sinkron " + DateTime.Now.ToString("HH:mm:ss");
                log(P.Name + ": " + send.Count + " file dikirim, " + gone.Count + " dihapus" +
                    (due.Count <= 3 ? " (" + string.Join(", ", due) + ")" : "") + ".");
            }
            finally { gate.Release(); }
        }

        public void Dispose()
        {
            disposed = true;
            if (watcher != null) { watcher.Dispose(); watcher = null; }
        }
    }
}
