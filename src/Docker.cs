using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace VmControl
{
    public enum Health { Off, Ok, Warn, Bad }
    public enum LogLevel { Normal, Warn, Error }

    public class InfoRow { public string Name { get; set; } public string Value { get; set; } }

    public class StatRow
    {
        public string Name { get; set; } public string Cpu { get; set; } public string Mem { get; set; }
        public string MemPercent { get; set; } public string Net { get; set; } public string Disk { get; set; } public string Pids { get; set; }
    }

    /// <summary>Membaca keluaran Docker. Tidak bergantung pada tampilan, supaya bisa diuji.</summary>
    public static class DockerInfo
    {
        public static Health Of(ContainerInfo c)
        {
            if (c.State == "restarting" || c.State == "dead") return Health.Bad;
            if (c.Running) return c.Unhealthy || (c.Status ?? "").Contains("(health: starting)") ? Health.Warn : Health.Ok;
            if (c.State == "paused") return Health.Warn;
            var m = Regex.Match(c.Status ?? "", @"^Exited \((\d+)\)");
            // 137 dan 143: dihentikan lewat docker stop, bukan error.
            return m.Success && m.Groups[1].Value != "0" && m.Groups[1].Value != "137" && m.Groups[1].Value != "143" ? Health.Bad : Health.Off;
        }

        /// <param name="url">null jika alamat aplikasi tidak dicek.</param>
        public static Health Of(List<ContainerInfo> cs, bool? url)
        {
            var h = cs.Select(Of).ToList();
            if (h.Contains(Health.Bad)) return Health.Bad;
            if (!cs.Any(c => c.Running)) return Health.Off;
            return h.Contains(Health.Warn) || url == false || cs.Any(c => !c.Running) ? Health.Warn : Health.Ok;
        }

        public static string Clean(string line)
        {
            return Regex.Replace(line, @"\x1b\[[0-9;?]*[a-zA-Z]|\x1b\][^\x07]*\x07|[\x00-\x08\x0b-\x1f]", "");
        }

        public static LogLevel LevelOf(string line)
        {
            var s = Regex.Replace(line, @"\b(0|no) (errors?|failed|warnings?|vulnerabilities)\b", "", RegexOptions.IgnoreCase);
            if (Regex.IsMatch(s, @"\b(errors?|exception|fatal|failed|panic|critical|emergency|gagal)\b|\bHTTP/[\d.]+"" 5\d\d\b", RegexOptions.IgnoreCase)) return LogLevel.Error;
            return Regex.IsMatch(s, @"\b(warn|warning|deprecated)\b", RegexOptions.IgnoreCase) ? LogLevel.Warn : LogLevel.Normal;
        }

        const string Hidden = "••••••";

        public static string MaskEnv(string entry)
        {
            int i = entry.IndexOf('=');
            if (i < 0) return entry;
            var key = entry.Substring(0, i); var val = entry.Substring(i + 1);
            if (val.Length > 0 && Regex.IsMatch(key, "PASS|PWD|SECRET|TOKEN|KEY|CREDENTIAL|DSN|AUTH|SALT", RegexOptions.IgnoreCase)) return key + "=" + Hidden;
            return key + "=" + MaskText(val);
        }

        /// <summary>Menyamarkan password di dalam alamat (user:sandi@host) dan argumen (--password=...).</summary>
        public static string MaskText(string s)
        {
            s = Regex.Replace(s, @"(://[^:/@\s]*:)[^@\s]+@", "$1" + Hidden + "@");
            return Regex.Replace(s, @"((?:pass(?:word|wd)?|secret|token|key)[\w-]*[=:]\s*)[^\s,;]+", "$1" + Hidden, RegexOptions.IgnoreCase);
        }

        static object Plain(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object: return e.EnumerateObject().GroupBy(p => p.Name).ToDictionary(g => g.Key, g => Plain(g.Last().Value));
                case JsonValueKind.Array: return e.EnumerateArray().Select(Plain).ToArray();
                case JsonValueKind.String: return e.GetString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                case JsonValueKind.Number: return e.GetRawText();
                default: return null;
            }
        }

        static object Get(object o, params string[] path)
        {
            foreach (var p in path)
            {
                var d = o as Dictionary<string, object>;
                if (d == null || !d.TryGetValue(p, out o)) return null;
            }
            return o;
        }
        static IEnumerable<object> List(object o) { var l = o as IEnumerable; return l == null || o is string ? new object[0] : l.Cast<object>(); }
        static string Str(object o) { return Convert.ToString(o); }
        static string Time(object o)
        {
            DateTime t;
            return DateTime.TryParse(Str(o), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out t) && t.Year > 1 ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : "-";
        }

        public static List<InfoRow> ParseInspect(string json)
        {
            object c;
            using (var doc = JsonDocument.Parse(json)) c = List(Plain(doc.RootElement)).First();
            var r = new List<InfoRow>();
            Action<string, string> add = (n, v) => r.Add(new InfoRow { Name = n, Value = string.IsNullOrWhiteSpace(v) ? "-" : v });
            add("Image", Str(Get(c, "Config", "Image")));
            add("ID", Str(Get(c, "Id")).PadRight(12).Substring(0, 12).Trim());
            add("Status", Str(Get(c, "State", "Status")) + (Get(c, "State", "Health", "Status") != null ? ", " + Get(c, "State", "Health", "Status") : ""));
            if (Str(Get(c, "State", "Running")) != "True") add("Kode keluar", Str(Get(c, "State", "ExitCode")) + (Str(Get(c, "State", "OOMKilled")) == "True" ? " (kehabisan RAM)" : ""));
            if (Str(Get(c, "State", "Error")) != "") add("Error", Str(Get(c, "State", "Error")));
            add("Dibuat", Time(Get(c, "Created")));
            add("Dinyalakan", Time(Get(c, "State", "StartedAt")));
            add("Restart", Str(Get(c, "RestartCount")) + " kali, aturan: " + Str(Get(c, "HostConfig", "RestartPolicy", "Name")));
            add("Perintah", MaskText(string.Join(" ", List(Get(c, "Config", "Entrypoint")).Concat(List(Get(c, "Config", "Cmd"))).Select(Str))));
            add("Folder kerja", Str(Get(c, "Config", "WorkingDir")));
            var ports = Get(c, "HostConfig", "PortBindings") as Dictionary<string, object>;
            add("Port", ports == null ? "" : string.Join("\n", ports.Select(p => string.Join(", ", List(p.Value).Select(b => Str(Get(b, "HostPort")))) + " → " + p.Key)));
            var nets = Get(c, "NetworkSettings", "Networks") as Dictionary<string, object>;
            add("Jaringan", nets == null ? "" : string.Join("\n", nets.Select(n => n.Key + "  " + Str(Get(n.Value, "IPAddress")))));
            add("Volume", string.Join("\n", List(Get(c, "Mounts")).Select(m => (Str(Get(m, "Type")) == "volume" ? Str(Get(m, "Name")) : Str(Get(m, "Source"))) + " → " + Str(Get(m, "Destination")))));
            add("Variabel", string.Join("\n", List(Get(c, "Config", "Env")).Select(Str).OrderBy(x => x, StringComparer.Ordinal).Select(MaskEnv)));
            return r;
        }

        public const string StatsFormat = "{{.Name}}\\t{{.CPUPerc}}\\t{{.MemUsage}}\\t{{.MemPerc}}\\t{{.NetIO}}\\t{{.BlockIO}}\\t{{.PIDs}}";

        public static List<StatRow> ParseStats(string text)
        {
            return text.Split('\n').Select(l => l.TrimEnd('\r').Split('\t')).Where(f => f.Length == 7)
                .Select(f => new StatRow { Name = f[0], Cpu = f[1], Mem = f[2], MemPercent = f[3], Net = f[4], Disk = f[5], Pids = f[6] })
                .OrderBy(s => s.Name, StringComparer.Ordinal).ToList();
        }
    }

    /// <summary>Mengikuti log secara langsung. Proses di VM ikut berhenti saat koneksi ditutup.</summary>
    public class LogStream : IDisposable
    {
        readonly Process p;
        readonly System.Threading.Timer alive;
        volatile bool closed;
        public bool Ended { get { try { return p.HasExited; } catch (InvalidOperationException) { return true; } } }

        /// <summary>
        /// "docker logs -f" yang sepi tidak sadar koneksinya putus dan akan menumpuk di VM.
        /// Karena itu stdin dipakai sebagai penanda: begitu tertutup, atau tidak ada tanda hidup selama
        /// "idle" detik (aplikasi mati mendadak), seluruh grup prosesnya dihentikan.
        /// </summary>
        public static string Script(string command, int idle = 90)
        {
            return "exec 3<&0\n{ while read -r -t " + idle + " _ <&3; do :; done; kill -TERM -- -$$; } >/dev/null 2>&1 &\n{ " + command + "; } 2>&1 </dev/null 3<&-";
        }

        public LogStream(Vm vm, string command, Action<string> onLine)
        {
            p = new Process { StartInfo = Vm.Hidden(Vm.SshExe, vm.SshOptions(true) + " " + vm.Target + " " + Vm.RemoteCommand(Script(command), false)) };
            DataReceivedEventHandler h = (s, e) => { if (e.Data != null && !closed) onLine(e.Data); };
            p.OutputDataReceived += h; p.ErrorDataReceived += h;
            p.Start();
            p.BeginOutputReadLine(); p.BeginErrorReadLine();
            alive = new System.Threading.Timer(x => Beat(), null, 25000, 25000);
        }

        void Beat()
        {
            try { if (!closed) { p.StandardInput.Write("\n"); p.StandardInput.Flush(); } }
            catch (System.IO.IOException) { }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        public void Dispose()
        {
            if (closed) return;
            closed = true; alive.Dispose();
            // Tutup stdin, jangan langsung dimatikan: QEMU tidak meneruskan koneksi yang diputus paksa ke VM.
            try { p.StandardInput.Close(); } catch (System.IO.IOException) { }
            System.Threading.Tasks.Task.Run(() => { if (!p.WaitForExit(10000)) Vm.TryKill(p); p.Dispose(); });
        }
    }
}
