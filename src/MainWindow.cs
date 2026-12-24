using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using WF = System.Windows.Forms;

namespace VmControl
{
    public class Tile { public string Title { get; set; } public string Value { get; set; } public Brush Color { get; set; } }
    public class ServiceRow { public string Name { get; set; } public string State { get; set; } public string Desc { get; set; } }

    public partial class MainUi
    {
        static readonly Brush Green = Freeze("#2E9E5B"), Red = Freeze("#CF3A30"), Amber = Freeze("#D98A00"), Gray = Freeze("#9AA5B1");
        static Brush Freeze(string c) { var b = (Brush)new BrushConverter().ConvertFromString(c); b.Freeze(); return b; }

        readonly AppConfig cfg;
        readonly Vm vm;
        readonly Tunnels tunnels;
        readonly Watchdog dog = new Watchdog();
        readonly Dictionary<ProjectConfig, ProjectSync> syncs = new Dictionary<ProjectConfig, ProjectSync>();
        readonly Window w;
        readonly WF.NotifyIcon tray = new WF.NotifyIcon();
        readonly SemaphoreSlim polling = new SemaphoreSlim(1, 1);
        VmStatus st = new VmStatus();
        bool wasOk; int misses;
        bool busy, quitting, loaded, trayHint, pumping, logLoading;
        CancellationTokenSource cancel;
        string lastSyncError = "", blockedPorts = "";

        T F<T>(string n) where T : class { return (T)w.FindName(n); }
        Button B(string n) { return F<Button>(n); }

        public MainUi(AppConfig c)
        {
            cfg = c; vm = new Vm(c); tunnels = new Tunnels(vm);
            w = (Window)App.Xaml("MainWindow.xaml");
            Wire();
        }

        // ---------- kerangka ----------

        public void Begin(bool hidden, string shots)
        {
            // Windows memilih sendiri ukuran yang pas dari app.ico untuk judul jendela, taskbar, dan tray.
            using (var s = Logo()) tray.Icon = new System.Drawing.Icon(s, WF.SystemInformation.SmallIconSize);
            tray.Text = "VM Control"; tray.Visible = true;
            using (var s = Logo()) w.Icon = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var m = new WF.ContextMenuStrip();
            m.Items.Add("Buka VM Control", null, (s, e) => Show());
            var locked = new[] {
                m.Items.Add("Start", null, (s, e) => StartAll()),
                m.Items.Add("Stop", null, (s, e) => { Show(); if (Ask("Hentikan proyek dan matikan VM?")) StopAll(); }),
                m.Items.Add("Keluar (VM tetap berjalan)", null, (s, e) => Quit()) };
            m.Opening += (s, e) => { foreach (var i in locked) i.Enabled = !busy && w.OwnedWindows.Count == 0; };
            tray.ContextMenuStrip = m;
            tray.DoubleClick += (s, e) => Show();
            tray.BalloonTipClicked += (s, e) => Show();
            Log("VM Control dibuka.");
            if (!hidden) Show();
            RefreshLists();
            PollLoop(); PumpLoop();
            if (shots != null) Shots(shots);
        }

        /// <summary>Tanpa UseShellExecute, .NET mencoba menjalankan alamat sebagai file.</summary>
        static void OpenUrl(string url) { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        static Stream Logo() { return System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico"); }

        public void Show()
        {
            w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate();
        }

        void Quit()
        {
            if (busy && !Ask("Masih ada pekerjaan berjalan. Tetap keluar?")) return;
            quitting = true; StopStream(); tray.Visible = false; tray.Dispose();
            foreach (var s in syncs.Values) s.Dispose();
            tunnels.Dispose();
            Application.Current.Shutdown();
        }

        bool Ask(string q) { return MessageBox.Show(w, q, "VM Control", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes; }

        public void Log(string s)
        {
            if (!w.Dispatcher.CheckAccess()) { w.Dispatcher.BeginInvoke(new Action(() => Log(s))); return; }
            var line = DateTime.Now.ToString("HH:mm:ss") + "  " + s;
            Append(F<TextBox>("Activity"), line);
            if (busy) Append(F<TextBox>("BusyLog"), line);
            try
            {
                var f = new FileInfo(Path.Combine(cfg.DataDir, "app.log"));
                if (f.Exists && f.Length > 5000000) f.Delete();
                File.AppendAllText(f.FullName, DateTime.Now.ToString("yyyy-MM-dd ") + line + "\r\n", Encoding.UTF8);
            }
            catch (IOException) { }
        }

        static void Append(TextBox t, string line)
        {
            if (t.Text.Length > 200000) t.Text = t.Text.Substring(t.Text.Length - 100000);
            t.AppendText(line + "\n"); t.ScrollToEnd();
        }

        void Notify(string s)
        {
            Log("PERINGATAN: " + s);
            if (cfg.Notify) tray.ShowBalloonTip(10000, "VM Control", s, WF.ToolTipIcon.Warning);
        }

        /// <summary>Menjalankan satu pekerjaan dalam satu waktu, menampilkan progres dan kesalahannya.</summary>
        async Task Op(string name, Func<CancellationToken, Task> work, bool cancellable = true, bool console = false)
        {
            if (busy) { Log("Tunggu pekerjaan sebelumnya selesai."); return; }
            busy = true; cancel = new CancellationTokenSource();
            Lock(true, cancellable);
            F<TextBox>("BusyLog").Clear();
            F<Border>("BusyPanel").Visibility = console ? Visibility.Collapsed : Visibility.Visible; // progres terlihat tanpa pindah halaman
            F<TextBlock>("StatusText").Text = name + "...";
            string end = name + ": selesai";
            try { await work(cancel.Token); if (cancel.IsCancellationRequested) end = name + ": dibatalkan"; }
            catch (Exception e) { end = name + ": gagal. " + e.Message; if (!w.IsVisible) Notify(end); }
            try { await Refresh(false); }
            catch (Exception e) { Log("Gagal membaca status: " + e.Message); }
            busy = false;
            Lock(false, false);
            F<Border>("BusyPanel").Visibility = Visibility.Collapsed;
            F<TextBlock>("StatusText").Text = end.Split('\n')[0]; F<TextBlock>("StatusText").ToolTip = end;
            Log(end);
        }

        /// <summary>Selama ada proses, hanya Batalkan yang bisa ditekan. Halaman lain dan menu tray ikut terkunci.</summary>
        void Lock(bool on, bool cancellable)
        {
            F<StackPanel>("PowerBar").IsEnabled = !on; F<TabControl>("Tabs").IsEnabled = !on;
            F<ProgressBar>("Busy").Visibility = on ? Visibility.Visible : Visibility.Hidden;
            F<TextBlock>("LockHint").Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            B("BtnCancel").Visibility = on && cancellable ? Visibility.Visible : Visibility.Collapsed;
            B("BtnCancel").IsEnabled = true;
        }

        // ---------- pemantauan ----------

        async void PollLoop()
        {
            while (!quitting)
            {
                if (!busy) try { await Refresh(true); } catch (Exception e) { Log("Gagal membaca status: " + e.Message); }
                await Task.Delay(w.IsVisible ? 10000 : 30000);
            }
        }

        async Task Refresh(bool watch)
        {
            await polling.WaitAsync();
            try
            {
                var s = await vm.GetStatus();
                if (quitting) return;
                if (watch && busy) return; // aksi dimulai di tengah pengecekan
                // Satu kegagalan koneksi belum berarti VM bermasalah: tampilkan status baik terakhir dulu.
                misses = s.VmRunning && !s.SshOk ? misses + 1 : 0;
                wasOk = s.VmRunning && (wasOk || s.SshOk);
                if (!(watch && misses == 1 && st.SshOk && !s.Panic)) st = s;
                loaded = true;
                if (watch) foreach (var m in dog.Check(s)) Notify(m); else dog.Reset(s);
                if (s.SshOk)
                {
                    var blocked = string.Join(", ", await Task.Run(() => tunnels.Ensure()));
                    if (blocked != blockedPorts && blocked != "")
                        Log("Port " + blocked + " sudah dipakai proses lain. Kalau VM dinyalakan oleh versi lama atau Ubuntu VM.bat, tekan Restart supaya halaman web tidak gagal dimuat.");
                    blockedPorts = blocked;
                }
                RefreshLists();
            }
            finally { polling.Release(); }
        }

        async void PumpLoop()
        {
            while (!quitting)
            {
                await Task.Delay(1000);
                if (!st.SshOk || pumping) continue;
                pumping = true; bool failed = false;
                foreach (var p in cfg.Projects.Where(x => x.AutoSync).ToList())
                {
                    try { var s = SyncOf(p); s.Watch(); await Task.Run(() => s.Pump()); lastSyncError = ""; }
                    catch (Exception e)
                    {
                        if (e.Message != lastSyncError) Log(p.Name + ": sinkronisasi gagal. " + e.Message);
                        lastSyncError = e.Message; failed = true;
                    }
                }
                if (failed) await Task.Delay(10000);
                pumping = false;
                if (DetailVisible(1) && SelProject != null) LoadInfo();
            }
        }

        ProjectSync SyncOf(ProjectConfig p)
        {
            ProjectSync s;
            if (!syncs.TryGetValue(p, out s)) syncs[p] = s = new ProjectSync(vm, p, Log);
            return s;
        }

        void RefreshLists()
        {
            bool bad = st.VmRunning && (!st.SshOk || !st.DockerOk || st.Containers.Any(c => c.Unhealthy) || st.Urls.Any(u => !u.Value && !st.Starting.Contains(u.Key)));
            F<System.Windows.Shapes.Ellipse>("Dot").Fill = !loaded || !st.VmRunning ? Gray : st.Panic ? Red : bad ? Amber : Green;
            F<TextBlock>("Headline").Text = !loaded ? "Memeriksa VM..." : !st.VmRunning ? "VM mati" : st.Panic ? "VM crash" :
                !st.SshOk ? wasOk ? "Koneksi ke VM terputus" : "VM sedang booting" : !st.DockerOk ? "Docker bermasalah" : bad ? "Ada yang perlu dicek" : "Berjalan normal";
            F<TextBlock>("SubHead").Text = !loaded ? "" : !st.VmRunning ? "Tekan Start untuk menyalakan VM dan proyek yang ditandai." : st.Panic ? "Tekan Restart untuk mencoba lagi." :
                !st.SshOk ? wasOk ? "VM masih menyala. Mencoba menyambung lagi..." : "Tunggu sampai Ubuntu siap. Rinciannya ada di menu VM, Log sistem." : st.Containers.Count(c => c.Running) + " dari " + st.Containers.Count + " container berjalan. Beban CPU: " + st.Load;
            B("BtnStart").IsEnabled = B("BtnRestart").IsEnabled = B("BtnStop").IsEnabled = loaded;

            Func<string, string, Brush, Tile> t = (a, b, c) => new Tile { Title = a, Value = b, Color = c };
            var tiles = new List<Tile> {
                t("VM", st.VmRunning ? st.Panic ? "Crash" : "Menyala" : "Mati", st.VmRunning ? st.Panic ? Red : Green : Gray),
                t("Docker", st.DockerOk ? "Aktif" : st.SshOk ? "Bermasalah" : "-", st.DockerOk ? Green : st.SshOk ? Red : Gray),
                t("RAM", st.SshOk ? Gb(st.MemUsed) + " / " + Gb(st.MemTotal) + " GB" : "-", Level(st.MemUsed, st.MemTotal)),
                t("Disk", st.SshOk ? Gb(st.DiskUsed) + " / " + Gb(st.DiskTotal) + " GB" : "-", Level(st.DiskUsed, st.DiskTotal)) };
            F<ItemsControl>("Tiles").ItemsSource = tiles;

            RefreshNav();

            var src = F<ComboBox>("LogSource"); var keep = src.SelectedItem as string;
            var items = new List<string> { "Booting VM", "Sistem Ubuntu", "Aplikasi VM Control" };
            if (!items.SequenceEqual(src.Items.Cast<string>())) { src.ItemsSource = items; src.SelectedItem = items.Contains(keep) ? keep : items[0]; }
            var dir = F<ComboBox>("CmdDir"); keep = dir.SelectedItem as string;
            items = new[] { "/home/" + cfg.User }.Concat(cfg.Projects.Select(p => p.VmDir)).ToList();
            if (!items.SequenceEqual(dir.Items.Cast<string>())) { dir.ItemsSource = items; dir.SelectedItem = items.Contains(keep) ? keep : items[0]; }
        }

        static string Gb(int mb) { return (mb / 1024.0).ToString("0.0"); }
        static Brush Level(int used, int total) { return total == 0 ? Gray : used > total * 0.92 ? Red : used > total * 0.8 ? Amber : Green; }

        /// <summary>Mengganti isi tabel tanpa menghilangkan baris yang dipilih.</summary>
        static void Fill<T>(DataGrid g, List<T> rows, Func<object, string> key)
        {
            Func<T, string> flat = r => string.Join("|", typeof(T).GetProperties().Select(p => Convert.ToString(p.GetValue(r, null))));
            var old = g.ItemsSource as List<T>;
            if (old != null && old.Select(flat).SequenceEqual(rows.Select(flat))) return;
            var sel = new HashSet<string>(g.SelectedItems.Cast<object>().Select(key));
            g.ItemsSource = rows;
            foreach (var r in rows.Where(r => sel.Contains(key(r))))
                if (g.SelectionMode == DataGridSelectionMode.Single) g.SelectedItem = r; else g.SelectedItems.Add(r);
        }

        // ---------- aksi utama ----------

        async void StartAll()
        {
            await Op("Start", async ct =>
            {
                await vm.Start(Log, ct);
                if (ct.IsCancellationRequested) return;
                await Refresh(false);
                var failed = new List<string>();
                foreach (var p in cfg.Projects.Where(x => x.AutoStart).ToList())
                {
                    if (ct.IsCancellationRequested) return;
                    try { await Up(p, "up -d", ct); }
                    catch (Exception e) { failed.Add(p.Name); Log(p.Name + ": " + e.Message); }
                }
                if (failed.Count > 0) throw new Exception("VM menyala, tetapi proyek ini gagal dijalankan: " + string.Join(", ", failed) + ". Lihat Aktivitas.");
            });
        }

        async Task Up(ProjectConfig p, string action, CancellationToken ct)
        {
            if (p.AutoSync) await DoSync(p, false);
            if (ct.IsCancellationRequested) return;
            Log(p.Name + ": docker compose " + action + ". Pertama kali bisa lama.");
            await Stream(Vm.Compose(p, action), false, 7200, ct);
        }

        async Task DoSync(ProjectConfig p, bool force)
        {
            var r = await Task.Run(() => SyncOf(p).Full(force));
            Log(p.Name + ": " + r.Sent + " file dikirim ke VM.");
            if (r.Conflicts.Count > 0) Log(p.Name + ": " + r.Conflicts.Count + " file tidak ditimpa karena lebih baru di VM: " + string.Join(", ", r.Conflicts.Take(10)));
        }

        /// <summary>Menjalankan perintah VM, menampilkan keluarannya, dan menghentikan prosesnya di VM jika dibatalkan.</summary>
        async Task Stream(string script, bool root, int timeoutSec, CancellationToken ct, Action<string> to = null)
        {
            string pid = null;
            Action<string> line = l =>
            {
                if (l.StartsWith("@@PID ")) { pid = l.Substring(6).Trim(); return; }
                if (ct.IsCancellationRequested && l.StartsWith("setsid: child")) return;
                if (to == null) Log("  " + l); else w.Dispatcher.BeginInvoke(new Action(() => to(l)));
            };
            using (ct.Register(() =>
            {
                if (pid != null && Regex.IsMatch(pid, @"^\d+\z")) _ = vm.Ssh("kill -TERM -- -" + pid, 20, true);
            }))
            {
                // Beri waktu proses di VM berhenti sendiri sebelum koneksinya diputus.
                var late = new CancellationTokenSource();
                using (ct.Register(() => late.CancelAfter(15000)))
                {
                    var r = await vm.Ssh("echo \"@@PID $$\"\n" + script, timeoutSec, root, line, late.Token);
                    if (!ct.IsCancellationRequested && !r.Ok) throw new Exception(r.TimedOut ? "Waktu habis." : "Kode keluar " + r.Code + ". " + r.Message.Split('\n').Last());
                }
            }
        }

        async Task<bool> StopCore(CancellationToken ct)
        {
            if (st.SshOk)
                foreach (var p in cfg.Projects.Where(x => st.Containers.Any(c => c.WorkingDir == x.VmDir && c.Running)).ToList())
                {
                    Log("Menghentikan " + p.Name + "...");
                    try { await Stream(Vm.Compose(p, "stop"), false, 180, ct); }
                    catch (Exception e) { Log(p.Name + ": " + e.Message); }
                    if (ct.IsCancellationRequested) return false;
                }
            if (ct.IsCancellationRequested) return false;
            // Setelah perintah mati dikirim, prosesnya tidak bisa ditarik kembali.
            B("BtnCancel").Visibility = Visibility.Collapsed; F<TextBlock>("StatusText").Text = "Mematikan VM, tidak bisa dibatalkan lagi...";
            if (await vm.Stop(Log)) return true;
            if (!Ask("VM tidak mau mati setelah 2 menit. Matikan paksa?\n\nIni seperti mencabut kabel listrik: data yang belum tersimpan, termasuk database, bisa rusak.")) return false;
            await vm.ForceStop();
            return true;
        }

        async void StopAll()
        {
            await Op("Stop", async ct => { if (!await StopCore(ct) && !ct.IsCancellationRequested) throw new Exception("VM masih menyala."); });
        }

        async void RestartAll()
        {
            if (!Ask("Restart seluruh VM? Semua container dan terminal di VM akan terputus.\n\nUntuk satu aplikasi saja, gunakan Restart pada proyek itu.")) return;
            bool ok = false;
            await Op("Mematikan VM", async ct => { ok = await StopCore(ct); if (!ok && !ct.IsCancellationRequested) throw new Exception("VM masih menyala."); });
            if (ok) StartAll();
        }

        // ---------- tombol ----------

        void Wire()
        {
            w.Closing += (s, e) =>
            {
                if (quitting) return;
                e.Cancel = true; w.Hide();
                if (!trayHint) { trayHint = true; tray.ShowBalloonTip(4000, "VM Control", "Masih berjalan di sini dan terus memantau VM.", WF.ToolTipIcon.Info); }
            };
            B("BtnStart").Click += (s, e) => StartAll();
            B("BtnStop").Click += (s, e) => { if (Ask("Hentikan proyek dan matikan VM?")) StopAll(); };
            B("BtnRestart").Click += (s, e) => RestartAll();
            B("BtnCancel").Click += (s, e) => { if (cancel != null) { cancel.Cancel(); B("BtnCancel").IsEnabled = false; F<TextBlock>("StatusText").Text = "Membatalkan..."; } };
            B("BtnTerm").Click += (s, e) => vm.OpenTerminal(null);
            B("BtnTermRoot").Click += (s, e) => vm.OpenTerminal("sudo -i");
            B("BtnPortainer").Click += (s, e) => OpenUrl("https://127.0.0.1:9443");
            B("BtnDesktop").Click += (s, e) => Process.Start("mstsc.exe", "/v:127.0.0.1:3390");

            WireProjectPage();
            F<WrapPanel>("ServiceBar").AddHandler(Button.ClickEvent, new RoutedEventHandler((s, e) => ServiceAction((string)((Button)e.OriginalSource).Tag)));

            F<TabControl>("Tabs").SelectionChanged += (s, e) =>
            {
                if (e.OriginalSource != s) return;
                LoadDetail(); LoadLog();
                if (F<TabItem>("SystemTab").IsSelected && F<DataGrid>("ServiceGrid").Items.Count == 0) LoadServices();
                if (F<TabItem>("SettingsTab").IsSelected) LoadSettings();
            };
            F<TabControl>("VmTabs").SelectionChanged += (s, e) => { if (e.OriginalSource == s) LoadLog(); };
            F<ComboBox>("LogSource").SelectionChanged += (s, e) => LoadLog();
            B("LogRefresh").Click += (s, e) => LoadLog();
            var lt = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
            lt.Tick += (s, e) => { if (w.IsVisible && F<CheckBox>("SysFollow").IsChecked == true) LoadLog(); };
            lt.Start();

            B("CmdRun").Click += (s, e) => RunCommand();
            F<TextBox>("CmdText").KeyDown += (s, e) => { if (e.Key == Key.Enter) RunCommand(); };
            B("BtnUpdate").Click += (s, e) =>
            {
                if (Ask("Perbarui semua paket Ubuntu di VM? Docker dan container bisa ikut restart."))
                    InConsole("apt update && apt upgrade", "export DEBIAN_FRONTEND=noninteractive; apt-get update && apt-get -y -o Dpkg::Options::=--force-confold upgrade", true);
            };
            B("BtnPrune").Click += (s, e) =>
            {
                if (Ask("Hapus cache build dan image tanpa nama? Container, volume, dan database tidak disentuh."))
                    InConsole("docker image prune && docker builder prune", "docker image prune -f && docker builder prune -f", false);
            };
            B("BtnDf").Click += (s, e) => InConsole("df -h && docker system df", "df -h -x tmpfs -x overlay; echo; docker system df", false);

            B("BtnSave").Click += (s, e) => SaveSettings();
            B("SnapCreate").Click += (s, e) => Snap("-c", "Membuat snapshot", F<TextBox>("SnapName").Text.Trim(), null);
            B("SnapApply").Click += (s, e) => Snap("-a", "Mengembalikan snapshot", F<ListBox>("SnapList").SelectedItem as string, "Kembalikan disk VM ke snapshot \"{0}\"? Semua perubahan setelah snapshot itu, termasuk database, akan hilang permanen.");
            B("SnapDelete").Click += (s, e) => Snap("-d", "Menghapus snapshot", F<ListBox>("SnapList").SelectedItem as string, "Hapus snapshot \"{0}\" secara permanen?");
        }

        bool NeedVm() { if (st.SshOk) return true; Log("VM belum siap. Tekan Start dulu."); F<TextBlock>("StatusText").Text = "VM belum siap. Tekan Start dulu."; return false; }

        void DropSync(ProjectConfig p) { ProjectSync s; if (syncs.TryGetValue(p, out s)) { s.Dispose(); syncs.Remove(p); } }

        async void LoadServices()
        {
            if (!NeedVm()) return;
            try
            {
                var r = await vm.Ssh("systemctl list-units --type=service --all --no-legend --plain --no-pager", 40);
                Fill(F<DataGrid>("ServiceGrid"), r.Out.Split('\n').Select(l => Regex.Match(l, @"^(\S+)\s+(\S+)\s+(\S+)\s+(\S+)\s+(.*)$")).Where(m => m.Success && m.Groups[2].Value != "not-found")
                    .Select(m => new ServiceRow { Name = m.Groups[1].Value.Replace(".service", ""), State = m.Groups[3].Value + " (" + m.Groups[4].Value + ")", Desc = m.Groups[5].Value }).ToList(), x => ((ServiceRow)x).Name);
            }
            catch (Exception e) { Log("Gagal membaca layanan: " + e.Message); }
        }

        async void ServiceAction(string a)
        {
            if (!NeedVm()) return;
            if (a == "reload") { LoadServices(); return; }
            var r = F<DataGrid>("ServiceGrid").SelectedItem as ServiceRow;
            if (r == null || !Vm.SafeName(r.Name)) { F<TextBlock>("StatusText").Text = "Pilih layanan dulu."; return; }
            var unit = Vm.ShQuote(r.Name + ".service");
            if (a == "log") { InConsole("journalctl -u " + r.Name, "journalctl -u " + unit + " -n 200 --no-pager", true); return; }
            if (a == "stop" && Regex.IsMatch(r.Name, "^(ssh|systemd-networkd|NetworkManager)$")) { Log(r.Name + " tidak bisa dihentikan dari sini, karena aplikasi ini terhubung lewat layanan itu."); F<TextBlock>("StatusText").Text = "Layanan ini dipakai untuk mengendalikan VM."; return; }
            if (a != "start" && !Ask((a == "stop" ? "Hentikan" : "Restart") + " layanan " + r.Name + " di VM?")) return;
            await Op("systemctl " + a + " " + r.Name, ct => Stream("systemctl " + a + " " + unit, true, 120, ct));
            LoadServices();
        }

        void RunCommand()
        {
            var t = F<TextBox>("CmdText"); var cmd = t.Text.Trim();
            if (cmd.Length == 0) return;
            t.SelectAll();
            InConsole(cmd, "cd " + Vm.ShQuote((string)F<ComboBox>("CmdDir").SelectedItem) + "\n" + cmd, F<CheckBox>("CmdRoot").IsChecked == true);
        }

        async void InConsole(string title, string script, bool root)
        {
            if (!NeedVm()) return;
            if (busy) { F<TextBlock>("StatusText").Text = "Tunggu pekerjaan sebelumnya selesai."; return; }
            F<TabControl>("Tabs").SelectedIndex = 2;
            var o = F<TextBox>("CmdOut");
            Append(o, (root ? "# " : "$ ") + title);
            await Op("Perintah", ct => Stream(script, root, 7200, ct, l => Append(o, l)), true, true);
        }

        async void LoadLog()
        {
            var src = F<ComboBox>("LogSource").SelectedItem as string;
            if (logLoading || src == null || !F<TabItem>("LogTab").IsSelected || !F<TabItem>("VmTab").IsSelected) return;
            logLoading = true;
            string text;
            try
            {
                if (src == "Booting VM") text = await Task.Run(() => vm.ReadConsole(60000));
                else if (src == "Aplikasi VM Control") { var l = File.ReadAllLines(Path.Combine(cfg.DataDir, "app.log")); text = string.Join("\n", l.Skip(Math.Max(0, l.Length - 400))); }
                else if (!st.SshOk) text = "VM belum siap.";
                else
                {
                    var r = await vm.Ssh("journalctl -n 300 --no-pager", 40, true);
                    text = Regex.Replace(r.Out + r.Err, @"\x1b\[[0-9;?]*[a-zA-Z]", "");
                }
            }
            catch (Exception e) { text = "Gagal membaca log: " + e.Message; }
            logLoading = false;
            if ((string)F<ComboBox>("LogSource").SelectedItem != src) { LoadLog(); return; }
            var b = F<TextBox>("LogBox");
            if (b.Text == text) return;
            bool bottom = b.VerticalOffset + b.ViewportHeight >= b.ExtentHeight - 30;
            double at = b.VerticalOffset;
            b.Text = text;
            if (bottom) b.ScrollToEnd(); else b.ScrollToVerticalOffset(at);
        }

        // ---------- pengaturan ----------

        static string StartupLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "VM Control.lnk"); } }
        static int HostRam { get { return (int)(new Microsoft.VisualBasic.Devices.ComputerInfo().TotalPhysicalMemory / 1048576); } }

        async void LoadSettings()
        {
            F<TextBox>("SetCpu").Text = cfg.Cpus.ToString(); F<TextBox>("SetRam").Text = cfg.MemoryMb.ToString();
            F<TextBlock>("CpuHint").Text = "1 sampai " + Environment.ProcessorCount; F<TextBlock>("RamHint").Text = "2048 sampai " + (HostRam - 6144) + ", sisanya untuk Windows";
            F<CheckBox>("SetNotify").IsChecked = cfg.Notify; F<CheckBox>("SetTunnel").IsChecked = cfg.DockerTunnel; F<CheckBox>("SetLogin").IsChecked = File.Exists(StartupLink);
            try { F<ListBox>("SnapList").ItemsSource = await vm.Snapshots(); }
            catch (Exception e) { Log("Gagal membaca snapshot: " + e.Message); }
        }

        static void CreateShortcut(string path)
        {
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            var l = sh.CreateShortcut(path);
            l.TargetPath = Environment.ProcessPath; l.Arguments = "--tray"; l.Save();
        }

        void SaveSettings()
        {
            int cpu, ram; var status = F<TextBlock>("StatusText");
            if (!int.TryParse(F<TextBox>("SetCpu").Text, out cpu) || cpu < 1 || cpu > Environment.ProcessorCount) { status.Text = "Jumlah CPU harus 1 sampai " + Environment.ProcessorCount + "."; return; }
            if (!int.TryParse(F<TextBox>("SetRam").Text, out ram) || ram < 2048 || ram > HostRam - 6144) { status.Text = "RAM harus 2048 sampai " + (HostRam - 6144) + " MB."; return; }
            cfg.Cpus = cpu; cfg.MemoryMb = ram; cfg.Notify = F<CheckBox>("SetNotify").IsChecked == true; cfg.DockerTunnel = F<CheckBox>("SetTunnel").IsChecked == true;
            cfg.Save();
            bool login = F<CheckBox>("SetLogin").IsChecked == true;
            if (login && !File.Exists(StartupLink))
                CreateShortcut(StartupLink);
            else if (!login && File.Exists(StartupLink)) File.Delete(StartupLink);
            status.Text = "Pengaturan disimpan.";
        }

        async void Snap(string flag, string title, string name, string confirm)
        {
            if (string.IsNullOrEmpty(name)) { F<TextBlock>("StatusText").Text = flag == "-c" ? "Isi nama snapshot dulu." : "Pilih snapshot dulu."; return; }
            if (flag == "-c" && F<ListBox>("SnapList").Items.Contains(name)) { F<TextBlock>("StatusText").Text = "Nama snapshot sudah dipakai."; return; }
            if (confirm != null && !Ask(string.Format(confirm, name))) return;
            await Op(title, ct => vm.Snapshot(flag, name), false);
            LoadSettings();
        }

        void EditProject(ProjectConfig orig)
        {
            if (busy) { F<TextBlock>("StatusText").Text = "Tunggu pekerjaan sebelumnya selesai."; return; }
            var d = (Window)App.Xaml("ProjectWindow.xaml"); d.Owner = w; d.Icon = w.Icon;
            d.Title = orig == null ? "Tambah proyek" : "Ubah " + orig.Name;
            var p = orig == null ? new ProjectConfig() : orig.Clone();
            Func<string, TextBox> t = n => (TextBox)d.FindName(n);
            Action load = () =>
            {
                t("PName").Text = p.Name; t("WindowsDir").Text = p.WindowsDir; t("VmDir").Text = p.VmDir; t("ComposeFiles").Text = p.ComposeFiles; t("Url").Text = p.Url;
                t("Ports").Text = p.Ports; t("Exclude").Text = p.Exclude; t("FirstCopyOnly").Text = p.FirstCopyOnly;
                ((CheckBox)d.FindName("AutoSync")).IsChecked = p.AutoSync; ((CheckBox)d.FindName("AutoStart")).IsChecked = p.AutoStart;
            };
            load();
            ((Button)d.FindName("Browse")).Click += (s, e) =>
            {
                using (var f = new WF.FolderBrowserDialog { SelectedPath = t("WindowsDir").Text, Description = "Pilih folder proyek" })
                {
                    if (f.ShowDialog() != WF.DialogResult.OK) return;
                    t("WindowsDir").Text = f.SelectedPath;
                    var n = Path.GetFileName(f.SelectedPath);
                    if (t("PName").Text == "") t("PName").Text = n;
                    if (t("VmDir").Text == "") t("VmDir").Text = "/home/" + cfg.User + "/" + Regex.Replace(n.ToLowerInvariant(), "[^a-z0-9._-]+", "-").Trim('-', '.');
                }
            };
            ((Button)d.FindName("Save")).Click += (s, e) =>
            {
                p.Name = t("PName").Text.Trim(); p.WindowsDir = t("WindowsDir").Text.Trim(); p.VmDir = t("VmDir").Text.Trim().TrimEnd('/'); p.ComposeFiles = t("ComposeFiles").Text.Trim();
                p.Url = t("Url").Text.Trim(); p.Ports = t("Ports").Text.Trim(); p.Exclude = t("Exclude").Text; p.FirstCopyOnly = t("FirstCopyOnly").Text;
                p.AutoSync = ((CheckBox)d.FindName("AutoSync")).IsChecked == true; p.AutoStart = ((CheckBox)d.FindName("AutoStart")).IsChecked == true;
                var err = p.Validate(cfg.User);
                var others = cfg.Projects.Where(x => x != orig).ToList();
                if (err == null && others.Any(x => x.Name.Equals(p.Name, StringComparison.OrdinalIgnoreCase))) err = "Nama proyek sudah dipakai.";
                if (err == null && others.Any(x => (x.VmDir + "/").StartsWith(p.VmDir + "/") || (p.VmDir + "/").StartsWith(x.VmDir + "/"))) err = "Folder VM bertumpuk dengan proyek lain.";
                if (err != null) { ((TextBlock)d.FindName("Error")).Text = err; return; }
                d.DialogResult = true;
            };
            if (d.ShowDialog() != true) return;
            if (orig == null) cfg.Projects.Add(p);
            else { DropSync(orig); cfg.Projects[cfg.Projects.IndexOf(orig)] = p; }
            selKey = null; cfg.Save(); RefreshLists(); SelectRow("p:" + p.Name);
        }

        // ---------- alat pengembang: simpan gambar tiap tab ----------

        static int Clickable(DependencyObject d)
        {
            int n = d is Control && !(d is ScrollViewer) && ((Control)d).IsEnabled ? 1 : 0;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++) n += Clickable(VisualTreeHelper.GetChild(d, i));
            return n;
        }

        void Shot(string file)
        {
            var root = (FrameworkElement)w.Content;
            var v = new DrawingVisual();
            using (var c = v.RenderOpen())
            {
                var r = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
                c.DrawRectangle(w.Background, null, r); c.DrawRectangle(new VisualBrush(root), null, r);
            }
            var b = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            b.Render(v);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b));
            using (var f = File.Create(file)) enc.Save(f);
        }

        async Task ShotProject(string dir)
        {
            Func<int, Func<bool>, Task<bool>> until = async (sec, ok) => { for (int i = 0; i < sec * 5 && !ok(); i++) await Task.Delay(200); return ok(); };
            var detail = F<TabControl>("Detail"); var first = cfg.Projects[0];
            Log("UJI proyek terpilih otomatis: " + (selKey == "p:" + first.Name));
            var t1 = DateTime.UtcNow; Log("UJI log gabungan: " + await until(30, () => logShown.Count > 5) + ", " + (int)(DateTime.UtcNow - t1).TotalSeconds + " dtk, " + logShown.Count + " baris");
            await Task.Delay(600); Shot(Path.Combine(dir, "project-log.png"));
            var app = ContainersOf(first).First();
            SelectRow("c:" + app.Name);
            Log("UJI log container " + app.Name + ": " + await until(30, () => logShown.Count > 5) + ", " + logShown.Count + " baris");
            await Task.Delay(600);
            var sv = (ScrollViewer)F<ListBox>("LogList").Template.FindName("sv", F<ListBox>("LogList"));
            Log("UJI log berada di baris terakhir: " + (sv.VerticalOffset + sv.ViewportHeight >= sv.ExtentHeight - 2));
            Shot(Path.Combine(dir, "container-log.png"));
            F<CheckBox>("LogFollow").IsChecked = false; sv.ScrollToVerticalOffset(0); await Task.Delay(300);
            incoming.Enqueue(Tuple.Create(streamGen, "\x1b[31mERROR contoh-uji baris merah")); incoming.Enqueue(Tuple.Create(streamGen - 1, "log lama yang harus diabaikan"));
            await Task.Delay(700);
            Log("UJI tidak melompat saat dibaca: " + (sv.VerticalOffset < 5) + ", log lama diabaikan: " + !logAll.Any(l => l.Text.StartsWith("log lama")));
            F<TextBox>("LogSearch").Text = "contoh-uji"; await Task.Delay(300);
            Log("UJI pencarian log: " + (logShown.Count == 1 && logShown[0].Color == LogError));
            F<TextBox>("LogSearch").Text = "";
            detail.SelectedIndex = 1;
            Log("UJI info: " + await until(30, () => F<ItemsControl>("InfoList").Items.Count > 8) + ", log dihentikan: " + (stream == null));
            await Task.Delay(300); Shot(Path.Combine(dir, "container-info.png"));
            SelectRow("p:" + first.Name); detail.SelectedIndex = 2;
            Log("UJI pemakaian: " + await until(30, () => F<DataGrid>("StatGrid").Items.Count > 1));
            await Task.Delay(300); Shot(Path.Combine(dir, "project-stats.png"));
            F<TextBox>("NavSearch").Text = "portainer"; int found = F<ListBox>("Nav").Items.Count; F<TextBox>("NavSearch").Text = "";
            Toggle("p:" + first.Name); int closed = F<ListBox>("Nav").Items.Count; Toggle("p:" + first.Name);
            Log("UJI cari: " + (found == 2) + ", lipat: " + (F<ListBox>("Nav").Items.Count - closed == ContainersOf(first).Count) + ", pilihan tetap: " + (selKey == "p:" + first.Name));
            // Opsional: container sekali pakai bernama vmc-uji, untuk menguji tombolnya tanpa menyentuh container lain.
            if (st.Containers.Any(c => c.Name == "vmc-uji"))
            {
                detail.SelectedIndex = 0; SelectRow("c:vmc-uji");
                Log("UJI tombol, log awal: " + await until(20, () => logAll.Count > 0));
                foreach (var a in new[] { "stop", "start", "restart" })
                {
                    ContainerAction(a); await until(40, () => !busy);
                    int mark = logAll.Count;
                    bool on = SelContainer != null && SelContainer.Running;
                    var again = a == "stop" ? stream == null || stream.Ended : await until(25, () => stream != null && !stream.Ended && logAll.Count > 0);
                    Log("UJI tombol " + a + ": berjalan=" + on + ", log " + (a == "stop" ? "selesai, tetap tampil: " + (again && mark > 0) : "tersambung lagi: " + again));
                }
                SelectRow("p:" + first.Name);
            }
            detail.SelectedIndex = 0;
        }

        async void Shots(string dir)
        {
            Directory.CreateDirectory(dir);
            for (int i = 0; i < 40 && !loaded; i++) await Task.Delay(500);
            var tabs = F<TabControl>("Tabs");
            await ShotProject(dir);
            var lnk = Path.Combine(dir, "uji.lnk"); CreateShortcut(lnk);
            dynamic wsh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            Log("UJI shortcut autostart: " + ((string)wsh.CreateShortcut(lnk).TargetPath == Environment.ProcessPath) + ", .NET " + Environment.Version);
            for (int i = 1; i < tabs.Items.Count; i++)
            {
                tabs.SelectedIndex = i;
                if (i == 2) { F<TextBox>("CmdText").Text = "id; uname -r"; F<CheckBox>("CmdRoot").IsChecked = true; RunCommand(); }
                await Task.Delay(i == 2 ? 4000 : i == 3 ? 3000 : 1000);
                Shot(Path.Combine(dir, "nav" + i + ".png"));
            }
            while (busy) await Task.Delay(300);
            // Penguncian: halaman biasa, lalu batalkan lewat tombolnya.
            tabs.SelectedIndex = 0; await Task.Delay(1500);
            var t0 = DateTime.UtcNow;
            var job = Op("Uji kunci", ct => Stream("sleep 40", false, 60, ct));
            await Task.Delay(5000);
            var click = new Func<string, bool>(n => B(n).IsEnabled && B(n).IsVisible);
            Log("UJI masih aktif: [" + string.Join(", ", new[] { "BtnStart", "BtnStop", "BtnRestart", "BtnTerm", "BtnTermRoot", "BtnPortainer", "BtnDesktop" }.Where(click)
                .Concat(tabs.Items.Cast<TabItem>().Where(t => t.IsEnabled).Select(t => "tab " + t.Header))
                .Concat(F<WrapPanel>("ProjectBar").Children.Cast<Button>().Where(b => b.IsEnabled && b.IsVisible).Select(b => "" + b.Content))) + "]");
            for (int i = 0; i < tabs.Items.Count; i++)
            {
                // Paksa tiap halaman tampil untuk memastikan isinya ikut terkunci.
                tabs.SelectedIndex = i; await Task.Delay(150);
                Log("UJI halaman " + i + ", bisa diklik: " + Clickable((DependencyObject)tabs.Template.FindName("PART_SelectedContentHost", tabs) ?? tabs));
            }
            tabs.SelectedIndex = 0; await Task.Delay(150);
            Log("UJI batalkan aktif: " + click("BtnCancel") + ", progres tampil: " + F<Border>("BusyPanel").IsVisible);
            Shot(Path.Combine(dir, "lock.png"));
            B("BtnCancel").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Log("UJI batalkan tidak bisa ditekan dua kali: " + !click("BtnCancel"));
            await job;
            Log("UJI selesai " + (int)(DateTime.UtcNow - t0).TotalSeconds + " dtk, terbuka lagi: " + (click("BtnStart") && tabs.IsEnabled && !B("BtnCancel").IsVisible && !F<Border>("BusyPanel").IsVisible && tabs.SelectedIndex == 0));
            while (busy) await Task.Delay(300);
            Quit();
        }
    }
}
