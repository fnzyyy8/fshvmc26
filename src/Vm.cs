using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace VmControl
{
    public class CmdResult
    {
        public int Code;
        public string Out = "";
        public string Err = "";
        public bool TimedOut;
        public bool Ok { get { return Code == 0 && !TimedOut; } }
        public string Message
        {
            get
            {
                if (TimedOut) return "Waktu habis.";
                var s = (Err.Trim().Length > 0 ? Err : Out).Trim();
                return s.Length > 1500 ? s.Substring(s.Length - 1500) : s;
            }
        }
    }

    public class ContainerInfo
    {
        public string Name { get; set; }
        public string Image { get; set; }
        public string State { get; set; }
        public string Status { get; set; }
        public string WorkingDir { get; set; }
        public string Ports { get; set; }
        public string Project { get; set; }
        public bool Running { get { return State == "running"; } }
        /// <summary>Baru menyala kurang dari 10 menit: dependensi atau migrasi mungkin masih berjalan.</summary>
        public bool Young { get { return Regex.IsMatch(Status ?? "", @"^Up (Less than a second|\d+ seconds?|About a minute|\d minutes)\b"); } }
        public bool Unhealthy { get { return (Status ?? "").Contains("(unhealthy)"); } }
    }

    public class VmStatus
    {
        public bool VmRunning, SshOk, DockerOk, Panic;
        public string Load = "";
        public int MemTotal, MemUsed, DiskTotal, DiskUsed;
        public List<ContainerInfo> Containers = new List<ContainerInfo>();
        /// <summary>Nama proyek -> hasil cek URL. Tidak ada = tidak dicek.</summary>
        public Dictionary<string, bool> Urls = new Dictionary<string, bool>();
        /// <summary>Proyek yang belum bisa dibuka karena container-nya baru dinyalakan.</summary>
        public HashSet<string> Starting = new HashSet<string>();
    }

    public class Vm
    {
        public readonly AppConfig Cfg;
        static readonly string Sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        public static readonly string SshExe = Path.Combine(Sys, "OpenSSH", "ssh.exe");

        public Vm(AppConfig cfg) { Cfg = cfg; }

        public string QemuExe { get { return Path.Combine(Cfg.QemuDir, "qemu", "qemu-system-x86_64.exe"); } }
        public string QemuImg { get { return Path.Combine(Cfg.QemuDir, "qemu", "qemu-img.exe"); } }
        public string Disk { get { return Path.Combine(Cfg.QemuDir, "vm", "ubuntu.qcow2"); } }
        public string Key { get { return Path.Combine(Cfg.QemuDir, "vm", "id_ed25519"); } }
        public string ConsoleLog { get { return Path.Combine(Cfg.QemuDir, "vm", "console.log"); } }

        // ---------- proses ----------

        public static Task<CmdResult> Exec(string exe, string args, int timeoutMs, Action<string> onLine, CancellationToken ct)
        {
            return Task.Run(() =>
            {
                var r = new CmdResult();
                var so = new StringBuilder(); var se = new StringBuilder();
                using (var p = new Process())
                {
                    p.StartInfo = Hidden(exe, args);
                    p.OutputDataReceived += (s, e) => { if (e.Data != null) { lock (so) so.Append(e.Data).Append('\n'); if (onLine != null) onLine(e.Data); } };
                    p.ErrorDataReceived += (s, e) => { if (e.Data != null) { lock (se) se.Append(e.Data).Append('\n'); if (onLine != null) onLine(e.Data); } };
                    p.Start();
                    p.StandardInput.Close();
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    using (ct.Register(() => TryKill(p)))
                    {
                        if (!p.WaitForExit(timeoutMs)) { r.TimedOut = true; TryKill(p); }
                        p.WaitForExit();
                    }
                    r.Code = p.ExitCode;
                }
                r.Out = so.ToString(); r.Err = se.ToString();
                return r;
            });
        }

        public static ProcessStartInfo Hidden(string exe, string args)
        {
            return new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
        }

        public static void TryKill(Process p)
        {
            try { if (!p.HasExited) p.Kill(); }
            catch (InvalidOperationException) { }
            catch (Win32Exception) { }
        }

        // ---------- ssh ----------

        public static string ShQuote(string s) { return "'" + s.Replace("'", "'\\''") + "'"; }

        public string SshOptions(bool batch)
        {
            var known = Path.Combine(Cfg.DataDir, "known_hosts").Replace('\\', '/');
            return "-i \"" + Key + "\" -p " + Cfg.SshPort +
                " -o StrictHostKeyChecking=accept-new -o \"UserKnownHostsFile=\\\"" + known + "\\\"\"" +
                " -o LogLevel=INFO -o ConnectTimeout=10 -o ServerAliveInterval=20 -o IdentitiesOnly=yes" +
                (batch ? " -o BatchMode=yes" : "");
        }

        public string Target { get { return Cfg.User + "@127.0.0.1"; } }

        /// <summary>Skrip dikirim sebagai base64 agar tidak terpengaruh aturan tanda kutip Windows.</summary>
        public static string RemoteCommand(string script, bool root)
        {
            var b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(script.Replace("\r", "")));
            return "\"" + (root ? "sudo -n " : "") + "setsid -w bash -c \\\"$(echo " + b64 + " | base64 -d)\\\"\"";
        }

        public async Task<CmdResult> Ssh(string script, int timeoutSec = 60, bool root = false, Action<string> onLine = null,
            CancellationToken ct = default(CancellationToken))
        {
            for (int attempt = 1; ; attempt++)
            {
                var r = await Exec(SshExe, SshOptions(true) + " " + Target + " " + RemoteCommand(script, root), timeoutSec * 1000, onLine, ct);
                if (attempt == 4 || r.TimedOut || ct.IsCancellationRequested || !Refused(r.Code, r.Err)) return r;
                await Task.Delay(500 * attempt);
            }
        }

        /// <summary>Ditutup sebelum login, jadi perintahnya pasti belum berjalan dan aman diulang.</summary>
        public static bool Refused(int code, string err)
        {
            return code == 255 && (err.Contains("Connection closed by 127.0.0.1") || err.Contains("kex_exchange_identification"));
        }

        public void OpenTerminal(string remoteCommand)
        {
            var args = SshOptions(false) + " -t " + Target;
            if (!string.IsNullOrEmpty(remoteCommand)) args += " \"" + remoteCommand + "\"";
            Process.Start(new ProcessStartInfo(SshExe, args) { UseShellExecute = true });
        }

        // ---------- daya ----------

        public Process FindProcess()
        {
            foreach (var p in Process.GetProcessesByName("qemu-system-x86_64"))
            {
                try
                {
                    if (string.Equals(p.MainModule.FileName, QemuExe, StringComparison.OrdinalIgnoreCase)) return p;
                }
                catch (Win32Exception) { }
                catch (InvalidOperationException) { }
                p.Dispose();
            }
            return null;
        }

        public bool IsRunning { get { using (var p = FindProcess()) return p != null; } }

        /// <summary>
        /// Port web selalu lewat tunnel SSH. Penerus port QEMU menolak koneksi yang datang bersamaan,
        /// sedangkan browser membuka banyak koneksi sekaligus (ERR_CONNECTION_REFUSED di Vite).
        /// </summary>
        public static readonly int[] WebPorts = { 8000, 5173, 8080 };

        public string QemuArgs()
        {
            var fwd = new[] { Cfg.SshPort + "-:22", "9443-:9443", "3390-:3389" };
            return "-name ubuntu-vm -accel \"tcg,thread=multi,tb-size=1024\" -cpu max -smp " + Cfg.Cpus + " -m " + Cfg.MemoryMb +
                " -drive \"file=" + Disk + ",if=virtio,cache=writeback,discard=unmap\"" +
                " -netdev \"user,id=n0," + string.Join(",", fwd.Select(f => "hostfwd=tcp:127.0.0.1:" + f)) + "\"" +
                " -device virtio-net-pci,netdev=n0 -display none -serial \"file:" + ConsoleLog + "\"";
        }

        public string ReadConsole(int maxBytes)
        {
            if (!File.Exists(ConsoleLog)) return "";
            using (var f = new FileStream(ConsoleLog, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (f.Length > maxBytes) f.Seek(-maxBytes, SeekOrigin.End);
                using (var r = new StreamReader(f, Encoding.UTF8))
                    return Regex.Replace(Regex.Replace(r.ReadToEnd().Replace("\0", ""), "\r+\n?", "\n"), @"\x1b\[[0-9;?]*[a-zA-Z]", "");
            }
        }

        public static bool HasPanic(string log) { return log.Contains("Kernel panic - not syncing"); }

        public async Task Start(Action<string> log, CancellationToken ct = default(CancellationToken))
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                if (!IsRunning)
                {
                    if (!File.Exists(QemuExe)) throw new FileNotFoundException("QEMU tidak ditemukan: " + QemuExe);
                    if (!File.Exists(Disk)) throw new FileNotFoundException("Disk VM tidak ditemukan: " + Disk);
                    log("Menyalakan VM (percobaan " + attempt + " dari 3)...");
                    // ShellExecute: VM tidak mewarisi pipa aplikasi ini dan tetap hidup saat aplikasi ditutup.
                    Process.Start(new ProcessStartInfo(QemuExe, QemuArgs()) { UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                    await Task.Delay(3000);
                }
                var limit = DateTime.UtcNow.AddMinutes(5);
                bool panic = false;
                while (DateTime.UtcNow < limit)
                {
                    if (ct.IsCancellationRequested) { log("Berhenti menunggu. VM tetap menyala."); return; }
                    if (!IsRunning) throw new Exception("QEMU berhenti sendiri. Port mungkin sudah dipakai program lain, atau RAM tidak cukup.");
                    // QEMU selalu menerima koneksi walau Ubuntu belum siap, jadi hanya login SSH yang membuktikan VM hidup.
                    var r = await Ssh("echo READY", 25);
                        if (r.Out.Contains("READY")) { log("VM siap."); return; }
                        if (r.Err.Contains("Permission denied") || r.Err.Contains("HOST IDENTIFICATION"))
                            throw new Exception("SSH menolak koneksi: " + r.Message);
                    if (HasPanic(ReadConsole(200000))) { panic = true; break; }
                    await Task.Delay(2000);
                }
                if (!panic) throw new Exception("VM menyala, tetapi SSH belum merespons setelah 5 menit. Lihat log booting.");
                log("Kernel panic saat booting. VM dihentikan untuk dicoba lagi.");
                await ForceStop();
            }
            throw new Exception("VM tetap mengalami kernel panic setelah 3 percobaan. Lihat log booting.");
        }

        /// <summary>true jika VM sudah mati; false jika masih menyala setelah batas waktu.</summary>
        public async Task<bool> Stop(Action<string> log)
        {
            using (var p = FindProcess())
            {
                if (p == null) return true;
                log("Mematikan VM dengan rapi...");
                await Ssh("poweroff", 30, true);
                return await Task.Run(() => p.WaitForExit(120000));
            }
        }

        public async Task ForceStop()
        {
            using (var p = FindProcess())
            {
                if (p == null) return;
                TryKill(p);
                if (!await Task.Run(() => p.WaitForExit(15000))) throw new Exception("Proses QEMU tidak bisa dihentikan.");
            }
        }

        // ---------- status ----------

        public const string StatusScript =
            "echo '@@load'; cut -d' ' -f1-3 /proc/loadavg\n" +
            "echo '@@mem'; free -m | awk 'NR==2{print $2, $2-$7}'\n" +
            "echo '@@disk'; df -BM --output=size,used / | tail -1 | tr -d M\n" +
            "echo '@@ps'\n" +
            "if L=$(timeout 25 docker ps -a --format '{{.Names}}\\t{{.Image}}\\t{{.State}}\\t{{.Status}}\\t{{.Label \"com.docker.compose.project.working_dir\"}}\\t{{.Ports}}' 2>/dev/null); then\n" +
            "printf '%s\\n' \"$L\"; echo '@@dockerok'; fi\n" +
            "echo '@@end'";

        public static void ParseStatus(string text, VmStatus s)
        {
            string sec = "";
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.StartsWith("@@"))
                {
                    sec = line;
                    if (sec == "@@dockerok") s.DockerOk = true;
                    if (sec == "@@end") s.SshOk = true;
                    continue;
                }
                if (line.Trim().Length == 0) continue;
                if (sec == "@@load") s.Load = line;
                else if (sec == "@@mem") Pair(line, out s.MemTotal, out s.MemUsed);
                else if (sec == "@@disk") Pair(line, out s.DiskTotal, out s.DiskUsed);
                else if (sec == "@@ps")
                {
                    var f = line.Split('\t');
                    if (f.Length < 6) continue;
                    s.Containers.Add(new ContainerInfo { Name = f[0], Image = f[1], State = f[2], Status = f[3], WorkingDir = f[4], Ports = f[5], Project = "" });
                }
            }
        }

        static void Pair(string line, out int a, out int b)
        {
            a = b = 0;
            var p = line.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length >= 2) { int.TryParse(p[0], out a); int.TryParse(p[1], out b); }
        }

        public async Task<VmStatus> GetStatus()
        {
            var s = new VmStatus { VmRunning = IsRunning };
            if (!s.VmRunning) return s;
            ParseStatus((await Ssh(StatusScript, 45)).Out, s);
            if (!s.SshOk) { s.Panic = HasPanic(ReadConsole(200000)); return s; }

            foreach (var c in s.Containers)
            {
                var pr = Cfg.Projects.FirstOrDefault(p => p.VmDir == c.WorkingDir);
                c.Project = pr != null ? pr.Name : Path.GetFileName(c.WorkingDir ?? "");
            }
            var checks = Cfg.Projects.Where(p => !string.IsNullOrWhiteSpace(p.Url) &&
                s.Containers.Any(c => c.WorkingDir == p.VmDir && c.Running)).ToList();
            var results = await Task.WhenAll(checks.Select(p => Task.Run(() => CheckUrl(p.Url))));
            for (int i = 0; i < checks.Count; i++)
            {
                s.Urls[checks[i].Name] = results[i];
                if (!results[i] && s.Containers.Any(c => c.WorkingDir == checks[i].VmDir && c.Running && c.Young)) s.Starting.Add(checks[i].Name);
            }
            return s;
        }

        static readonly HttpClient web = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(10) };

        public static bool CheckUrl(string url)
        {
            try
            {
                using (var q = new HttpRequestMessage(HttpMethod.Get, url))
                using (var r = web.Send(q, HttpCompletionOption.ResponseHeadersRead)) return (int)r.StatusCode < 500;
            }
            catch (HttpRequestException) { return false; }
            catch (TaskCanceledException) { return false; } // batas waktu habis
        }

        // ---------- docker compose ----------

        public static string Compose(ProjectConfig p, string action)
        {
            var f = string.Join("", ProjectConfig.Split(p.ComposeFiles).Select(x => " -f " + ShQuote(x)));
            return "cd " + ShQuote(p.VmDir) + " && docker compose" + f + " " + action;
        }

        public static bool SafeName(string n) { return Regex.IsMatch(n ?? "", @"^[A-Za-z0-9][A-Za-z0-9_.@:\\-]*\z"); }

        // ---------- snapshot ----------

        public async Task<List<string>> Snapshots()
        {
            var r = await Exec(QemuImg, "snapshot -U -l \"" + Disk + "\"", 30000, null, CancellationToken.None);
            if (!r.Ok) throw new Exception(r.Message);
            return ParseSnapshots(r.Out);
        }

        public static List<string> ParseSnapshots(string text)
        {
            return text.Split('\n').Select(l => Regex.Match(l, @"^\s*\d+\s+(\S+)\s")).Where(m => m.Success)
                .Select(m => m.Groups[1].Value).ToList();
        }

        public async Task Snapshot(string flag, string name)
        {
            if (IsRunning) throw new Exception("Matikan VM dulu. Snapshot saat VM menyala bisa merusak disk.");
            if (!Regex.IsMatch(name, @"^[A-Za-z][A-Za-z0-9_-]{0,60}\z")) throw new Exception("Nama snapshot: diawali huruf, lalu huruf, angka, minus, atau garis bawah.");
            var r = await Exec(QemuImg, "snapshot " + flag + " " + name + " \"" + Disk + "\"", 600000, null, CancellationToken.None);
            if (!r.Ok) throw new Exception(r.Message);
        }
    }

    /// <summary>Membuka port VM di 127.0.0.1 lewat SSH, untuk port yang belum diteruskan QEMU.</summary>
    public class Tunnels : IDisposable
    {
        readonly Vm vm;
        readonly Dictionary<int, Process> procs = new Dictionary<int, Process>();
        public bool UseWebPorts = true;
        public Tunnels(Vm vm) { this.vm = vm; }

        public static HashSet<int> Listening()
        {
            return new HashSet<int>(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Select(e => e.Port));
        }

        /// <summary>Mengembalikan port yang tidak bisa dibuka karena sudah dipakai proses lain.</summary>
        public List<int> Ensure()
        {
            lock (procs)
            {
                var want = new HashSet<int>(vm.Cfg.Projects.SelectMany(p => p.PortList()));
                if (UseWebPorts) want.UnionWith(Vm.WebPorts);
                foreach (var p in vm.Cfg.Projects)
                {
                    Uri u;
                    if (Uri.TryCreate(p.Url, UriKind.Absolute, out u) && u.Host == "127.0.0.1" && u.Port >= 1024) want.Add(u.Port);
                }
                want.Remove(vm.Cfg.SshPort); want.Remove(9443); want.Remove(3390); // diteruskan QEMU
                if (vm.Cfg.DockerTunnel) want.Add(2375);
                foreach (var port in procs.Keys.ToList())
                {
                    bool dead = procs[port].HasExited;
                    if (!dead && want.Contains(port)) continue;
                    Vm.TryKill(procs[port]); procs[port].Dispose(); procs.Remove(port);
                }
                var used = Listening();
                foreach (var port in want.Where(p => !procs.ContainsKey(p) && !used.Contains(p)))
                {
                    var dest = port == 2375 && vm.Cfg.DockerTunnel ? "/var/run/docker.sock" : "127.0.0.1:" + port;
                    procs[port] = Process.Start(new ProcessStartInfo(Vm.SshExe,
                        vm.SshOptions(true) + " -N -n -o ExitOnForwardFailure=yes -L 127.0.0.1:" + port + ":" + dest + " " + vm.Target)
                        { UseShellExecute = false, CreateNoWindow = true });
                }
                return want.Where(p => p != 2375 && !procs.ContainsKey(p)).ToList();
            }
        }

        public void Dispose()
        {
            lock (procs)
            {
                foreach (var p in procs.Values) { Vm.TryKill(p); p.Dispose(); }
                procs.Clear();
            }
        }
    }

    /// <summary>Membandingkan dua status dan menghasilkan pesan masalah. Hanya memberi tahu, tidak me-restart.</summary>
    public class Watchdog
    {
        VmStatus prev;
        int sshFails;
        readonly Dictionary<string, int> urlFails = new Dictionary<string, int>();
        readonly HashSet<string> urlWasOk = new HashSet<string>();

        /// <summary>Dipakai setelah aksi pengguna, supaya perubahan yang disengaja tidak dilaporkan.</summary>
        public void Reset(VmStatus s) { prev = s; sshFails = 0; urlFails.Clear(); }

        public List<string> Check(VmStatus s)
        {
            var m = new List<string>();
            var old = prev;
            if (!s.VmRunning)
            {
                if (old != null && old.VmRunning) m.Add("VM mati di luar kendali aplikasi.");
                sshFails = 0; prev = s; return m;
            }
            if (!s.SshOk)
            {
                sshFails++;
                if (sshFails == 3) m.Add(s.Panic ? "VM crash (kernel panic). Tekan Restart." : "VM menyala, tetapi tidak merespons.");
                return m; // prev dipertahankan agar container dibandingkan dengan status baik terakhir
            }
            sshFails = 0;
            if (old != null && old.SshOk)
            {
                if (old.DockerOk && !s.DockerOk) m.Add("Docker di VM berhenti merespons.");
                if (old.DockerOk && s.DockerOk)
                    foreach (var o in old.Containers)
                    {
                        var n = s.Containers.FirstOrDefault(c => c.Name == o.Name);
                        if (o.Running && (n == null || !n.Running)) m.Add("Container " + o.Name + " berhenti" + (n == null ? "." : ": " + n.Status));
                        else if (n != null && n.Unhealthy && !o.Unhealthy) m.Add("Container " + o.Name + " tidak sehat.");
                    }
            }
            foreach (var u in s.Urls)
            {
                if (u.Value) { urlWasOk.Add(u.Key); urlFails[u.Key] = 0; continue; }
                if (s.Starting.Contains(u.Key)) { urlFails[u.Key] = 0; continue; }
                int k; urlFails.TryGetValue(u.Key, out k); urlFails[u.Key] = ++k;
                if (k == 3 && urlWasOk.Contains(u.Key)) m.Add("Aplikasi " + u.Key + " tidak bisa dibuka.");
            }
            prev = s;
            return m;
        }
    }
}
