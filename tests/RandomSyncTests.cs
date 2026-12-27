using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VmControl;

/// <summary>
/// Urutan acak di kedua sisi, dengan koneksi putus, snapshot, dan perubahan di tengah sinkronisasi.
/// Setiap isi yang ditulis pengguna dan belum ia ganti atau hapus sendiri harus tetap ada di Windows, di VM, atau di cadangan.
/// </summary>
static partial class Tests
{
    /// <param name="seed">0 = benih baru. Kegagalan mencetak benihnya, supaya bisa diulang: Tests.exe dua-arah BENIH 1</param>
    static void Random(int seed, int count)
    {
        var time = Stopwatch.StartNew();
        int first = seed != 0 ? seed : new Random().Next(1, int.MaxValue - 100000);
        var bad = new List<string>();
        int rounds = 0, broken = 0, conflicts = 0;
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 3 }, i =>
        {
            using var g = new Game(first + i);
            var error = g.Play();
            Interlocked.Add(ref rounds, g.Rounds);
            Interlocked.Add(ref broken, g.Broken);
            Interlocked.Add(ref conflicts, g.Conflicts);
            if (error != null)
                lock (bad)
                    bad.Add("benih " + (first + i) + ": " + error);
        });
        foreach (var b in bad.Take(12))
            Console.WriteLine("      " + b);
        Ok(bad.Count == 0, count + " urutan acak dari benih " + first + " tanpa kehilangan data (" + rounds + " sinkronisasi, " + broken + " terputus, " + conflicts + " konflik, " + (int)time.Elapsed.TotalSeconds + " dtk)");
        Ok(count < 50 || broken > count / 4 && conflicts > count / 4, "urutan acaknya memang memuat putus koneksi dan konflik");
    }

    sealed class Game : IDisposable
    {
        static readonly string[] Paths = { "a", "b", "a/x", "d/c", "d/e", "d/f/g", "D/e", "B" };
        readonly Random rnd;
        readonly Pair x = new Pair(null);
        readonly HashSet<string> must = new HashSet<string>();
        readonly List<string> story = new List<string>();
        Dictionary<string, (byte[], double)> snapshot;
        string snapshotToken;
        DateTime clock = DateTime.UtcNow.AddDays(-1);
        int next;
        public int Rounds, Broken, Conflicts;

        public Game(int seed) { rnd = new Random(seed); }
        public void Dispose() => x.Dispose();

        Dictionary<string, string> Windows() => Directory.EnumerateFiles(x.Src, "*", SearchOption.AllDirectories).Where(f => !f.EndsWith(".tmp")) // Windows sesekali membuat B.tmp sesaat ketika file diganti
            .ToDictionary(f => f.Substring(x.Src.Length + 1).Replace('\\', '/'), File.ReadAllText, StringComparer.Ordinal);

        void Forget(string content) { if (content != null) must.Remove(content); }

        string New()
        {
            var s = "isi-" + ++next;
            s = s.PadRight(rnd.Next(3) == 0 ? 14 : 9, '.'); // ukurannya sering sama
            must.Add(s);
            return s;
        }

        void Save(string path, string text)
        {
            x.Write(path, text);
            File.SetLastWriteTimeUtc(x.At(path), clock = clock.AddMilliseconds(rnd.Next(2, 1500)));
        }

        bool Free(string path) => !Directory.Exists(x.At(path)) && !path.Split('/').SkipLast(1).Select((_, i) => string.Join("/", path.Split('/').Take(i + 1))).Any(d => File.Exists(x.At(d)));
        bool FreeInVm(string path) => !x.Vm.Files.Keys.Any(k => path.StartsWith(k + "/") || k.StartsWith(path + "/"));

        /// <returns>true jika VM dimatikan untuk snapshot, sehingga koneksinya pasti putus.</returns>
        bool Act()
        {
            var path = Paths[rnd.Next(Paths.Length)];
            int what = rnd.Next(100);
            story.Add(what + ":" + path);
            if (what < 25)
            {
                if (Free(path))
                {
                    Forget(x.Read(path));
                    Save(path, New());
                }
            }
            else if (what < 50)
            {
                if (FreeInVm(path))
                {
                    Forget(x.Vm.Get(path));
                    x.Vm.Put(path, New());
                }
            }
            else if (what < 60)
            {
                Forget(x.Read(path));
                if (File.Exists(x.At(path)))
                    File.Delete(x.At(path));
            }
            else if (what < 70)
            {
                Forget(x.Vm.Get(path));
                x.Vm.Files.Remove(path);
            }
            else if (what < 75)
            {
                var to = Paths[rnd.Next(Paths.Length)];
                if (File.Exists(x.At(path)) && Free(to) && !to.Equals(path, StringComparison.OrdinalIgnoreCase) && !to.StartsWith(path + "/"))
                {
                    Forget(x.Read(to));
                    Directory.CreateDirectory(Path.GetDirectoryName(x.At(to)));
                    for (int i = 0; ; i++)
                        try
                        {
                            File.Move(x.At(path), x.At(to), true);
                            break;
                        }
                        catch (UnauthorizedAccessException) when (i < 20) { Thread.Sleep(20); } // pemindai Windows
                }
            }
            else if (what < 80)
            {
                var to = Paths[rnd.Next(Paths.Length)];
                if (to != path && x.Vm.Files.Remove(path, out var f))
                    if (FreeInVm(to))
                    {
                        Forget(x.Vm.Get(to));
                        x.Vm.Files[to] = f;
                    }
                    else
                        x.Vm.Files[path] = f;
            }
            else if (what < 84)
            {
                if (Free(path) && FreeInVm(path))
                {
                    Forget(x.Read(path));
                    Forget(x.Vm.Get(path));
                    var same = New();
                    Save(path, same);
                    x.Vm.Put(path, same);
                }
            }
            else if (what < 88)
            {
                bool win = what < 86;
                var all = win ? Windows() : x.Vm.Files.Keys.ToDictionary(k => k, x.Vm.Get);
                foreach (var f in all.Where(f => f.Key.StartsWith("d/")))
                {
                    Forget(f.Value);
                    if (win)
                        File.Delete(x.At(f.Key));
                    else
                        x.Vm.Files.Remove(f.Key);
                }
            }
            else if (what < 91)
            {
                snapshot = new Dictionary<string, (byte[], double)>(x.Vm.Files);
                snapshotToken = x.Vm.Token;
            }
            else if (what < 94 && snapshot != null)
            {
                // Pengguna sengaja membuang isi yang hanya ada di VM.
                var elsewhere = Windows().Values.Concat(x.Kept()).ToHashSet();
                foreach (var f in x.Vm.Files.Keys.ToList())
                    if (!elsewhere.Contains(x.Vm.Get(f)))
                        Forget(x.Vm.Get(f));
                x.Vm.Files = new Dictionary<string, (byte[], double)>(snapshot);
                x.Vm.Token = snapshotToken;
            }
            else if (what < 97)
                x.Reopen();
            else if (File.Exists(x.At(".git/index.lock")))
                File.Delete(x.At(".git/index.lock"));
            else if (rnd.Next(3) == 0)
                x.Write(".git/index.lock", "");
            return what >= 88 && what < 94;
        }

        string Lost()
        {
            var have = Windows().Values.Concat(x.Vm.Files.Keys.Select(x.Vm.Get)).Concat(x.Kept()).ToHashSet();
            var lost = must.FirstOrDefault(m => !have.Contains(m));
            return lost == null ? null : lost + " hilang. log=" + string.Join(" / ", x.Logged.TakeLast(4)) + " setelah " + string.Join(" ", story);
        }

        void Sync(bool trouble)
        {
            Rounds++;
            int cut = trouble && rnd.Next(3) == 0 ? rnd.Next(1, 9) : 0, edit = trouble && rnd.Next(2) == 0 ? rnd.Next(1, 9) : 0;
            x.Vm.Before = op =>
            {
                if (--edit == 0)
                {
                    story.Add("(saat " + op + ")");
                    if (Act())
                        cut = 1;
                }
                if (--cut == 0)
                    throw new IOException("putus saat " + op);
            };
            story.Add("SINKRON" + (Environment.GetEnvironmentVariable("RINCI") == null ? "" : " W[" + string.Join(" ", Windows()) + "] V[" + string.Join(" ", x.Vm.Files.Keys.Select(k => k + "=" + x.Vm.Get(k))) + "] tunggu=" + x.Sync.Waiting.Count));
            try
            {
                var waiting = x.Sync.Waiting;
                if (waiting.Count > 0 && rnd.Next(2) == 0)
                    x.Sync.Answer(waiting.ToList(), rnd.Next(2) == 0);
                Conflicts += x.Go().TwoVersions.Count;
            }
            catch (IOException e) when (e.Message.StartsWith("putus"))
            {
                Broken++;
                story.Add("PUTUS");
                if (rnd.Next(2) == 0)
                    x.Reopen();
            }
            finally { x.Vm.Before = _ => { }; }
        }

        public string Play()
        {
            try
            {
                for (int step = 0; step < 8; step++)
                {
                    for (int n = rnd.Next(1, 5); n > 0; n--)
                        Act();
                    Sync(true);
                    if (Lost() is string lost)
                        return lost;
                }
                if (File.Exists(x.At(".git/index.lock")))
                    File.Delete(x.At(".git/index.lock"));
                SyncResult r = null;
                for (int i = 0; i < 6; i++)
                {
                    x.Sync.Answer(x.Sync.Waiting.ToList(), rnd.Next(2) == 0);
                    r = x.Go();
                    story.Add("AKHIR kirim=" + r.Sent + " ambil=" + r.Pulled.Count + " pulih=" + r.Recovered.Count + " tunggu=" + r.Waiting.Count + " terkunci=" + r.Missed.Count);
                }
                if (Lost() is string late)
                    return late;
                var win = Windows();
                // Yang dilaporkan tidak bisa disamakan (beda huruf besar-kecil, file bertemu folder) memang boleh berbeda.
                // File yang di VM sudah menjadi folder ditanyakan lagi setiap kali, karena tidak bisa dikirim.
                foreach (var f in win.Keys.Union(x.Vm.Files.Keys).Where(f => !r.Skipped.ContainsKey(f) && !(r.Waiting.Contains(f) && !FreeInVm(f))))
                    if (win.GetValueOrDefault(f) != x.Vm.Get(f))
                        return f + " tetap berbeda: Windows=" + win.GetValueOrDefault(f) + " VM=" + x.Vm.Get(f) + " lewati=" + string.Join(";", r.Skipped) + " isi=" + string.Join(",", win.Keys) + " | " + string.Join(",", x.Vm.Files.Keys) + " log=" + string.Join(" / ", x.Logged.TakeLast(5)) + " setelah " + string.Join(" ", story);
                return null;
            }
            catch (Exception e) { return e.GetType().Name + " " + e.Message + " setelah " + string.Join(" ", story) + e.StackTrace; }
        }
    }
}
