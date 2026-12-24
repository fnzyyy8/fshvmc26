using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace VmControl
{
    public class WebLink { public string Text { get; set; } public string Url { get; set; } }

    /// <summary>Satu baris di daftar kiri: proyek, grup Lainnya, atau container.</summary>
    public class NavRow
    {
        public string Key { get; set; }
        public string Text { get; set; }
        public string Count { get; set; }
        public Brush Color { get; set; }
        public string Arrow { get; set; }
        public string Toggle { get; set; }
        public Thickness Indent { get; set; }
        public FontWeight Weight { get; set; }
        public List<WebLink> Links { get; set; }
        public string LinksKey { get; set; }
    }

    public class LogLine { public string Text { get; set; } public Brush Color { get; set; } }

    /// <summary>Halaman Proyek: daftar proyek dan container di kiri, rinciannya di kanan.</summary>
    public partial class MainUi
    {
        const string Other = "g:";
        const int MaxLines = 5000;
        static readonly Brush LogText = Freeze("#DCE4EC"), LogWarn = Freeze("#F0C674"), LogError = Freeze("#FF8F87");

        readonly HashSet<string> collapsed = new HashSet<string>();
        readonly ConcurrentQueue<Tuple<int, string>> incoming = new ConcurrentQueue<Tuple<int, string>>();
        readonly List<LogLine> logAll = new List<LogLine>();
        ObservableCollection<LogLine> logShown = new ObservableCollection<LogLine>();
        LogStream stream;
        string selKey, streamKey, infoFlat;
        int streamGen, detailGen;
        bool navFilling, infoLoading, statLoading;

        ProjectConfig SelProject { get { return selKey != null && selKey.StartsWith("p:") ? cfg.Projects.FirstOrDefault(p => "p:" + p.Name == selKey) : null; } }
        ContainerInfo SelContainer { get { return selKey != null && selKey.StartsWith("c:") ? st.Containers.FirstOrDefault(c => "c:" + c.Name == selKey) : null; } }
        List<ContainerInfo> ContainersOf(ProjectConfig p) { return st.Containers.Where(c => c.WorkingDir == p.VmDir).OrderBy(c => c.Name, StringComparer.Ordinal).ToList(); }

        static Brush BrushOf(Health h) { return h == Health.Ok ? Green : h == Health.Warn ? Amber : h == Health.Bad ? Red : Gray; }

        void WireProjectPage()
        {
            var nav = F<ListBox>("Nav");
            nav.SelectionChanged += (s, e) =>
            {
                if (navFilling) return;
                var r = nav.SelectedItem as NavRow;
                if (r != null && r.Key != Other) Select(r.Key);
            };
            nav.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) =>
            {
                var b = e.OriginalSource as Button; var tag = b == null ? null : b.Tag as string;
                if (tag == null) return;
                if (tag.StartsWith("toggle:")) Toggle(tag.Substring(7));
                else { Process.Start(tag); Log("Membuka " + tag); }
            }));
            nav.KeyDown += (s, e) =>
            {
                var r = nav.SelectedItem as NavRow;
                if (r == null || r.Toggle == null || (e.Key != Key.Left && e.Key != Key.Right)) return;
                if (collapsed.Contains(r.Key) == (e.Key == Key.Right)) Toggle(r.Key);
                e.Handled = true;
            };
            F<TextBox>("NavSearch").TextChanged += (s, e) => RefreshNav();
            B("BtnAdd").Click += (s, e) => EditProject(null);
            F<WrapPanel>("ProjectBar").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => ProjectAction((string)((Button)e.OriginalSource).Tag)));
            F<WrapPanel>("ContainerBar").AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => ContainerAction((string)((Button)e.OriginalSource).Tag)));
            F<TabControl>("Detail").SelectionChanged += (s, e) => { if (e.OriginalSource == s) LoadDetail(); };

            var list = F<ListBox>("LogList"); list.ItemsSource = logShown;
            F<TextBox>("LogSearch").TextChanged += (s, e) => FilterLog();
            F<CheckBox>("LogFollow").Checked += (s, e) => ScrollLog();
            B("LogCopy").Click += (s, e) => CopyLog();
            list.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (s, e) => CopyLog()));
            // Menggulir ke atas berarti sedang membaca: berhenti mengikuti sampai kembali ke bawah.
            list.PreviewMouseWheel += (s, e) => { if (e.Delta > 0) F<CheckBox>("LogFollow").IsChecked = false; };
            list.PreviewKeyDown += (s, e) => { if (e.Key == Key.Up || e.Key == Key.PageUp || e.Key == Key.Home) F<CheckBox>("LogFollow").IsChecked = false; };
            list.AddHandler(Thumb.DragStartedEvent, new DragStartedEventHandler((s, e) => F<CheckBox>("LogFollow").IsChecked = false));
            list.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((s, e) =>
            {
                if (e.VerticalChange > 0 && e.ExtentHeightChange == 0 && e.VerticalOffset + e.ViewportHeight >= e.ExtentHeight - 2) F<CheckBox>("LogFollow").IsChecked = true;
            }));

            var flush = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            flush.Tick += (s, e) => FlushLog(); flush.Start();
            var stat = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            stat.Tick += (s, e) => { if (DetailVisible(2)) LoadStats(); }; stat.Start();
            // Jendela tersembunyi: hentikan log supaya VM tidak bekerja sia-sia.
            w.IsVisibleChanged += (s, e) => { if (w.IsVisible) LoadDetail(); else StopStream(); };
        }

        bool DetailVisible(int tab) { return w.IsVisible && F<TabItem>("ProjectTab").IsSelected && F<TabControl>("Detail").SelectedIndex == tab && selKey != null; }

        void Toggle(string key) { if (!collapsed.Remove(key)) collapsed.Add(key); RefreshNav(); }

        // ---------- daftar kiri ----------

        void RefreshNav()
        {
            var q = F<TextBox>("NavSearch").Text.Trim();
            Func<string, bool> hit = n => q.Length == 0 || n.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
            var rows = new List<NavRow>();
            Action<string, string, string, Brush, List<WebLink>, List<ContainerInfo>> group = (key, name, count, color, links, cs) =>
            {
                var show = hit(name) ? cs : cs.Where(c => hit(c.Name)).ToList();
                if (!hit(name) && show.Count == 0) return;
                bool open = q.Length > 0 || !collapsed.Contains(key);
                rows.Add(new NavRow { Key = key, Text = name, Count = count, Color = color, Links = links, LinksKey = string.Join(" ", links.Select(l => l.Url)), Weight = FontWeights.SemiBold,
                    Arrow = cs.Count == 0 ? "" : open ? "▼" : "▶", Toggle = cs.Count == 0 ? null : "toggle:" + key });
                if (open) rows.AddRange(show.Select(c => new NavRow { Key = "c:" + c.Name, Text = c.Name, Color = BrushOf(DockerInfo.Of(c)), Indent = new Thickness(20, 0, 0, 0), Weight = FontWeights.Normal, Links = new List<WebLink>(), Arrow = "" }));
            };
            foreach (var p in cfg.Projects)
            {
                var cs = ContainersOf(p); int run = cs.Count(c => c.Running);
                // Tombol port hanya untuk proyek yang sedang berjalan.
                var links = run == 0 ? new List<WebLink>() : p.WebLinks().Select(l => new WebLink { Text = ":" + l.Key, Url = l.Value }).ToList();
                group("p:" + p.Name, p.Name, cs.Count == 0 ? "" : run + "/" + cs.Count, BrushOf(DockerInfo.Of(cs, UrlState(p))), links, cs);
            }
            var others = st.Containers.Where(c => cfg.Projects.All(p => p.VmDir != c.WorkingDir)).OrderBy(c => c.Name, StringComparer.Ordinal).ToList();
            if (others.Count > 0) group(Other, "Lainnya", others.Count(c => c.Running) + "/" + others.Count, BrushOf(DockerInfo.Of(others, null)), new List<WebLink>(), others);
            F<TextBlock>("NavEmpty").Text = rows.Count > 0 ? "" : q.Length > 0 ? "Tidak ada yang cocok dengan \"" + q + "\"." : "Belum ada proyek. Tekan Tambah untuk memilih folder proyek.";

            var nav = F<ListBox>("Nav");
            Func<NavRow, string> flat = r => string.Join("|", r.Key, r.Text, r.Count, r.Color, r.Arrow, r.LinksKey);
            var old = nav.ItemsSource as List<NavRow>;
            if (old == null || !old.Select(flat).SequenceEqual(rows.Select(flat)))
            {
                navFilling = true;
                bool focus = nav.IsKeyboardFocusWithin;
                nav.ItemsSource = rows;
                nav.SelectedItem = rows.FirstOrDefault(r => r.Key == selKey);
                navFilling = false;
                if (focus && nav.SelectedItem != null) { nav.UpdateLayout(); var it = nav.ItemContainerGenerator.ContainerFromItem(nav.SelectedItem) as ListBoxItem; if (it != null) it.Focus(); }
            }
            // Pilihan awal, atau pilihan yang sudah tidak ada.
            bool gone = selKey == null || (selKey.StartsWith("p:") && SelProject == null) || (selKey.StartsWith("c:") && st.SshOk && SelContainer == null);
            if (gone && loaded) SelectRow(cfg.Projects.Count > 0 ? "p:" + cfg.Projects[0].Name : others.Count > 0 ? "c:" + others[0].Name : null);
            else RefreshDetail();
        }

        bool? UrlState(ProjectConfig p) { bool ok; return st.Urls.TryGetValue(p.Name, out ok) ? ok : (bool?)null; }

        void SelectRow(string key)
        {
            navFilling = true;
            var nav = F<ListBox>("Nav");
            nav.SelectedItem = nav.Items.Cast<NavRow>().FirstOrDefault(r => r.Key == key);
            navFilling = false;
            Select(key);
        }

        void Select(string key)
        {
            if (key == selKey) return;
            selKey = key;
            RefreshDetail(); LoadDetail();
        }

        // ---------- panel kanan ----------

        void RefreshDetail()
        {
            var p = SelProject; var c = SelContainer;
            F<DockPanel>("DetailPanel").Visibility = p != null || selKey != null && selKey.StartsWith("c:") ? Visibility.Visible : Visibility.Collapsed;
            F<WrapPanel>("ProjectBar").Visibility = p != null ? Visibility.Visible : Visibility.Collapsed;
            F<WrapPanel>("ContainerBar").Visibility = p == null ? Visibility.Visible : Visibility.Collapsed;
            string title = "", sub = ""; Brush color = Gray; bool any = false, run = false;
            if (p != null)
            {
                var cs = ContainersOf(p); int n = cs.Count(x => x.Running); any = cs.Count > 0; run = n > 0;
                title = p.Name; color = BrushOf(DockerInfo.Of(cs, UrlState(p)));
                sub = !st.SshOk ? "VM belum siap" : !any ? "Belum dibuat. Tekan Jalankan untuk menyiapkannya." : !run ? "Berhenti" : n + " dari " + cs.Count + " container berjalan";
                var u = UrlState(p);
                if (run && u != null) sub += u == true ? ", bisa dibuka" : st.Starting.Contains(p.Name) ? ", sedang disiapkan" : ", belum bisa dibuka";
            }
            else if (selKey != null)
            {
                title = selKey.Substring(2); any = c != null; run = c != null && c.Running;
                color = c == null ? Gray : BrushOf(DockerInfo.Of(c)); sub = c == null ? "VM belum siap" : c.Status + "  ·  " + c.Image;
            }
            F<TextBlock>("DetailTitle").Text = title; F<TextBlock>("DetailSub").Text = sub;
            F<System.Windows.Shapes.Ellipse>("DetailDot").Fill = color;
            foreach (var b in F<WrapPanel>("ProjectBar").Children.Cast<Button>().Concat(F<WrapPanel>("ContainerBar").Children.Cast<Button>()))
            {
                var t = (string)b.Tag;
                b.IsEnabled = t == "edit" || t == "remove" || st.SshOk && (t == "stop" || t == "restart" || t == "shell" ? run : t == "start" ? any && !run : t == "down" || t == "rm" ? any : true);
            }
            // Container menyala lagi setelah restart: sambungkan ulang log-nya.
            if (DetailVisible(0) && (stream == null || stream.Ended) && st.SshOk && run) StartStream();
            if (DetailVisible(1)) LoadInfo();
        }

        void LoadDetail()
        {
            detailGen++; infoFlat = null;
            if (DetailVisible(0)) { if (streamKey != selKey || stream == null || stream.Ended) StartStream(); }
            else StopStream();
            if (DetailVisible(1)) { F<ItemsControl>("InfoList").ItemsSource = null; LoadInfo(); }
            if (DetailVisible(2)) { F<DataGrid>("StatGrid").ItemsSource = null; F<TextBlock>("StatNote").Text = "Mengukur..."; LoadStats(); }
        }

        // ---------- log ----------

        void StopStream() { streamGen++; streamKey = null; if (stream != null) { stream.Dispose(); stream = null; } }

        void StartStream()
        {
            StopStream();
            logAll.Clear(); logShown.Clear();
            F<CheckBox>("LogFollow").IsChecked = true;
            var note = F<TextBlock>("LogNote");
            var p = SelProject; var c = SelContainer;
            if (!st.SshOk) { note.Text = "VM belum siap."; return; }
            if (p == null && (c == null || !Vm.SafeName(c.Name))) { note.Text = "Container tidak ditemukan."; return; }
            if (p != null && ContainersOf(p).Count == 0) { note.Text = "Belum ada container, jadi belum ada log."; return; }
            note.Text = "Memuat log...";
            int gen = streamGen; streamKey = selKey;
            var cmd = p != null ? Vm.Compose(p, "logs -f --tail 200 --no-color") : "docker logs -f --tail 1000 " + c.Name;
            stream = new LogStream(vm, cmd, l => incoming.Enqueue(Tuple.Create(gen, l)));
        }

        void FlushLog()
        {
            Tuple<int, string> t; int n = 0;
            var q = F<TextBox>("LogSearch").Text.Trim();
            while (n < 1500 && incoming.TryDequeue(out t))
            {
                if (t.Item1 != streamGen) continue;
                n++;
                var text = DockerInfo.Clean(t.Item2); var lv = DockerInfo.LevelOf(text);
                var line = new LogLine { Text = text, Color = lv == LogLevel.Error ? LogError : lv == LogLevel.Warn ? LogWarn : LogText };
                logAll.Add(line);
                if (q.Length == 0 || Has(line, q)) logShown.Add(line);
            }
            var note = F<TextBlock>("LogNote");
            if (n == 0)
            {
                if (stream != null && logAll.Count == 0 && stream.Ended) note.Text = "Belum ada log.";
                return;
            }
            if (logAll.Count > MaxLines + 1000) { logAll.RemoveRange(0, logAll.Count - MaxLines); FilterLog(); }
            else NoteLog();
            if (F<CheckBox>("LogFollow").IsChecked == true) ScrollLog();
        }

        static bool Has(LogLine l, string q) { return l.Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }

        void FilterLog()
        {
            var q = F<TextBox>("LogSearch").Text.Trim();
            logShown = new ObservableCollection<LogLine>(q.Length == 0 ? logAll : logAll.Where(l => Has(l, q)));
            F<ListBox>("LogList").ItemsSource = logShown;
            if (logAll.Count > 0) NoteLog();
            if (F<CheckBox>("LogFollow").IsChecked == true) ScrollLog();
        }

        void NoteLog() { F<TextBlock>("LogNote").Text = logShown.Count == logAll.Count ? logAll.Count + " baris" : logShown.Count + " dari " + logAll.Count + " baris cocok"; }

        void ScrollLog()
        {
            var list = F<ListBox>("LogList");
            w.Dispatcher.BeginInvoke(new Action(() =>
            {
                var sv = list.Template == null ? null : list.Template.FindName("sv", list) as ScrollViewer;
                if (sv != null) sv.ScrollToEnd();
            }), DispatcherPriority.Background);
        }

        void CopyLog()
        {
            var sel = new HashSet<LogLine>(F<ListBox>("LogList").SelectedItems.Cast<LogLine>());
            var lines = logShown.Where(l => sel.Count == 0 || sel.Contains(l)).Select(l => l.Text).ToList();
            if (lines.Count == 0) return;
            try { Clipboard.SetDataObject(string.Join("\r\n", lines), true); F<TextBlock>("StatusText").Text = lines.Count + " baris log disalin."; }
            catch (System.Runtime.InteropServices.COMException) { F<TextBlock>("StatusText").Text = "Clipboard sedang dipakai program lain. Coba lagi."; }
        }

        // ---------- info dan pemakaian ----------

        async void LoadInfo()
        {
            if (infoLoading) return;
            infoLoading = true;
            int gen = detailGen; List<InfoRow> rows;
            try
            {
                var p = SelProject; var c = SelContainer;
                if (p != null) rows = ProjectInfo(p);
                else if (c == null || !Vm.SafeName(c.Name)) rows = new List<InfoRow> { new InfoRow { Name = "Status", Value = "VM belum siap" } };
                else
                {
                    var r = await vm.Ssh("docker inspect " + c.Name, 40);
                    if (!r.Ok) throw new Exception(r.Message);
                    rows = await Task.Run(() => DockerInfo.ParseInspect(r.Out));
                }
            }
            catch (Exception e) { rows = new List<InfoRow> { new InfoRow { Name = "Gagal dibaca", Value = e.Message } }; }
            infoLoading = false;
            if (gen != detailGen) { if (DetailVisible(1)) LoadInfo(); return; }
            var flat = string.Join("|", rows.Select(r => r.Name + r.Value));
            if (flat != infoFlat) { infoFlat = flat; F<ItemsControl>("InfoList").ItemsSource = rows; }
        }

        List<InfoRow> ProjectInfo(ProjectConfig p)
        {
            ProjectSync s; syncs.TryGetValue(p, out s);
            var cs = ContainersOf(p);
            return new[] {
                Tuple.Create("Sinkronisasi", s != null ? s.State : p.AutoSync ? "Menunggu VM" : "Manual"),
                Tuple.Create("Container", string.Join("\n", cs.Select(c => c.Name + "  ·  " + c.Status))),
                Tuple.Create("Alamat aplikasi", p.Url),
                Tuple.Create("Port tambahan", p.Ports),
                Tuple.Create("Folder Windows", p.WindowsDir),
                Tuple.Create("Folder di VM", p.VmDir),
                Tuple.Create("File compose", p.ComposeFiles),
                Tuple.Create("Tidak disalin", p.Exclude),
                Tuple.Create("Saat tombol Start", p.AutoStart ? "Ikut dijalankan" : "Tidak dijalankan")
            }.Select(x => new InfoRow { Name = x.Item1, Value = string.IsNullOrWhiteSpace(x.Item2) ? "-" : x.Item2 }).ToList();
        }

        async void LoadStats()
        {
            if (statLoading) return;
            var note = F<TextBlock>("StatNote");
            var p = SelProject; var c = SelContainer;
            var names = (p != null ? ContainersOf(p) : c != null ? new List<ContainerInfo> { c } : new List<ContainerInfo>()).Where(x => x.Running && Vm.SafeName(x.Name)).Select(x => x.Name).ToList();
            if (!st.SshOk || names.Count == 0) { F<DataGrid>("StatGrid").ItemsSource = null; note.Text = st.SshOk ? "Tidak ada container yang berjalan." : "VM belum siap."; return; }
            statLoading = true;
            int gen = detailGen;
            try
            {
                var r = await vm.Ssh("docker stats --no-stream --format '" + DockerInfo.StatsFormat + "' " + string.Join(" ", names), 40);
                if (gen == detailGen)
                {
                    if (!r.Ok) throw new Exception(r.Message);
                    Fill(F<DataGrid>("StatGrid"), DockerInfo.ParseStats(r.Out), x => ((StatRow)x).Name);
                    note.Text = "Diperbarui " + DateTime.Now.ToString("HH:mm:ss") + ". CPU 100% berarti satu inti penuh.";
                }
            }
            catch (Exception e) { if (gen == detailGen) note.Text = "Gagal mengukur: " + e.Message; }
            statLoading = false;
            if (gen != detailGen && DetailVisible(2)) LoadStats();
        }

        // ---------- tindakan ----------

        async void ProjectAction(string a)
        {
            var p = SelProject;
            if (p == null) return;
            if (a == "edit") { EditProject(p); return; }
            if (a == "remove")
            {
                if (!Ask("Lepas " + p.Name + " dari daftar? File di Windows, file di VM, dan container tidak dihapus.")) return;
                DropSync(p); cfg.Projects.Remove(p); cfg.Save(); RefreshLists(); return;
            }
            if (!NeedVm()) return;
            if (a == "term") { vm.OpenTerminal("cd " + p.VmDir + " && exec bash -l"); return; }
            if (a == "force" && !Ask("Timpa file " + p.Name + " di VM dengan versi Windows? Perubahan yang dibuat langsung di VM pada file yang sama, termasuk .env, akan hilang.")) return;
            if (a == "down" && !Ask("Hapus container " + p.Name + "? Volume dan database tetap disimpan.")) return;
            await Op(p.Name, async ct =>
            {
                if (a == "up") await Up(p, "up -d", ct);
                else if (a == "build") await Up(p, "up -d --build", ct);
                else if (a == "sync") await DoSync(p, false);
                else if (a == "force") await DoSync(p, true);
                else await Stream(Vm.Compose(p, a), false, 600, ct);
            });
            // Container bisa dibuat ulang; log lama tidak berlaku lagi.
            if (a != "sync" && a != "force" && DetailVisible(0)) StartStream();
        }

        async void ContainerAction(string a)
        {
            var c = SelContainer;
            if (!NeedVm() || c == null || !Vm.SafeName(c.Name)) return;
            if (a == "shell") { vm.OpenTerminal("docker exec -it " + c.Name + " sh -c 'command -v bash >/dev/null && exec bash || exec sh'"); return; }
            if (a == "rm" && !Ask("Hapus container " + c.Name + "? Data di dalam container yang tidak disimpan di volume akan hilang permanen.")) return;
            await Op("docker " + a + " " + c.Name, ct => Stream("docker " + (a == "rm" ? "rm -f" : a) + " " + c.Name, false, 300, ct));
        }
    }
}
