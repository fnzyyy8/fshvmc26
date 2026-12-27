using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VmControl;

/// <summary>Menghubungkan proyek dari foldernya.</summary>
static partial class Tests
{
    static void ComposeLooks()
    {
        var root = TempDir();
        try
        {
            ComposeLook look(string text, string env = null)
            {
                File.WriteAllText(Path.Combine(root, "compose.yaml"), text.Replace("\t", "  "));
                File.Delete(Path.Combine(root, ".env"));
                if (env != null)
                    File.WriteAllText(Path.Combine(root, ".env"), env);
                return ComposeLook.At(root);
            }
            string ports(ComposeLook l) => string.Join(" ", l.Ports);

            var x = look("name: a\nservices:\n  web:\n    image: a # b\n    ports:\n      - \"8000:80\"\n      - 127.0.0.1:8001:81/tcp\n      - '53:53/udp'\n      - \"80\"\n      - 9100-9105:91\n    environment:\n      ports: 7\n  \"db\":\n    ports: ['3307:3306', \"3308:3306\"]\n\nvolumes:\n  data:\n  lain:\n");
            Ok(x.Services == 2 && ports(x) == "3307 3308 8000 8001" && !x.Broken, "compose: " + x.Services + " container, port " + ports(x));
            x = look("services:\n  web:\n    ports:\n    - target: 80\n      published: \"8000\"\n    - target: 53\n      published: 5300\n      protocol: udp\n    - published: 8002\n      target: 82\n    image: a\n");
            Ok(ports(x) == "8000 8002" && x.Services == 1, "bentuk panjang, tanpa indentasi tambahan: " + ports(x));
            x = look("services:\n  web:\n    ports:\n      - \"${WEB:-8000}:80\"\n      - \"${DB}:3306\"\n      - \"$LAIN:1\"\n      - \"${HILANG}:2\"\n", "DB=3307\nLAIN='3309'\n");
            Ok(ports(x) == "3307 3309 8000", "variabel dari .env, dan yang tidak diketahui dilewati: " + ports(x));
            x = look("services:\n  web:\n    image: a\n  alat:\n    profiles: [alat]\n    ports: [\"9000:9\"]\n");
            Ok(x.Services == 1 && ports(x) == "", "layanan dengan profil tidak ikut berjalan");
            Ok(look("web:\n  image: a\n").Broken && look("").Broken && !look("include:\n  - a.yaml\n").Broken, "tanpa services dan include: isinya salah");
            File.WriteAllText(Path.Combine(root, "compose.yaml"), "services:\r\n  web:\r\n    ports: [\"8000:80\"]\r\n");
            File.WriteAllText(Path.Combine(root, "compose.override.yaml"), "services:\r\n  web:\r\n    ports: [\"8005:80\"]\r\n  uji:\r\n    image: a\r\n");
            x = ComposeLook.At(root);
            Ok(x.Services == 2 && ports(x) == "8000 8005" && x.Files.Count == 2, "file override ikut dibaca");
            File.Delete(Path.Combine(root, "compose.yaml"));
            Ok(ComposeLook.At(root) == null, "tanpa file compose");
        }
        finally { Directory.Delete(root, true); }
    }

    static async Task Connecting()
    {
        var root = TempDir();
        try
        {
            var c = AppConfig.Load(Path.Combine(root, "data", "config.json"));
            c.SshPort = 1;
            c.QemuDir = root;
            c.Extras = false;
            FakeDisk(root);
            int port = FreeRun(6);
            string folder(string name, string compose = null)
            {
                var d = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
                if (compose != null)
                    File.WriteAllText(Path.Combine(d, "compose.yaml"), compose);
                return d;
            }
            var web = "services:\n  web:\n    ports: [\"" + port + ":80\", \"" + (port + 4) + ":81\"]\n  db:\n    image: a\n";
            var dialogs = new FakeDialogs();
            var app = new AppState(c, dialogs);
            c.Projects.Add(new ProjectConfig { Name = "Toko", WindowsDir = folder("Toko", web), VmDir = "/home/dev/toko", AutoSync = false, PortSets = [new PortSet { Files = "x", Asked = [port] }] });

            var v = new ConnectViewModel(app);
            Ok(v.IsEmpty && !v.HasProject && !v.ConnectAndRunCommand.CanExecute(null) && !v.ConnectCommand.CanExecute(null) && !v.EditDetailsCommand.CanExecute(null), "belum ada folder: hanya bisa memilih");
            var gudang = folder("Gudang", web);
            File.WriteAllText(Path.Combine(gudang, "a.txt"), "isi");
            await v.Choose(gudang);
            Ok(v.HasProject && v.Name == "Gudang" && v.Folder == gudang && v.Size == "2 file, 0 MB" && v.Compose == "compose.yaml, 2 container", "ringkasan: " + string.Join(" | ", v.Name, v.Size, v.Compose));
            Ok(v.Ports == port + " → " + (port + 1) + " (dipakai Toko), " + (port + 4), "port yang akan dialihkan disebut: " + v.Ports);
            Ok(v.Notes.Count == 0 && v.Problem == null && v.ConnectAndRunCommand.CanExecute(null) && v.ConnectCommand.CanExecute(null) && c.Projects.Count == 1, "semuanya siap, belum ada yang disimpan");

            File.WriteAllText(Path.Combine(gudang, ".env.example"), "A=1");
            await v.Choose(gudang);
            Ok(v.Notes.Single().Contains(".env.example") && v.ConnectAndRunCommand.CanExecute(null) && !File.Exists(Path.Combine(gudang, ".env")), "tanpa .env: diberi tahu, tidak dibuatkan");
            File.WriteAllText(Path.Combine(gudang, ".env"), "A=1");
            await v.Choose(gudang);
            Ok(v.Notes.Count == 0, ".env sudah ada");

            await v.Choose(folder("Kosong"));
            Ok(v.Problem.Contains("compose") && !v.ConnectAndRunCommand.CanExecute(null) && !v.ConnectCommand.CanExecute(null) && v.EditDetailsCommand.CanExecute(null), "tanpa file compose: " + v.Problem);
            var git = folder("Git");
            Directory.CreateDirectory(Path.Combine(git, ".git"));
            await v.Choose(git);
            Ok(v.Problem != null && !v.ConnectAndRunCommand.CanExecute(null) && v.ConnectCommand.CanExecute(null), "repositori tanpa file compose: hanya bisa dihubungkan");
            await v.Choose(folder("Rusak", "web:\n  image: a\n"));
            Ok(v.Problem.Contains("services") && !v.ConnectAndRunCommand.CanExecute(null), "isi compose salah: " + v.Problem);
            await v.Choose(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            Ok(v.Problem.Contains("terlalu luas") && !v.HasProject && !v.EditDetailsCommand.CanExecute(null), "folder terlalu luas ditolak");
            await v.Choose(folder(Path.Combine("Toko", "src")));
            Ok(v.Problem.Contains("Toko") && !v.ConnectCommand.CanExecute(null) && !v.EditDetailsCommand.CanExecute(null), "sudah termasuk proyek lain: " + v.Problem);
            await v.Choose(Path.Combine(root, "hilang"));
            Ok(v.Problem != null && !v.HasProject, "folder tidak ada");

            // Compose di subfolder repositori.
            folder(Path.Combine("Git", "docker"), web);
            await v.Choose(Path.Combine(git, "docker"));
            Ok(v.Problem == null && v.Folder == git && v.Compose == "docker/compose.yaml, 2 container" && v.ConnectAndRunCommand.CanExecute(null), "compose di subfolder repositori: " + v.Compose);

            // Folder terakhir yang menang.
            var slow = v.Choose(gudang);
            await v.Choose(git + "\\docker");
            await slow;
            Ok(v.Name == "Git", "memilih folder lain: hasil yang lama tidak menimpa");

            // Dari halaman Proyek.
            var ran = new List<string>();
            var page = new ProjectsViewModel(app, ReadOnlyCli(app)) { EnsureVm = (s, ct) => Task.CompletedTask };
            page.Up = (p, command, ct) => { ran.Add(p.Name); return Task.CompletedTask; };
            dialogs.Connecting = async x => { await x.Choose(gudang); return false; };
            await page.AddFrom(null);
            Ok(c.Projects.Count == 1, "Batal: tidak ada yang ditambahkan");
            dialogs.Connecting = async x => { await x.Choose(gudang); x.ConnectCommand.Execute(null); return true; };
            await page.AddFrom(null);
            var saved = AppConfig.Load(c.FilePath).Projects.Single(p => p.Name == "Gudang");
            Ok(saved.VmDir == "/home/dev/gudang" && saved.NewVmDir && saved.TwoWay == ProjectConfig.New().TwoWay && page.SelectedKey == "p:Gudang" && ran.Count == 0, "Hubungkan saja: tersimpan dan terpilih, tidak dijalankan");
            string opened = null;
            dialogs.Connecting = async x => { await (x.Loading ?? Task.CompletedTask); opened = x.Folder; x.ConnectAndRunCommand.Execute(null); return true; };
            app.ShowStatus(S());
            await page.AddFrom(git + "\\docker");
            await Eventually(() => app.IsIdle && ran.Count > 0);
            Ok(opened == git && ran.SequenceEqual(["Git"]) && c.Projects.Last().ComposeFiles == "docker/compose.yaml", "folder yang diseret: langsung diperiksa, lalu Hubungkan dan jalankan");
            dialogs.Connecting = async x => { await x.Choose(Path.Combine(root, "Kosong")); x.EditDetailsCommand.Execute(null); return true; };
            await page.AddFrom(null);
            Ok(dialogs.Edited.WindowsDir == Path.Combine(root, "Kosong") && dialogs.Edited.Name == "Kosong" && dialogs.Edited.VmDir == "/home/dev/kosong" && dialogs.Edited.Title == "Tambah proyek", "Ubah rincian membuka formulir yang sudah terisi");
        }
        finally { await DeleteSoon(root); }
    }
}
