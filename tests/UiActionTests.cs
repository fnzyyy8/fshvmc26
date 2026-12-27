using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Interop;
using VmControl;
using Page = VmControl.Page;

/// <summary>Tombol yang mengubah sesuatu atau membuka program lain.</summary>
static partial class Tests
{
    partial class UiTest
    {
        // ---------- kotak konfirmasi ----------

        /// <summary>Menekan tombol, lalu menjawab kotak konfirmasinya. Mengembalikan pertanyaannya, atau "" jika tidak ditanya.</summary>
        Task<string> PressAndAnswer(Button button, bool yes) => Answer(() => Press(button), yes);

        async Task<string> Answer(Func<Task> press, bool yes)
        {
            Func<AskWindow> dialog = () => w.OwnedWindows.OfType<AskWindow>().FirstOrDefault(x => x.IsLoaded);
            await press();
            if (!await Until(5, () => dialog() != null))
                return "";
            var box = dialog();
            await Press(Find<Button>(box).First(x => x.Content is string && x.IsCancel != yes));
            await Until(5, () => dialog() == null);
            await Task.Delay(300);
            return box.Question;
        }

        /// <summary>Seperti Confirm, untuk perintah di menu ⋯.</summary>
        async Task<string> ConfirmFrom(string menu, string label, bool yes)
        {
            await Task.Delay(300);
            var question = await Answer(() => ChooseFrom(menu, label), yes);
            await Until(90, () => !app.IsBusy);
            return question;
        }

        async Task<string> Confirm(Page page, string label, bool yes)
        {
            await Task.Delay(300);
            var question = await PressAndAnswer(ButtonOn(page, label), yes);
            await Until(90, () => !app.IsBusy);
            return question;
        }

        // ---------- proyek dan container ----------

        async Task CopyLog()
        {
            string text;
            try
            {
                text = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch (System.Runtime.InteropServices.COMException)
            {
                Console.WriteLine("lewat  Salin: clipboard tidak bisa dibuka, biasanya karena layar terkunci");
                return;
            }
            if (text == null && Clipboard.GetDataObject()?.GetFormats().Length > 0)
            {
                Console.WriteLine("lewat  Salin: clipboard berisi gambar atau file milik pengguna");
                return;
            }
            var list = Find<ListBox>(w).First(l => l.Name == "LogList");
            var log = main.Projects.Log;
            Ok(await Until(30, () => log.Lines.Count > 1), "log termuat sebelum disalin");
            try
            {
                await Press(ButtonOn(Page.Projects, "Salin"));
                Ok(Clipboard.GetText() == string.Join("\r\n", log.Lines.Select(l => l.Text)), "Salin tanpa pilihan: semua baris");
                list.SelectedItems.Clear();
                list.SelectedItems.Add(log.Lines[0]);
                await Press(ButtonOn(Page.Projects, "Salin"));
                Ok(Clipboard.GetText() == log.Lines[0].Text, "Salin baris yang dipilih saja");
            }
            finally
            {
                if (text == null)
                    Clipboard.Clear();
                else
                    Clipboard.SetDataObject(text, true);
            }
        }

        async Task RemoveContainers()
        {
            Func<string, bool> exists = key => main.Projects.Rows.Any(r => r.Key == key);
            main.Projects.SelectKey("c:" + trial);
            await CopyLog();
            var asked = await ConfirmFrom("ContainerMore", "Hapus", false);
            Ok(asked.StartsWith("Hapus container " + trial) && exists("c:" + trial), "Hapus container, dijawab Tidak: tetap ada");
            await ConfirmFrom("ContainerMore", "Hapus", true);
            Ok(!exists("c:" + trial) && app.StatusText.EndsWith("selesai"), "Hapus container, dijawab Ya: " + app.StatusText);

            var project = app.Config.Projects.First(p => p.Name == trial);
            main.Projects.SelectKey(NavRow.KeyOf(project));
            await ConfirmFrom("ProjectMore", "Hapus container", false);
            Ok(app.ContainersOf(project).Count == 1, "Hapus container proyek, dijawab Tidak: tetap ada");
            await ConfirmFrom("ProjectMore", "Hapus container", true);
            Ok(app.ContainersOf(project).Count == 0 && exists("p:" + trial), "Hapus container proyek, dijawab Ya: container hilang, proyek tetap");
        }

        static void Fill(ProjectWindow d, string property, string value) => Find<TextBox>(d).First(b => b.GetBindingExpression(TextBox.TextProperty).ParentBinding.Path.Path == property).Text = value;

        /// <summary>Membuka jendela Tambah/Ubah lewat tombolnya, mengisinya, lalu menekan tombol penutup.</summary>
        async Task Edit(string open, string close, params string[] values)
        {
            if (open == "Tambah")
            {
                await Press(ButtonOn(Page.Projects, open));
                Func<ConnectWindow> first = () => Application.Current.Windows.OfType<ConnectWindow>().FirstOrDefault(c => c.IsLoaded);
                Ok(await Until(5, () => first() != null), "Tambah membuka jendela Hubungkan");
                var connect = (ConnectViewModel)first().DataContext;
                var empty = Directory.CreateTempSubdirectory("vmc-ui-"); // di luar proyek mana pun
                await connect.Choose(empty.FullName);
                empty.Delete();
                Ok(connect.Problem != null && !connect.ConnectCommand.CanExecute(null), "folder tanpa file compose: " + connect.Problem);
                await Press(Find<Button>(first()).First(b => VmControl.T.EditDetails.Equals(b.Content)));
            }
            else
                await ChooseFrom("ProjectMore", open);
            Func<ProjectWindow> window = () => Application.Current.Windows.OfType<ProjectWindow>().FirstOrDefault(d => d.IsLoaded);
            Ok(await Until(5, () => window() != null), open + " membuka jendela");
            var d = window();
            ((ProjectEditViewModel)d.DataContext).ShowMore = true; // sebagian isian ada di Pengaturan lain
            await Until(5, () => Find<CheckBox>(d).Count(b => b.IsVisible) > 1);
            for (int i = 0; i < values.Length; i += 2)
                Fill(d, values[i], values[i + 1]);
            // Tanpa sinkronisasi, supaya isi folder uji tidak terkirim ke VM.
            Find<CheckBox>(d).First(b => b.GetBindingExpression(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty).ParentBinding.Path.Path == "AutoSync").IsChecked = false;
            await Press(Find<Button>(d).First(b => close.Equals(b.Content)));
            Ok(await Until(5, () => window() == null), open + ", " + close + " menutup jendela");
        }

        async Task SaveProject()
        {
            var name = trial + "-b";
            Func<ProjectConfig> saved = () => AppConfig.Load(app.Config.FilePath).Projects.FirstOrDefault(p => p.Name == name);
            await Edit("Tambah", "Batal", "Name", name);
            Ok(saved() == null, "Tambah lalu Batal: tidak tersimpan");
            await Edit("Tambah", "Simpan", "Name", name, "WindowsDir", dir, "VmDir", "/home/dev/" + name, "Url", "http://127.0.0.1:18799");
            Ok(saved() != null && saved().Url.EndsWith("18799") && main.Projects.SelectedKey == "p:" + name, "Tambah lalu Simpan: tersimpan dan terpilih");
            await Edit("Ubah proyek", "Simpan", "Url", "http://127.0.0.1:18798");
            Ok(saved().Url.EndsWith("18798"), "Ubah lalu Simpan: perubahan tersimpan");
            await ConfirmFrom("ProjectMore", "Lepas dari daftar", false);
            Ok(saved() != null, "Lepas dari daftar, dijawab Tidak: tetap ada");
            await ConfirmFrom("ProjectMore", "Lepas dari daftar", true);
            Ok(saved() == null && main.Projects.Rows.All(r => r.Key != "p:" + name), "Lepas dari daftar, dijawab Ya: hilang dari daftar");
        }

        // ---------- terminal ----------

        async Task<Dictionary<string, string>> Terminals()
        {
            var r = await app.Ssh.Run("ps -eo pid=,tty=,user=,args= | awk '$2 ~ /^pts/'", 40, true);
            return r.Out.Split('\n').Where(l => l.Trim().Length > 0).Select(l => l.Trim()).ToDictionary(l => l.Split(' ')[0]);
        }

        /// <summary>Program ssh yang membuka terminal, bukan tunnel atau perintah biasa.</summary>
        static List<int> SshWindows()
        {
            using (var s = new System.Management.ManagementObjectSearcher("select ProcessId, CommandLine from Win32_Process where Name='ssh.exe'"))
                return s.Get().Cast<System.Management.ManagementBaseObject>().Where(o => ("" + o["CommandLine"]).Contains(" -t dev@")).Select(o => Convert.ToInt32(o["ProcessId"])).ToList();
        }

        /// <summary>Menekan tombol terminal, memastikan sesinya muncul di VM, lalu menutup sesi itu saja.</summary>
        Task Terminal(Page page, string label, string expected) => Terminal(() => Press(ButtonOn(page, label)), label, expected);

        async Task Terminal(Func<Task> press, string label, string expected)
        {
            var before = await Terminals();
            var windows = SshWindows();
            await press();
            var opened = new Dictionary<string, string>();
            for (int i = 0; i < 12 && !opened.Values.Any(v => v.Contains(expected)); i++)
            {
                await Task.Delay(1500);
                opened = (await Terminals()).Where(t => !before.ContainsKey(t.Key)).ToDictionary(t => t.Key, t => t.Value);
            }
            Ok(opened.Values.Any(v => v.Contains(expected)) && SshWindows().Except(windows).Count() == 1, label + " membuka sesi: " + string.Join(" | ", opened.Values));
            // Ditutup dari sisi VM. Jendelanya ikut tertutup, dan tidak ada sesi yang tertinggal di VM.
            if (opened.Values.Select(v => v.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]).Distinct().Count() <= 2) // sudo membuat pts kedua
                await app.Ssh.Run("kill -HUP " + string.Join(" ", opened.Keys), 30, true);
            Ok(await Until(20, () => !SshWindows().Except(windows).Any()), label + ": jendelanya tertutup lagi");
        }

        async Task AllTerminals()
        {
            await Open(Page.Projects);
            main.Projects.SelectKey("c:" + trial);
            await Task.Delay(300);
            await Terminal(Page.Projects, "Shell", "docker exec -it " + trial);
            main.Projects.SelectKey("p:" + trial);
            await Task.Delay(300);
            await Terminal(() => ChooseFrom("ProjectMore", "Terminal"), "Terminal", "bash -l");
            await Open(Page.Vm);
            await Terminal(Page.Vm, "Terminal VM", "-bash");
            await Terminal(Page.Vm, "Terminal root", "root");
        }

        // ---------- halaman Sistem ----------

        /// <summary>Memakai layanan sementara yang hanya hidup sampai VM dimatikan.</summary>
        async Task ServiceButtons()
        {
            await Open(Page.System);
            var page = main.System;
            await Press(ButtonOn(Page.System, "Muat ulang daftar"));
            Ok(await Until(20, () => page.Services.Any(s => s.Name == trial)), "Muat ulang daftar menemukan layanan baru");
            Func<Task<string>> pid = async () => (await app.Ssh.Run("systemctl show -p MainPID --value " + trial, 30)).Out.Trim();
            Action select = () => page.Selected = page.Services.FirstOrDefault(s => s.Name == trial);
            select();
            var first = await pid();
            await Confirm(Page.System, "Stop", false);
            Ok(await pid() == first, "layanan, Stop dijawab Tidak: tetap berjalan");
            await Confirm(Page.System, "Stop", true);
            await Until(20, () => page.Selected != null && page.Selected.State.StartsWith("inactive"));
            Ok(await pid() == "0" && page.Selected?.State.StartsWith("inactive") == true, "layanan, Stop dijawab Ya: berhenti");
            await PressAndWait(Page.System, "Start");
            var second = await pid();
            Ok(second != "0" && await Until(20, () => page.Selected != null && page.Selected.State.StartsWith("active")), "layanan, Start: berjalan lagi");
            await Confirm(Page.System, "Restart", true);
            var third = await pid();
            Ok(third != "0" && third != second, "layanan, Restart: proses diganti");
            await Until(20, () => page.Selected != null);
            await PressAndWait(Page.System, "Lihat log");
            Ok(main.SelectedPage == Page.Console && main.Console.Output.Text.Contains("Started " + trial), "Lihat log tampil di Konsol");

            await Open(Page.System);
            await PressAndWait(Page.System, "Rincian disk");
            Ok(main.Console.Output.Text.Contains("Build Cache"), "Rincian disk tampil di Konsol");
            foreach (var label in new[] { "Perbarui paket Ubuntu", "Bersihkan cache Docker" })
            {
                await Open(Page.System);
                var question = await Confirm(Page.System, label, false);
                Ok(question.EndsWith("?") || question.Contains("tidak disentuh") || question.Contains("restart"), label + " bertanya dulu");
                Ok(main.SelectedPage == Page.System && !app.IsBusy, label + ", dijawab Tidak: tidak ada yang dijalankan");
            }
        }

        // ---------- snapshot ----------

        async Task SnapshotWhileRunning()
        {
            await Open(Page.Settings);
            main.Settings.SnapshotName = "uji";
            await PressAndWait(Page.Settings, "Buat snapshot");
            Ok(app.StatusText.Contains("Matikan VM dulu"), "snapshot ditolak saat VM menyala");
        }

        public async void RunSnapshot()
        {
            try
            {
                await Until(40, () => app.Loaded);
                await Open(Page.Settings);
                var s = main.Settings;
                var disk = app.Qemu.Disk;
                Func<string, Task<CmdResult>> img = a => ProcessRunner.Exec(app.Qemu.QemuImg, a, 60000, null, System.Threading.CancellationToken.None);
                Func<string, Task<bool>> holds = async raw => (await img("compare \"" + raw + "\" \"" + disk + "\"")).Ok;
                string old = Path.Combine(dir, "lama.raw"), fresh = Path.Combine(dir, "baru.raw");

                s.SnapshotName = "sebelum";
                await PressAndWait(Page.Settings, "Buat snapshot");
                Ok(await Until(10, () => s.Snapshots.Contains("sebelum")), "Buat snapshot: " + app.StatusText);
                Ok((await img("convert -n -f raw -O qcow2 \"" + fresh + "\" \"" + disk + "\"")).Ok && await holds(fresh), "isi disk uji diganti");
                s.SelectedSnapshot = "sebelum";
                await Confirm(Page.Settings, "Kembalikan", false);
                Ok(await holds(fresh), "Kembalikan, dijawab Tidak: disk tetap");
                s.SelectedSnapshot = "sebelum";
                await Confirm(Page.Settings, "Kembalikan", true);
                Ok(await holds(old), "Kembalikan, dijawab Ya: isi disk kembali seperti semula");
                s.SelectedSnapshot = "sebelum";
                await Confirm(Page.Settings, "Hapus", false);
                Ok(s.Snapshots.Contains("sebelum"), "Hapus snapshot, dijawab Tidak: tetap ada");
                s.SelectedSnapshot = "sebelum";
                await Confirm(Page.Settings, "Hapus", true);
                Ok(await Until(10, () => s.Snapshots.Count == 0) && await holds(old), "Hapus snapshot, dijawab Ya: hilang, isi disk tetap");
            }
            catch (Exception e) { Ok(false, "uji snapshot berhenti: " + e); }
            finally { await Finish(); }
        }

        // ---------- membuka program lain ----------

        public async void RunLinks()
        {
            try
            {
                await Until(40, () => app.Loaded && app.Status.DockerOk);
                Ok(await Until(60, () => main.Projects.Rows.Any(r => r.Links.Count > 0)), "tombol port tampil");
                var link = Find<Button>(Body(Page.Projects)).First(b => b.IsVisible && ("" + b.Content).StartsWith(":"));
                await Press(link);
                Ok(app.Activity.Text.Contains("Membuka " + link.CommandParameter), "tombol port " + link.Content + " membuka " + link.CommandParameter);
                await Open(Page.Vm);
                await Press(ButtonOn(Page.Vm, "Portainer"));
                var before = Process.GetProcessesByName("mstsc").Select(p => p.Id).ToHashSet();
                await Press(ButtonOn(Page.Vm, "Desktop Ubuntu"));
                Func<Process> rdp = () => Process.GetProcessesByName("mstsc").FirstOrDefault(p => !before.Contains(p.Id));
                Ok(await Until(10, () => rdp() != null), "Desktop Ubuntu membuka Remote Desktop");
                await Task.Delay(3000);
                rdp()?.Kill();
                Ok(!app.Activity.Text.Contains("Kesalahan:"), "tidak ada kesalahan");
            }
            catch (Exception e) { Ok(false, "uji tautan berhenti: " + e); }
            finally { await Finish(); }
        }

        // ---------- daya VM ----------

        /// <summary>Mematikan dan menyalakan VM sungguhan. Semua proyek ikut berhenti sebentar.</summary>
        public async void RunPower()
        {
            try
            {
                Ok(await Until(40, () => app.Loaded && app.Status.DockerOk), "status VM terbaca");
                var running = app.Config.Projects.Where(p => app.ContainersOf(p).Any(c => c.Running)).ToList();
                Ok(running.All(p => p.AutoStart), "semua proyek yang berjalan akan dijalankan lagi saat Docker dinyalakan");
                if (running.Any(p => !p.AutoStart))
                    return;
                int vm = Pid();

                var asked = await Answer(() => Choose(w.ItemTurnOff), false);
                Ok(asked.StartsWith("Matikan Docker?") && !app.IsBusy && Pid() == vm, "Stop, dijawab Tidak: VM tetap menyala");
                var t = Stopwatch.StartNew();
                await Answer(() => Choose(w.ItemTurnOff), true);
                Ok(app.IsBusy && w.BtnCancel.IsVisible, "Stop: proses berjalan dan bisa dibatalkan");
                Ok(await Until(240, () => app.StatusText.StartsWith("Mematikan Docker, tidak bisa")) && !w.BtnCancel.IsVisible, "Batalkan hilang setelah perintah mati dikirim");
                Ok(await Until(240, () => !app.IsBusy) && Pid() == 0 && main.Head.State == DockerState.Off, "Stop: " + app.StatusText + ", " + (int)t.Elapsed.TotalSeconds + " dtk");
                await Shot("power-off.png");

                await StartAndCheck(running, "Nyalakan", () => Press(w.BtnHead));
                vm = Pid();
                asked = await Answer(() => Choose(w.ItemRestart), false);
                Ok(asked.StartsWith("Nyalakan ulang Docker?") && !app.IsBusy && Pid() == vm, "Restart, dijawab Tidak: VM tetap menyala");
                await StartAndCheck(running, "Restart", () => Answer(() => Choose(w.ItemRestart), true));
                Ok(Pid() != vm, "Restart: VM benar-benar dinyalakan ulang");
                Ok(!app.Activity.Text.Contains("Kesalahan:"), "tidak ada kesalahan yang tercatat di Aktivitas");
            }
            catch (Exception e) { Ok(false, "uji daya berhenti: " + e); }
            finally { await Finish(); }
        }

        /// <summary>Membuka menu Docker, lalu memilih isinya.</summary>
        async Task Choose(MenuItem item)
        {
            await Press(w.BtnMore);
            ((IInvokeProvider)new MenuItemAutomationPeer(item)).Invoke();
            w.BtnMore.ContextMenu.IsOpen = false;
            await Task.Delay(300);
        }

        int Pid() { using (var p = app.Qemu.FindProcess()) return p == null ? 0 : p.Id; }

        async Task StartAndCheck(List<ProjectConfig> projects, string label, Func<Task> press)
        {
            var t = Stopwatch.StartNew();
            await press();
            // Restart adalah dua pekerjaan berurutan, jadi tunggu pekerjaan menyalakannya yang selesai.
            Ok(await Until(900, () => !app.IsBusy && app.StatusText.StartsWith("Menyalakan Docker: ")) && app.StatusText == "Menyalakan Docker: selesai", label + ": " + app.StatusText + ", " + (int)t.Elapsed.TotalSeconds + " dtk");
            Ok(app.Status.DockerOk && projects.All(p => app.ContainersOf(p).All(c => c.Running)), label + ": semua container proyek berjalan");
            foreach (var p in projects.Where(p => !string.IsNullOrEmpty(p.Url)))
                Ok(await Until(600, () => app.Status.Urls.TryGetValue(p.Name, out bool ok) && ok), label + ": " + p.Name + " bisa dibuka setelah " + (int)t.Elapsed.TotalSeconds + " dtk");
        }
    }
}
