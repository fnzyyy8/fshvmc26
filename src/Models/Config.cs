using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;

namespace VmControl;

/// <summary>Port yang diminta satu kumpulan file compose.</summary>
public class PortSet
{
    /// <summary>File compose di VM, dipisah titik dua. Kosong jika portnya baru diketahui dari container yang berjalan.</summary>
    public string Files { get; set; } = "";
    /// <summary>Tanda isi filenya. Jika berganti, portnya dibaca ulang.</summary>
    public string Key { get; set; } = "";
    public List<int> Asked { get; set; } = new();
    /// <summary>Yang sudah ditulis di Override.</summary>
    public Dictionary<int, int> Moved { get; set; } = new();
    public string Override { get; set; } = "";
    /// <summary>Layanan yang perintah start-nya dijaga StartGuard. null jika dicatat sebelum isian ini ada.</summary>
    public List<GuardedService> Guarded { get; set; }
    /// <summary>Layanan yang diberi alamat host.docker.internal. null jika dicatat sebelum isian ini ada.</summary>
    public List<string> Hosts { get; set; }
}

/// <summary>Layanan yang menjalankan kode proyek.</summary>
public class GuardedService
{
    public string Name { get; set; } = "";
    /// <summary>NODE_OPTIONS dan PHP_INI_SCAN_DIR di file compose. null jika tidak ditulis di sana.</summary>
    public string Node { get; set; }
    public string Php { get; set; }
    /// <summary>Letaknya di VM. null jika layanannya memakai image jadi.</summary>
    public string Dockerfile { get; set; }
}

public class ProjectConfig
{
    public string Name { get; set; }
    public string WindowsDir { get; set; }
    public string VmDir { get; set; }
    /// <summary>Dipisah koma. Kosong = bawaan docker compose.</summary>
    public string ComposeFiles { get; set; }
    public string Url { get; set; }
    /// <summary>Port yang dibuka ke Windows, dipisah koma.</summary>
    public string Ports { get; set; }
    public bool AutoSync { get; set; }
    public bool AutoStart { get; set; }
    /// <summary>Tidak pernah disalin. "/nama" = hanya di akar proyek, "nama" = di folder mana pun, "nama@file" = di folder mana pun yang juga berisi file itu.</summary>
    public string Exclude { get; set; }
    /// <summary>Hanya disalin saat folder di VM belum ada.</summary>
    public string FirstCopyOnly { get; set; }
    /// <summary>Lewati folder yang diabaikan .gitignore, dan hapus di VM file yang dihapus di Windows. Mati untuk proyek lama.</summary>
    public bool UseGitIgnore { get; set; }
    /// <summary>Perubahan di VM juga diambil ke Windows. Menyala untuk proyek baru; proyek lama tidak berubah.</summary>
    public bool TwoWay { get; set; }
    /// <summary>vendor, node_modules, dan sejenisnya disalin dari VM ke Windows, supaya IDE bisa membacanya. Tidak pernah dikirim balik.</summary>
    public bool CopyPackages { get; set; } = true;
    /// <summary>Folder di VM belum pernah dipakai proyek ini. Jika ternyata sudah berisi file, tidak ada yang disalin ke sana.</summary>
    public bool NewVmDir { get; set; }

    /// <summary>Port di VM dan port penggantinya di Windows, karena port aslinya dipakai program lain. Tidak pernah diubah di tempat, hanya diganti seluruhnya.</summary>
    public Dictionary<int, int> PortMap { get; set => field = value ?? new(); } = new();
    /// <summary>Port di file compose dan penggantinya di VM, karena port aslinya dipakai proyek lain. Diganti seluruhnya, seperti PortMap.</summary>
    public Dictionary<int, int> VmPortMap { get; set => field = value ?? new(); } = new();
    public List<PortSet> PortSets { get; set => field = value ?? new(); } = new();
    /// <summary>Port tidak pernah dialihkan. Untuk aplikasi yang menulis portnya sendiri.</summary>
    public bool FixedPorts { get; set; }
    // Nama di file setelan sengaja baru: versi 3.0.2 menyimpan false untuk semua proyek, karena dulu bawaannya mati.
    /// <summary>"php artisan migrate" dan "db:seed" dari skrip start container dilewati. Menyala kecuali dimatikan pengguna.</summary>
    [JsonPropertyName("GuardMigrate")] public bool SkipMigrate { get; set; } = true;
    /// <summary>"composer install" dan "npm ci" dari skrip start dilewati jika daftar paketnya tidak berubah. Menyala kecuali dimatikan pengguna.</summary>
    [JsonPropertyName("GuardInstall")] public bool SkipInstall { get; set; } = true;

    /// <summary>Layanan yang dipakai "vmc", untuk setiap folder compose di VM. Diganti seluruhnya, seperti PortMap.</summary>
    public Dictionary<string, string> Services { get; set => field = value ?? new(); } = new();

    /// <summary>Port di Windows untuk port VM ini.</summary>
    public int LocalPort(int vmPort) => FixedPorts ? vmPort : PortMap.GetValueOrDefault(vmPort, vmPort);

    /// <summary>Port di VM untuk port yang ditulis di file compose atau di setelan proyek.</summary>
    public int VmPort(int asked) => FixedPorts ? asked : VmPortMap.GetValueOrDefault(asked, asked);

    /// <summary>Port yang diminta file compose untuk port VM ini.</summary>
    public int AskedPort(int vmPort) => FixedPorts ? vmPort : VmPortMap.Where(m => m.Value == vmPort).Select(m => m.Key).FirstOrDefault(vmPort);

    /// <summary>Port milik proyek ini, juga saat sedang mati.</summary>
    /// <param name="local">Termasuk port penggantinya di Windows.</param>
    public HashSet<int> Claims(bool local = true)
    {
        var mine = PortSets.SelectMany(s => s.Asked).Concat(PortList()).ToHashSet();
        if (Uri.TryCreate(Url, UriKind.Absolute, out Uri u) && u.IsLoopback)
            mine.Add(u.Port);
        return mine.Select(VmPort).Concat(local && !FixedPorts ? PortMap.Values : Enumerable.Empty<int>()).ToHashSet();
    }

    /// <summary>Url dengan port yang benar-benar dibuka di laptop ini.</summary>
    [JsonIgnore] public string LocalUrl => Uri.TryCreate(Url, UriKind.Absolute, out Uri u) ? LocalUrlOf(u, LocalPort) : Url;

    string LocalUrlOf(Uri u, Func<int, int> local)
    {
        int port = local(VmPort(u.Port));
        if (!u.IsLoopback || port == u.Port)
            return Url;
        return new UriBuilder(u) { Port = port }.Uri.AbsoluteUri;
    }

    /// <summary>Nilai untuk isian yang tidak ada di setelan lama. Proyek baru memakai New.</summary>
    public ProjectConfig()
    {
        Name = "";
        WindowsDir = "";
        VmDir = "";
        ComposeFiles = "";
        Url = "";
        Ports = "";
        AutoSync = true;
        Exclude = DefaultExclude;
        FirstCopyOnly = "/storage";
    }

    /// <summary>Aturan proyek baru, baik yang ditambahkan sendiri maupun yang dikenali dari terminal.</summary>
    public static ProjectConfig New() => new ProjectConfig { Exclude = ".git, node_modules, .venv, __pycache__", FirstCopyOnly = "", UseGitIgnore = true, NewVmDir = true, TwoWay = true };

    /// <summary>Proyek yang perintahnya berjalan langsung di VM. Paketnya tidak dikirim dari Windows walaupun belum ada .gitignore.</summary>
    public static ProjectConfig NewInVm(ProjectConfig p)
    {
        p.Exclude += ", vendor@composer.json, target@pom.xml, target@Cargo.toml";
        return p;
    }

    public const string DefaultExclude = "/vendor, node_modules, .git, .idea, /public/build, /public/hot";

    public static List<string> Split(string s)
    {
        return (s ?? "").Split(new[] { ',', ';', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
    }

    public List<int> PortList()
    {
        var r = new List<int>();
        foreach (var p in Split(Ports))
        {
            if (int.TryParse(p, out int n) && n > 0 && n < 65536)
                r.Add(n);
        }
        return r;
    }

    /// <summary>Alamat browser: alamat aplikasi dulu, lalu tiap port yang ditentukan. Tanpa duplikat. Kuncinya port VM.</summary>
    /// <param name="local">Port di Windows untuk port VM.</param>
    public List<KeyValuePair<int, string>> WebLinks(Func<int, int> local)
    {
        var r = new List<KeyValuePair<int, string>>();
        if (Uri.TryCreate(Url, UriKind.Absolute, out Uri u) && (u.Scheme == "http" || u.Scheme == "https"))
            r.Add(new KeyValuePair<int, string>(u.IsLoopback ? VmPort(u.Port) : u.Port, !u.IsLoopback || local(VmPort(u.Port)) == u.Port ? u.AbsoluteUri : LocalUrlOf(u, local)));
        foreach (var p in PortList().Select(VmPort))
            if (r.All(x => x.Key != p))
                r.Add(new KeyValuePair<int, string>(p, (p == 8443 || p == 9443 ? "https" : "http") + "://127.0.0.1:" + local(p) + "/"));
        return r;
    }

    /// <summary>Container milik proyek ini, termasuk yang dijalankan dari subfoldernya.</summary>
    public bool Owns(string workingDir) => !string.IsNullOrEmpty(VmDir) && ((workingDir ?? "") + "/").StartsWith(VmDir.TrimEnd('/') + "/", StringComparison.Ordinal);

    public ProjectConfig Clone() => (ProjectConfig)MemberwiseClone();

    /// <summary>Mengembalikan pesan kesalahan, atau null jika valid.</summary>
    public string Validate(string vmUser)
    {
        if (string.IsNullOrWhiteSpace(Name))
            return T.NameRequired;
        if (!IsSafeVmDir(VmDir, vmUser))
            return T.BadVmFolder(vmUser);
        if (AutoSync && !Directory.Exists(WindowsDir))
            return T.WindowsFolderMissing(WindowsDir);
        foreach (var p in Split(Ports))
        {
            if (!int.TryParse(p, out int n) || n < 1024 || n > 65535)
                return T.BadPort(p);
        }
        if (!string.IsNullOrWhiteSpace(Url) &&
            (!Uri.TryCreate(Url, UriKind.Absolute, out Uri u) || (u.Scheme != "http" && u.Scheme != "https")))
            return T.BadUrl;
        return null;
    }

    /// <summary>Pengaman: sinkronisasi menghapus file di folder ini, jadi folder home sendiri ditolak.</summary>
    public static bool IsSafeVmDir(string dir, string user)
    {
        if (string.IsNullOrEmpty(dir))
            return false;
        var prefix = "/home/" + user + "/";
        if (!dir.StartsWith(prefix, StringComparison.Ordinal))
            return false;
        var parts = dir.Substring(prefix.Length).Split('/');
        return parts.All(p => Regex.IsMatch(p, @"^[A-Za-z0-9_][A-Za-z0-9._-]*\z"));
    }
}

public class AppConfig
{
    public string QemuDir { get; set; }
    public string User { get; set; }
    public int SshPort { get; set; }
    public int Cpus { get; set; }
    /// <summary>Ukuran disk VM dalam GB. 0 = biarkan. Disk hanya bisa dibesarkan, saat VM dinyalakan.</summary>
    public int DiskGb { get; set; }
    public int MemoryMb { get; set; }
    // Nama di file setelan sengaja baru: aksesnya tanpa password, jadi yang dulu menyala ditutup satu kali.
    [JsonPropertyName("OpenDockerPort")] public bool DockerTunnel { get; set; }
    public bool Notify { get; set; }
    /// <summary>VM ini punya Portainer dan desktop Ubuntu. Tidak ada di VM hasil penyiapan otomatis; setelan lama tanpa isian ini berarti ada.</summary>
    public bool Extras { get; set; }
    /// <summary>Hanya berlaku jika aplikasi dibuka saat masuk Windows.</summary>
    public bool StartAtLogin { get; set; }
    /// <summary>"id" atau "en". Hanya untuk aplikasinya; terminal selalu berbahasa Inggris.</summary>
    public string Language { get; set; }
    public List<ProjectConfig> Projects { get; set; }
    /// <summary>Setelan proyek yang dilepas, supaya folder yang didaftarkan lagi kembali ke folder VM dan datanya. null di setelan lama.</summary>
    public List<ProjectConfig> Removed { get; set; }

    /// <summary>Mendaftarkan proyek. Belum disimpan.</summary>
    public void Add(ProjectConfig p)
    {
        Projects.Add(p);
        Removed?.RemoveAll(x => x.VmDir == p.VmDir);
    }

    /// <summary>Melepas proyek dan mengingat setelannya. Belum disimpan.</summary>
    public void Remove(ProjectConfig p)
    {
        if (!Projects.Remove(p))
            return;
        Removed ??= new();
        Removed.RemoveAll(x => x.VmDir == p.VmDir);
        Removed.Add(p);
    }

    [JsonIgnore] public string FilePath;
    [JsonIgnore] public string DataDir => Path.GetDirectoryName(FilePath);

    static readonly JsonSerializerOptions Json = new JsonSerializerOptions
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Nilai untuk isian yang tidak ada di setelan lama. Aplikasi baru memakai New.</summary>
    public AppConfig()
    {
        QemuDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "qemu-ubuntu");
        User = "dev";
        SshPort = 2222;
        Cpus = 2;
        MemoryMb = 6144;
        Notify = true;
        Extras = true;
        Language = "id";
        Projects = new List<ProjectConfig>();
    }

    /// <summary>Setelan aplikasi yang baru dipasang: tanpa port Docker yang terbuka tanpa password, dan tanpa layanan tambahan di VM. Booting memakan sekitar satu menit (uji 0A), jadi Docker menyala bersama Windows.</summary>
    static AppConfig New() => new AppConfig { Removed = new(), Extras = false, StartAtLogin = true };

    public static string DefaultPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VMControl", "config.json");

    public static AppConfig Load(string path)
    {
        AppConfig c;
        if (File.Exists(path))
        {
            try
            {
                c = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path, Encoding.UTF8), Json);
            }
            catch (JsonException e) { throw new InvalidDataException(T.ConfigBroken(path), e); }
            if (c == null)
                throw new InvalidDataException(T.ConfigEmpty(path));
            if (c.Projects == null)
                c.Projects = new List<ProjectConfig>();
            c.Removed ??= LostFrom(path + ".bak", c);
        }
        else
            c = New();
        c.FilePath = path;
        Directory.CreateDirectory(c.DataDir);
        return c;
    }

    /// <summary>Versi lama tidak mengingat proyek yang dilepas. Yang terakhir masih ada di setelan cadangan.</summary>
    static List<ProjectConfig> LostFrom(string backup, AppConfig now)
    {
        try
        {
            var old = File.Exists(backup) ? JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(backup, Encoding.UTF8), Json)?.Projects : null;
            return (old ?? new()).Where(p => p != null && now.Projects.All(x => x.VmDir != p.VmDir)).ToList();
        }
        catch (Exception e) when (e is JsonException || e is IOException || e is UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json), new UTF8Encoding(false));
        for (int i = 1; ; i++)
            try
            {
                if (File.Exists(FilePath))
                    File.Replace(tmp, FilePath, FilePath + ".bak");
                else
                    File.Move(tmp, FilePath);
                return;
            }
            catch (IOException) when (i < 10) { Thread.Sleep(100); } // pemindai Windows bisa memegang file sesaat
    }
}
