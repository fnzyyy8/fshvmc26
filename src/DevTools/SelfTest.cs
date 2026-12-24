using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace VmControl;

/// <summary>
/// Alat pengembang (--shots folder): menjalankan aplikasi sungguhan, menyimpan gambar tiap halaman,
/// dan mencatat hasil ujinya di app.log sebagai baris "UJI".
/// </summary>
class SelfTest
{
    readonly MainWindow w;
    readonly MainViewModel main;
    readonly AppState app;
    readonly Action quit;
    string dir;

    public SelfTest(MainWindow window, MainViewModel main, Action quit) { w = window; this.main = main; app = main.App; this.quit = quit; }

    void Log(string s) { app.Log("UJI " + s); }

    static async Task<bool> Until(int seconds, Func<bool> ok)
    {
        for (int i = 0; i < seconds * 5 && !ok(); i++) await Task.Delay(200);
        return ok();
    }

    static IEnumerable<T> Find<T>(DependencyObject d) where T : DependencyObject
    {
        if (d is T) yield return (T)d;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(d); i++)
            foreach (var x in Find<T>(VisualTreeHelper.GetChild(d, i))) yield return x;
    }

    static bool Click(Button b) { return b.IsEnabled && b.IsVisible; }

    /// <summary>Menekan tombol seperti pengguna, termasuk Command-nya.</summary>
    static void Press(Button b) { ((IInvokeProvider)new ButtonAutomationPeer(b)).Invoke(); }

    Button Labeled(string text) { return Find<Button>(w).First(b => b.IsVisible && text.Equals(b.Content)); }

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
        using (var f = File.Create(Path.Combine(dir, file))) enc.Save(f);
    }

    public async void Run(string folder)
    {
        dir = folder; Directory.CreateDirectory(dir);
        await Until(20, () => app.Loaded);
        await Projects();
        await EditWindow();
        Autostart();
        await OtherPages();
        await Locking();
        await Until(60, () => !app.IsBusy);
        quit();
    }

    async Task Projects()
    {
        var page = main.Projects; var log = page.Log; var first = app.Config.Projects[0];
        var list = Find<ListBox>(w).First(l => l.Name == "LogList");
        Log("proyek terpilih otomatis: " + (page.SelectedKey == NavRow.KeyOf(first)));
        var t = DateTime.UtcNow;
        Log("log gabungan: " + await Until(30, () => log.Lines.Count > 5) + ", " + (int)(DateTime.UtcNow - t).TotalSeconds + " dtk, " + log.Lines.Count + " baris");
        await Task.Delay(600); Shot("project-log.png");

        var c = app.ContainersOf(first).First();
        page.SelectKey(NavRow.KeyOf(c));
        Log("log container " + c.Name + ": " + await Until(30, () => log.Lines.Count > 5) + ", " + log.Lines.Count + " baris");
        await Task.Delay(600);
        var sv = (ScrollViewer)list.Template.FindName("sv", list);
        Log("log berada di baris terakhir: " + (sv.VerticalOffset + sv.ViewportHeight >= sv.ExtentHeight - 2));
        Shot("container-log.png");
        log.Follow = false; sv.ScrollToVerticalOffset(0); await Task.Delay(300);
        log.Receive(log.Generation, "\x1b[31mERROR contoh-uji baris merah"); log.Receive(log.Generation - 1, "log lama yang harus diabaikan");
        await Task.Delay(700);
        Log("tidak melompat saat dibaca: " + (sv.VerticalOffset < 5) + ", log lama diabaikan: " + !log.Lines.Any(l => l.Text.StartsWith("log lama")));
        sv.ScrollToEnd(); await Task.Delay(300);
        Log("mengikuti lagi setelah digulir ke bawah: " + log.Follow);
        log.Search = "contoh-uji"; await Task.Delay(300);
        Log("pencarian log: " + (log.Lines.Count == 1 && log.Lines[0].Level == LogLevel.Error && list.Items.Count == 1));
        log.Search = "";

        page.SelectedTab = ProjectsViewModel.InfoTab;
        Log("info: " + await Until(30, () => page.Info != null && page.Info.Count > 8) + ", log dihentikan: " + !log.Streaming);
        await Task.Delay(300); Shot("container-info.png");
        page.SelectKey(NavRow.KeyOf(first)); page.SelectedTab = ProjectsViewModel.UsageTab;
        Log("pemakaian: " + await Until(30, () => page.Usage != null && page.Usage.Count > 1));
        await Task.Delay(300); Shot("project-stats.png");

        page.Search = "portainer"; int found = page.Rows.Count; page.Search = "";
        var row = page.Rows.First(r => r.Key == NavRow.KeyOf(first));
        page.ToggleCommand.Execute(row); int closed = page.Rows.Count; page.ToggleCommand.Execute(row);
        Log("cari: " + (found == 2) + ", lipat: " + (page.Rows.Count - closed == app.ContainersOf(first).Count) + ", pilihan tetap: " + (page.SelectedKey == NavRow.KeyOf(first) && page.SelectedRow == row));
        await TrialProject(); await TrialContainer(first);
        page.SelectedTab = ProjectsViewModel.LogTab;
    }

    /// <summary>Opsional: proyek sekali pakai bernama Uji, untuk menguji tombol proyek tanpa menyentuh proyek lain.</summary>
    async Task TrialProject()
    {
        var trial = app.Config.Projects.FirstOrDefault(p => p.Name == "Uji");
        if (trial == null) return;
        main.Projects.SelectKey("p:Uji"); main.Projects.SelectedTab = ProjectsViewModel.LogTab;
        foreach (var label in new[] { "Jalankan", "Stop", "Restart", "Build ulang" })
        {
            // Restart hanya bisa ditekan jika ada yang berjalan.
            if (label == "Restart") { await Task.Delay(300); Log("Restart terkunci saat berhenti: " + !ProjectButton("Restart").IsEnabled); await Tap("Jalankan"); }
            await Tap(label);
            Log("proyek " + label + ": berjalan=" + app.ContainersOf(trial).Count(c => c.Running) + "/" + app.ContainersOf(trial).Count + ", " + app.StatusText);
        }
    }

    /// <summary>Tombol di panel kanan. Tombol daya di atas punya tulisan yang sama, jadi harus dibedakan.</summary>
    Button ProjectButton(string label) { return Find<Button>((ProjectsPage)((TabItem)w.Tabs.Items[0]).Content).First(b => b.IsVisible && label.Equals(b.Content)); }

    async Task Tap(string label)
    {
        await Task.Delay(300);
        Press(ProjectButton(label)); await Task.Delay(300);
        await Until(60, () => !app.IsBusy);
    }

    /// <summary>Opsional: container sekali pakai bernama vmc-uji, untuk menguji tombolnya tanpa menyentuh container lain.</summary>
    async Task TrialContainer(ProjectConfig first)
    {
        Func<ContainerInfo> now = () => app.Status.Containers.FirstOrDefault(c => c.Name == "vmc-uji");
        if (now() == null) return;
        var page = main.Projects; var log = page.Log;
        page.SelectedTab = ProjectsViewModel.LogTab; page.SelectKey("c:vmc-uji");
        Log("tombol, log awal: " + await Until(20, () => log.Total > 0));
        foreach (var label in new[] { "Stop", "Start", "Restart" })
        {
            await Tap(label);
            int mark = log.Total; bool on = now() != null && now().Running, stop = label == "Stop";
            var again = stop ? !log.Streaming : await Until(25, () => log.Streaming && log.Total > 0);
            Log("tombol " + label + ": berjalan=" + on + ", log " + (stop ? "selesai, tetap tampil: " + (again && mark > 0) : "tersambung lagi: " + again));
        }
        page.SelectKey(NavRow.KeyOf(first));
    }

    /// <summary>Membuka jendela Tambah/Ubah tanpa menyimpan.</summary>
    async Task EditWindow()
    {
        var p = app.Config.Projects[0];
        var edit = new ProjectEditViewModel(app.Config, p, app.Dialogs);
        var d = new ProjectWindow(edit) { Owner = w, Icon = w.Icon };
        d.Show(); await Task.Delay(400);
        var texts = Find<TextBox>(d).Select(b => b.Text).ToList();
        edit.Name = ""; Press(Find<Button>(d).First(b => "Simpan".Equals(b.Content))); await Task.Delay(300);
        Log("jendela Ubah: judul " + d.Title + ", terisi: " + (texts.Contains(p.Name) && texts.Contains(p.VmDir) && texts.Contains(p.WindowsDir)) + ", nama kosong ditolak: " + (edit.Result == null && !string.IsNullOrEmpty(edit.Error)));
        d.Close();
    }

    void Autostart()
    {
        var lnk = Path.Combine(dir, "uji.lnk"); File.Delete(lnk);
        var a = new Autostart(lnk) { Enabled = true };
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
        bool target = (string)shell.CreateShortcut(lnk).TargetPath == Environment.ProcessPath;
        a.Enabled = false;
        Log("shortcut autostart: " + target + ", bisa dilepas: " + !File.Exists(lnk) + ", .NET " + Environment.Version);
    }

    async Task OtherPages()
    {
        for (int i = 1; i < w.Tabs.Items.Count; i++)
        {
            w.Tabs.SelectedIndex = i; await Task.Delay(300);
            if (i == 1) { main.Vm.SelectedTab = 1; Log("log sistem: " + await Until(15, () => main.Vm.SystemLog.Text.Length > 100)); await Task.Delay(300); Shot("vm-log.png"); main.Vm.SelectedTab = 0; }
            if (i == 2)
            {
                main.Console.Input = "id; uname -r"; main.Console.AsRoot = true; await Task.Delay(100);
                Press(Labeled("Jalankan")); await Task.Delay(300);
                await Until(30, () => !app.IsBusy);
                Log("konsol root: " + main.Console.Output.Text.Contains("uid=0"));
            }
            if (i == 3)
            {
                Log("daftar layanan: " + await Until(20, () => main.System.Services != null && main.System.Services.Count > 5));
                var buttons = Find<Button>((SystemPage)((TabItem)w.Tabs.Items[3]).Content).Where(b => b.Content is string).ToList();
                Log("tombol layanan aktif: " + (buttons.Count == 8 && buttons.All(b => b.IsEnabled)));
                // Layanan yang dipakai aplikasi ini harus ditolak, jadi aman ditekan.
                main.System.Selected = main.System.Services.FirstOrDefault(s => s.Name == "ssh" && SystemService.ControlsVm(s.Name));
                if (main.System.Selected != null) { Press(buttons.First(b => "Stop".Equals(b.Content))); await Task.Delay(300); }
                Log("Stop SSH ditolak: " + (!app.IsBusy && app.StatusText.StartsWith("Layanan ini dipakai")));
            }
            if (i == 4) Log("setelan terisi: " + (main.Settings.Cpus == app.Config.Cpus.ToString() && main.Settings.Memory == app.Config.MemoryMb.ToString()));
            await Task.Delay(700); Shot("nav" + i + ".png");
        }
    }

    async Task Locking()
    {
        var tabs = w.Tabs;
        tabs.SelectedIndex = 0; await Task.Delay(1500);
        var t = DateTime.UtcNow;
        var job = app.Run("Uji kunci", ct => app.Ssh.Stream("sleep 40", false, 60, app.LogOutput, ct));
        await Task.Delay(5000);
        Log("masih aktif: [" + string.Join(", ", Find<Button>(w).Where(Click).Select(b => "" + b.Content).Concat(tabs.Items.Cast<TabItem>().Where(x => x.IsEnabled).Select(x => "tab " + x.Header))) + "]");
        for (int i = 0; i < tabs.Items.Count; i++)
        {
            // Paksa tiap halaman tampil untuk memastikan isinya ikut terkunci.
            tabs.SelectedIndex = i; await Task.Delay(150);
            Log("halaman " + i + ", bisa diklik: " + Find<Control>((DependencyObject)tabs.Template.FindName("PART_SelectedContentHost", tabs) ?? tabs).Count(c => !(c is ScrollViewer) && !(c is UserControl) && c.IsEnabled));
        }
        tabs.SelectedIndex = 0; await Task.Delay(150);
        Log("batalkan aktif: " + Click(w.BtnCancel) + ", progres tampil: " + w.BusyPanel.IsVisible);
        Shot("lock.png");
        Press(w.BtnCancel); await Task.Delay(50);
        Log("batalkan tidak bisa ditekan dua kali: " + !Click(w.BtnCancel));
        await job; await Task.Delay(100);
        Log("selesai " + (int)(DateTime.UtcNow - t).TotalSeconds + " dtk, terbuka lagi: " + (Click(w.BtnStart) && tabs.IsEnabled && !w.BtnCancel.IsVisible && !w.BusyPanel.IsVisible && tabs.SelectedIndex == 0));
    }
}
