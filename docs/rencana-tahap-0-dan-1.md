# Perintah `docker` di Windows (Tahap 0 dan 1): Rencana Kerja

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** `docker compose up -d` yang diketik di terminal Windows mana pun berjalan di VM, dengan kode terbaru dari folder proyek.

**Architecture:** `docker.exe` kecil mengirim argumen dan folder saat ini ke VM Control lewat named pipe. VM Control menyalakan VM, mengenali proyek, dan menyalin file, lalu membalas dengan perintah SSH. `docker.exe` menjalankannya di terminal yang sama dan meneruskan kode keluarnya.

**Tech Stack:** C# / .NET 10, WPF, named pipe, OpenSSH bawaan Windows, QEMU, Docker Compose di Ubuntu.

**Spec:** [rancangan-pengganti-docker-desktop.md](rancangan-pengganti-docker-desktop.md)

Status: selesai 25 Desember 2026, kecuali Task 0D yang menunggu laptop baru. Hasil ujinya ada di [hasil-tahap-0.md](hasil-tahap-0.md), dan kemajuan berikutnya di [peta-jalan.md](peta-jalan.md).

## Global Constraints

- Semua langkah berjalan sebagai akun Windows biasa. Tidak ada langkah yang memerlukan admin atau izin IT.
- Program yang diblokir kebijakan laptop tidak diakali. Catat hasilnya dan berhenti.
- Jika sinkronisasi gagal, perintah Docker **tidak dijalankan**.
- Pesan VM Control ditulis ke stderr dengan awalan `[VM Control] `. Stdout hanya berisi keluaran Docker.
- Kode keluar `docker.exe` sama dengan kode keluar perintah di VM.
- Named pipe hanya bisa dibuka akun yang sama (`PipeOptions.CurrentUserOnly` di kedua sisi).
- Konfirmasi salinan pertama jika lebih dari 1 GB atau 50.000 file.
- Tidak ada bahasa pemrograman yang diperlakukan khusus untuk proyek baru.
- Proyek lama mempertahankan pengecualiannya. VM dan `config.json` lama tetap dipakai.
- Kode di `Models`, `Services`, dan `ViewModels` tidak boleh memakai `System.Windows` (dijaga tes `Layers`).
- Pesan pengguna dan komentar memakai bahasa Indonesia, mengikuti kode yang ada.
- Paket NuGet yang boleh ditambahkan di tahap 1 hanya `Ignore` 0.2.1 (Task 5) dan `Microsoft.Windows.CsWin32` 0.3.382 (Task 7 dan 8, `PrivateAssets="all"`). Alasannya ada di [peta-jalan.md](peta-jalan.md).
- Git hanya dijalankan pengguna di Windows. VM Control membaca `.git`, tetapi tidak pernah mengubahnya.

## Review Focus

1. **Huruf besar-kecil folder:** `cd C:\KERJA\TOKO\API` harus menuju `api` yang benar di Linux. Tes di Task 2.
2. **Opsi milik program di container:** pada `docker compose exec app php -v`, `-v` bukan volume dan tidak boleh diubah. Tes di Task 3.
3. **`git pull` atau pindah branch saat VM Control tertutup:** file yang dihapus Git harus hilang juga dari VM, sedangkan folder dependensi di VM tidak boleh ikut terhapus. Tes di Task 5.
4. **File terkunci saat disalin:** perintah harus batal dan menyebut filenya, bukan memakai kode lama. Tes di Task 5.
5. **Terminal ditutup di tengah build:** proses di VM harus ikut berhenti. Tes di Task 9.

## Batas tahap 1

Hal berikut memang belum ada setelah tahap 1, dan harus terlihat jelas bagi pengguna. Semuanya sudah dibuat di tahap 2 dan 3; yang dari tahap 3 menyala hanya untuk proyek dengan sinkronisasi dua arah:

| Belum ada | Perilaku sementara | Tahap |
| --- | --- | --- |
| Port otomatis | Isi port di jendela Ubah proyek | 2 |
| File buatan container muncul di Windows | File tetap di VM | 3 |
| `docker cp` dari container ke Windows, `save -o`, `export -o`, `load -i` | Ditolak dengan pesan jelas | 3 |
| Folder proyek bisa ditulis container non-root | Tergantung image | 3 |

## Struktur file

| File | Tanggung jawab |
| --- | --- |
| `src/Services/CliProtocol.cs` (baru) | Bentuk pesan dan nama pipe. Dipakai kedua program |
| `src/Services/ProjectFinder.cs` (baru) | Menentukan akar proyek dan path VM |
| `src/Services/DockerCommandLine.cs` (baru) | Memahami argumen Docker dan menerjemahkan path |
| `src/Services/ComposeEnvironment.cs` (baru) | Memilih variabel lingkungan yang dikirim |
| `src/Services/GitIgnore.cs` (baru) | Folder mana yang tidak disalin |
| `src/Services/SyncRecord.cs` (baru) | Catatan file yang terakhir dikirim, untuk mengetahui file yang dihapus |
| `src/Services/CliInstaller.cs` (baru) | Menaruh `docker.exe` dan mengatur PATH pengguna |
| `src/ViewModels/CliHost.cs` (baru) | Melayani satu perintah dari awal sampai akhir |
| `cli/DockerCli.csproj`, `cli/Program.cs`, `cli/SshProcess.cs` (baru) | Program `docker.exe` |
| `tests/CliTests.cs` (baru) | Semua tes rencana ini |

---

# Tahap 0: uji coba

Kode uji coba dibuat di folder sementara di luar repo dan dibuang setelahnya. Yang disimpan hanya hasilnya, di `docs/hasil-tahap-0.md`.

**Yang menahan tahap 1 hanya Task 0A.** Task 0B sampai 0D bisa dikerjakan kapan saja. Task 0D menunggu laptop baru datang, bukan menunggu izin.

### Task 0A: Terminal dan waktu

**Files:**
- Create: `docs/hasil-tahap-0.md`

- [x] **Step 1: Siapkan perintah SSH** di Windows Terminal, dengan VM menyala:

```powershell
$q = "$env:LOCALAPPDATA\qemu-ubuntu\vm\id_ed25519"
$s = @('-i', $q, '-p', '2222', '-o', 'UserKnownHostsFile=~/AppData/Local/VMControl/known_hosts', '-o', 'IdentitiesOnly=yes', 'dev@127.0.0.1')
```

- [x] **Step 2: Uji satu per satu** di Windows Terminal, terminal VS Code, dan Git Bash (di Git Bash, buka `powershell.exe` dulu supaya `ssh` yang dipakai tetap milik Windows). Catat lulus atau gagal:

| Perintah | Lulus jika |
| --- | --- |
| `ssh -t @s "docker run --rm -it alpine sh"` | Panah, Tab, dan Ctrl+C bekerja di dalam shell; `exit 7` membuat `$LASTEXITCODE` menjadi 7 |
| `ssh -t @s "docker run --rm alpine ping 127.0.0.1"`, lalu Ctrl+C | Kembali ke prompt dan `docker ps` tidak lagi menampilkan container itu |
| `ssh -t @s "docker compose version"` | Tampilan terminal normal sesudahnya |
| `"halo" \| ssh -T @s "docker run --rm -i alpine cat"` | Mencetak `halo` |
| Ubah ukuran jendela saat `docker run --rm -it alpine sh`, lalu `stty size` | Ukurannya ikut berubah |

- [x] **Step 3: Ukur waktu** tiga kali dan catat nilai tengahnya: VM dari mati sampai SSH siap, `ssh @s true`, serta salinan pertama proyek nyata terbesar.
- [x] **Step 4: Ukur jumlah CPU.** Dengan VM dimatikan rapi lalu dinyalakan ulang memakai 2, 4, dan 8 CPU lewat Setelan, ukur `docker compose build --no-cache` pada satu proyek nyata. Nyalakan VM lima kali di tiap pilihan dan catat jika ada kernel panic. Kembalikan setelan semula sesudahnya. Hasilnya menentukan bawaan tahap 4.
- [x] **Step 5: Ambil keputusan.** Jika semua baris Step 2 lulus, lanjut ke tahap 1. Jika input atau ukuran jendela gagal, rancang ulang Task 8 dengan pseudo-terminal Windows (ConPTY) sebelum memulai tahap 1.

### Task 0B: Hak akses file

- [x] **Step 1:** Di folder uji `/home/dev/vmc-hak`, jalankan container sebagai root dan sebagai `--user 1234`, dengan folder itu dipasang ke `/app`. Masing-masing membuat, mengubah, dan menghapus file.
- [x] **Step 2:** Ulangi setelah `chmod -R a+rwX` dan setelah default ACL `setfacl -R -d -m o::rwX`. Lalu timpa file milik root memakai `tar` sebagai `dev`, dan ulangi dengan `sudo -n`.
- [x] **Step 3:** Catat kombinasi paling sederhana yang membuat semua operasi berhasil. Hasilnya dipakai di tahap 3.
- [x] **Step 4:** Hapus `/home/dev/vmc-hak`.

### Task 0C: Kunci SSH saat booting pertama

Pakai disk **baru** di folder sementara dan port 2299. Jangan pernah memakai `ubuntu.qcow2` yang ada.

- [x] **Step 1:** Minta persetujuan pengguna untuk mengunduh image cloud resmi Ubuntu, dengan menyebut alamat dan ukurannya. Periksa SHA256 dari halaman resminya.
- [x] **Step 2:** Coba cara pertama: ISO berlabel `CIDATA` berisi `user-data` dan `meta-data`, dibuat dengan `CDBuilder` dari paket `LTRData.DiscUtils.Iso9660` 1.0.93, lalu dipasang sebagai CD-ROM QEMU.
- [x] **Step 3:** Jika gagal, coba cara kedua: server HTTP lokal ditambah `-smbios type=1,serial=ds=nocloud;s=http://10.0.2.2:PORT/`.
- [x] **Step 4:** Lulus jika login dengan kunci baru berhasil tanpa password dan tetap berhasil setelah VM dinyalakan ulang. Catat cara yang dipilih, lalu hapus folder sementara.

### Task 0D: Laptop kantor pertama

Spesifikasinya sama dengan laptop saat ini, jadi yang diuji adalah izin menjalankan program hasil unduhan.

- [ ] **Step 1:** Unduh zip berisi `VMControl.exe`, folder `qemu`, dan sebuah `docker.exe` percobaan lewat browser, bukan dari USB. Ekstrak ke `%LOCALAPPDATA%`, lalu jalankan masing-masing. Zip tidak boleh berisi disk VM atau kunci SSH.
- [ ] **Step 2:** Pastikan `C:\Windows\System32\OpenSSH\ssh.exe` ada, dan catat RAM, ruang disk, serta jumlah CPU.
- [ ] **Step 3:** Jika ada yang diblokir, catat pesan persisnya dan berhenti. Rancangan harus ditinjau ulang bersama.

---

# Tahap 1: perintah `docker`

**Prasyarat:** perubahan uji tampilan yang belum di-commit (`tests/Tests.cs`, `tests/UiTests.cs`, `tests/UiActionTests.cs`) diselesaikan dan disimpan dulu, karena rencana ini juga mengubah `tests/Tests.cs`. Setelah itu buat branch `tahap-1-perintah-docker`. Semua commit di bawah bersifat lokal; tidak ada push. Nomor baris mengacu ke commit `37e07b0`.

Setiap tes unit dijalankan dengan `.\build.ps1 -Test`. Lulus berarti baris terakhir `SEMUA LULUS`.

### Task 1: Container dari subfolder dikenali

**Files:**
- Modify: `src/Models/Config.cs`, `src/Services/StatusService.cs:89-98`, `src/ViewModels/AppState.cs:209`, `src/ViewModels/ProjectsViewModel.cs:66`
- Create: `tests/CliTests.cs`
- Modify: `tests/Tests.cs` (`Main` memanggil `await Cli();` setelah `ViewModels()`)

**Interfaces:**
- Produces: `bool ProjectConfig.Owns(string workingDir)`

- [x] **Step 1: Tulis tes yang gagal** di `static async Task Cli()`:

```csharp
var toko = new ProjectConfig { VmDir = "/home/dev/toko" };
Ok(toko.Owns("/home/dev/toko") && toko.Owns("/home/dev/toko/docker"), "container dari subfolder milik proyek");
Ok(!toko.Owns("/home/dev/toko-2") && !toko.Owns("") && !toko.Owns(null), "folder bernama mirip bukan milik proyek");
```

- [x] **Step 2:** Jalankan `.\build.ps1 -Test`. Harus gagal dibangun karena `Owns` belum ada.
- [x] **Step 3:** Buat `Owns`, lalu ganti kelima perbandingan `VmDir` dengan `WorkingDir` memakai method itu.
- [x] **Step 4:** Jalankan `.\build.ps1 -Test`. Harus `SEMUA LULUS`.
- [x] **Step 5:** Commit: `Kenali container yang dijalankan dari subfolder`

### Task 2: Mengenali proyek dari folder

**Files:**
- Create: `src/Services/ProjectFinder.cs`
- Test: `tests/CliTests.cs`

**Interfaces:**
- Produces:

```csharp
public record ProjectMatch(ProjectConfig Project, bool IsNew, string VmPath);
public static class ProjectFinder
{
    // Melempar InvalidOperationException dengan pesan untuk pengguna.
    public static ProjectMatch Find(AppConfig config, string cwd);
    // Path Windows absolut di dalam proyek -> path VM. null jika di luar proyek.
    public static string ToVm(ProjectConfig p, string windowsPath);
}
```

- [x] **Step 1: Tulis tes yang gagal** dengan folder sementara `root` berisi `Toko Baru\.git`, `Toko Baru\api\src`, `lepas\compose.yaml`, dan `kosong`:

```csharp
var cfg = new AppConfig();
var m = ProjectFinder.Find(cfg, Path.Combine(root, "TOKO BARU", "API", "SRC"));
Ok(m.IsNew && m.Project.Name == "Toko Baru" && m.Project.VmDir == "/home/dev/toko-baru" && m.VmPath == "/home/dev/toko-baru/api/src", "akar dari .git, huruf sesuai disk");
Ok(m.Project.Url == "" && m.Project.Ports == "" && m.Project.AutoSync, "proyek baru tanpa setelan khusus");
cfg.Projects.Add(m.Project);
Ok(!ProjectFinder.Find(cfg, Path.Combine(root, "Toko Baru")).IsNew, "proyek terdaftar didahulukan");
Ok(ProjectFinder.Find(cfg, Path.Combine(root, "lepas")).Project.Name == "lepas", "akar dari file compose");
Ok(Throws(() => ProjectFinder.Find(cfg, Path.Combine(root, "kosong"))), "folder tanpa penanda ditolak");
Ok(Throws(() => ProjectFinder.Find(cfg, @"C:\")) && Throws(() => ProjectFinder.Find(cfg, @"\\server\bagi"))
    && Throws(() => ProjectFinder.Find(cfg, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile))), "folder terlalu luas ditolak");
Ok(ProjectFinder.ToVm(m.Project, Path.Combine(root, "lepas")) == null, "path di luar proyek tidak diterjemahkan");
```

Tambahkan satu tes: proyek kedua bernama `toko-baru` di folder lain mendapat nama `toko-baru-2` dan `VmDir` `/home/dev/toko-baru-2`.

- [x] **Step 2:** Jalankan tes. Harus gagal dibangun.
- [x] **Step 3: Implementasikan** dengan aturan berikut:
  - Urutan akar: proyek terdaftar terdalam yang memuat folder; induk terdekat dengan `.git` (folder atau file); induk terdekat dengan `compose.yaml`, `compose.yml`, `docker-compose.yaml`, `docker-compose.yml`, atau `Dockerfile`.
  - Tolak sebagai akar: akar drive, UNC, profil pengguna, Desktop, Documents, Downloads, folder Windows, dan Program Files.
  - Ambil huruf asli tiap bagian path dari isi folder induknya, bukan dari teks yang diketik pengguna.
  - Nama VM memakai aturan yang sudah ada di `ProjectEditViewModel.Browse`; pindahkan ke method bersama. Jika hasilnya kosong, pakai `proyek`.
- [x] **Step 4:** Jalankan tes. Harus `SEMUA LULUS`.
- [x] **Step 5:** Commit: `Kenali proyek dari folder terminal`

### Task 3: Memahami argumen Docker

**Files:**
- Create: `src/Services/DockerCommandLine.cs`
- Test: `tests/CliTests.cs`

**Interfaces:**
- Produces:

```csharp
public class DockerCommandLine
{
    public bool NeedsProject;        // perlu proyek dan sinkronisasi
    public bool ChangesContainers;   // up, down, stop, start, restart, rm, kill, run
    public List<string> ComposeFiles; // nilai -f milik compose, sebelum diterjemahkan
    public List<string> EnvNames;    // nama dari -e NAMA tanpa nilai
    public static DockerCommandLine Parse(IReadOnlyList<string> args);
    // toVm menerima path seperti yang diketik dan mengembalikan path VM, atau melempar pesan untuk pengguna.
    public List<string> Translate(Func<string, string> toVm);
}
```

- [x] **Step 1: Tulis tes yang gagal.** Pembantu `T(...)` menggabungkan hasil `Translate` dengan spasi. `toVm` uji mengubah `C:\kerja\toko` menjadi `/home/dev/toko`, mengganti `\` dengan `/` pada path relatif, dan melempar kesalahan untuk drive lain.

| Masukan | Hasil | Perlu proyek |
| --- | --- | --- |
| `ps -a` | sama | tidak |
| `compose version`, `compose ls` | sama | tidak |
| `compose up -d` | sama | ya |
| `compose -f docker\dev.yml up` | `compose -f docker/dev.yml up` | ya |
| `compose --file=docker\dev.yml up` | `compose --file=docker/dev.yml up` | ya |
| `compose exec app php -v C:\x` | sama | ya |
| `compose run -v .\data:/d app sh` | `compose run -v ./data:/d app sh` | ya |
| `build -f docker\Dockerfile .` | `build -f docker/Dockerfile .` | ya |
| `run hello-world` | sama | tidak |
| `run --rm -v C:\kerja\toko:/app -w /app node:22 node -v` | `run --rm -v /home/dev/toko:/app -w /app node:22 node -v` | ya |
| `run -v data:/d x`, `run -v /var/run/docker.sock:/s x` | sama | tidak |
| `run --mount type=bind,source=C:\kerja\toko,target=/app x` | `source=/home/dev/toko` | ya |
| `cp .\a.txt app:/tmp/` | `cp ./a.txt app:/tmp/` | ya |

```csharp
Ok(Throws(() => T("run", "-v", @"D:\lain:/app", "x")), "volume di luar proyek ditolak");
Ok(Throws(() => T("cp", "app:/tmp/a", ".")) && Throws(() => T("save", "-o", "a.tar", "x")) && Throws(() => T("load", "-i", "a.tar")), "keluaran ke Windows ditolak, bukan hilang di VM");
Ok(DockerCommandLine.Parse(new[] { "compose", "down" }).ChangesContainers && !DockerCommandLine.Parse(new[] { "compose", "logs", "-f" }).ChangesContainers, "perintah yang mengubah container");
Ok(DockerCommandLine.Parse(new[] { "run", "-e", "TOKEN", "-e", "A=1", "x" }).EnvNames.Single() == "TOKEN", "variabel tanpa nilai");
```

- [x] **Step 2:** Jalankan tes. Harus gagal dibangun.
- [x] **Step 3: Implementasikan** dengan aturan berikut:
  - Untuk `run`, opsi berhenti dibaca pada argumen posisi pertama, yaitu nama image. Opsi tanpa nilai: `-d -i -t -P -q --detach --interactive --tty --rm --init --privileged --publish-all --quiet --read-only --no-healthcheck --oom-kill-disable --sig-proxy`, termasuk gabungan seperti `-dit`. Opsi lain tanpa `=` mengambil argumen berikutnya.
  - Untuk `compose`, opsi sebelum subperintah yang bernilai: `-f --file -p --project-name --profile --env-file --project-directory --ansi --progress --parallel`. Yang diterjemahkan: `-f --file --env-file --project-directory`.
  - Setelah subperintah compose, hanya `run` (opsi volume sebelum nama layanan) dan `cp` yang diterjemahkan.
  - `-f -` dan alamat `https://` atau `git@` tidak diubah.
  - `-H`, `--host`, dan `--context` ditolak, karena tujuannya selalu VM.
  - Pesan penolakan menyebut path atau opsi yang bermasalah dan gantinya.
- [x] **Step 4:** Jalankan tes. Harus `SEMUA LULUS`.
- [x] **Step 5:** Commit: `Terjemahkan argumen docker dari Windows ke VM`

### Task 4: Variabel lingkungan

**Files:**
- Create: `src/Services/ComposeEnvironment.cs`
- Test: `tests/CliTests.cs`

**Interfaces:**
- Produces: `static Dictionary<string, string> ComposeEnvironment.Select(IEnumerable<string> composeTexts, IEnumerable<string> names, IReadOnlyDictionary<string, string> windowsEnv)`

- [x] **Step 1: Tulis tes yang gagal:**

```csharp
var env = new Dictionary<string, string> { ["tag"] = "v2", ["API_KEY"] = "x y'z", ["COMPOSE_PROFILES"] = "dev", ["PATH"] = @"C:\x", ["LAIN"] = "1", ["TOKEN"] = "t" };
var e1 = ComposeEnvironment.Select(new[] { "image: a:${TAG:-v1}\nenvironment:\n  - API_KEY\n  - P=$PATH\n" }, new[] { "TOKEN" }, env);
Ok(e1["TAG"] == "v2" && e1["API_KEY"] == "x y'z" && e1["COMPOSE_PROFILES"] == "dev" && e1["TOKEN"] == "t", "variabel yang dirujuk ikut dikirim");
Ok(!e1.ContainsKey("LAIN") && !e1.ContainsKey("PATH"), "variabel lain dan PATH tidak dikirim");
```

- [x] **Step 2:** Jalankan tes. Harus gagal dibangun.
- [x] **Step 3: Implementasikan.** Rujukan yang dikenali: `$NAMA`, `${NAMA...}`, dan butir daftar yang hanya berisi nama. Pencarian di Windows mengabaikan huruf besar-kecil, tetapi nama yang dikirim mengikuti file compose. Tidak pernah dikirim: `PATH`, `HOME`, `SHELL`, `USER`, `PWD`, `DOCKER_HOST`, `DOCKER_CONTEXT`. Jika `COMPOSE_FILE` memuat `;`, tambahkan `COMPOSE_PATH_SEPARATOR=;`.
- [x] **Step 4:** Jalankan tes. Harus `SEMUA LULUS`.
- [x] **Step 5:** Commit: `Kirim variabel lingkungan yang dirujuk compose`

### Task 5: Aturan salin dan sinkronisasi yang bisa dipercaya

**Files:**
- Create: `src/Services/GitIgnore.cs`, `src/Services/SyncRecord.cs`
- Modify: `src/Models/Config.cs`, `src/Services/ProjectSync.cs`, `src/Services/SyncService.cs`, `src/Services/TarWriter.cs`, `src/ViewModels/ProjectEditViewModel.cs`, `src/Views/ProjectWindow.xaml`
- Test: `tests/CliTests.cs`, `tests/Tests.cs` (bagian `sync`)

**Interfaces:**
- Consumes: `ProjectFinder.Find` (Task 2)
- Produces:

```csharp
public class GitIgnore
{
    public static GitIgnore Load(string root);              // membaca .gitignore di akar dan subfolder
    public bool SkipsFolder(string relativeFolder);         // pemisah "/"
    public IReadOnlyList<string> LiteralFolders { get; }    // format sama dengan Exclude, untuk dilewati oleh find di VM
}
// ProjectConfig: public bool UseGitIgnore { get; set; }    bawaan false, supaya proyek lama tidak berubah
public class SyncRecord                                       // satu file JSON per proyek di DataDir\sync
{
    public static SyncRecord Load(string path);             // kosong jika belum ada atau rusak
    public void Save();
    public Dictionary<string, FileEntry> Files { get; }     // ukuran dan waktu saat terakhir dikirim
    // File yang tercatat, sudah tidak ada di Windows, dan belum berubah di VM. Yang berubah di VM masuk "kept".
    public List<string> Deleted(Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, Func<string, bool> skipped, out List<string> kept);
}
// ProjectSync:   public static string GitLock(string root)  path index.lock jika ada, selain itu null
// SyncResult:    public List<string> Missed, Kept, CrlfScripts
// ProjectSync:   public Task<SyncResult> Flush()           kirim antrean tanpa jeda 600 ms, lalu Full(false)
// ProjectSync:   public (int Files, long Bytes) Measure()  ukuran salinan pertama
// SyncService:   Flush(ProjectConfig) dan Measure(ProjectConfig)
```

- [x] **Step 1: Tulis tes unit yang gagal** dengan `.gitignore` berisi `node_modules/`, `/dist`, `.env`, `build*/`, `!buildkit/`, dan `api/.gitignore` berisi `tmp/`:

```csharp
var g = GitIgnore.Load(root);
Ok(g.SkipsFolder("node_modules") && g.SkipsFolder("web/node_modules") && g.SkipsFolder("dist") && !g.SkipsFolder("web/dist"), "folder .gitignore dilewati");
Ok(g.SkipsFolder("build-x") && !g.SkipsFolder("buildkit") && g.SkipsFolder("api/tmp") && !g.SkipsFolder("tmp"), "pola, pengecualian, dan .gitignore subfolder");
Ok(!g.SkipsFolder("vendor"), "vendor disalin jika tidak diabaikan repo");
```

Tambahkan tes: tanpa `.gitignore`, hanya `node_modules`, `.venv`, dan `__pycache__` yang dilewati. Proyek baru dari `ProjectFinder` memiliki `UseGitIgnore == true`, `Exclude == ".git"`, dan `FirstCopyOnly == ""`.

Tambahkan tes `SyncRecord` dengan catatan berisi `a`, `b`, `c`, dan `vendor/x`, semuanya sudah tidak ada di Windows:

```csharp
// di VM: a sama dengan catatan, b sudah diubah, c tidak ada, vendor/x sama
var gone = rec.Deleted(new Dictionary<string, FileEntry>(), remote, f => f.StartsWith("vendor/"), out List<string> kept);
Ok(string.Join(",", gone) == "a" && string.Join(",", kept) == "b", "hanya file yang dihapus di Windows dan utuh di VM yang dihapus");
Ok(new SyncRecord().Deleted(new Dictionary<string, FileEntry>(), remote, f => false, out kept).Count == 0, "tanpa catatan tidak ada penghapusan");
```

Tambahkan tes `GitLock` untuk `.git` berupa folder dan berupa file (`gitdir: ...`, dipakai worktree).

- [x] **Step 2: Tulis tes VM yang gagal** di bagian `sync` pada `tests/Tests.cs`:
  - File yang dihapus di Windows **setelah `ProjectSync` ditutup** hilang dari VM pada `Flush()` milik `ProjectSync` baru.
  - `vendor` yang baru dimasukkan ke `.gitignore` setelah pernah tersalin tetap ada di VM.
  - Skrip `mulai.sh` berakhiran CRLF muncul di `CrlfScripts` dan tetap terkirim apa adanya.
  - Dengan `UseGitIgnore`, file `.env` yang diabaikan **tetap** terkirim, sedangkan `node_modules` tidak.
  - File yang dibuka dengan `FileShare.None` membuat `Flush()` mengembalikan namanya di `Missed`.
  - File yang dihapus tepat sebelum `Flush()` hilang dari VM setelah `Flush()` selesai.
- [x] **Step 3:** Jalankan `.\build.ps1 -Test`. Harus gagal dibangun.
- [x] **Step 4: Implementasikan.** Pola dibaca dengan paket `Ignore`, satu objek untuk tiap file `.gitignore`; `GitIgnore` menggabungkan hasilnya dari akar ke subfolder. `.gitignore` hanya berlaku untuk folder; file yang cocok tetap disalin. Catatan disimpan setelah setiap pengiriman yang berhasil. Penghapusan dari catatan dijalankan di `Full`, hanya untuk proyek dengan `UseGitIgnore`, dan setelah memastikan ulang filenya memang tidak ada di Windows. Jika folder VM belum ada, catatan lama dikosongkan. `Flush` dan `Pump` menunda pekerjaan selama `GitLock` tidak null; `Flush` menunggu paling lama 60 detik, lalu gagal dengan pesan yang menyebut file kuncinya. Skrip CRLF dikenali `TarWriter` dari baris pertama `#!` yang berakhiran `\r\n`. Pada jendela Ubah proyek, tambahkan kotak centang **Lewati folder yang ada di .gitignore**.
- [x] **Step 5:** Jalankan `.\build.ps1 -Test`, lalu `.\build.ps1 -TestVm` dengan VM menyala. Keduanya harus `SEMUA LULUS`.
- [x] **Step 6:** Commit: `Pilih folder yang disalin dari .gitignore`

### Task 6: Protokol dan pelayan perintah

**Files:**
- Create: `src/Services/CliProtocol.cs`, `src/ViewModels/CliHost.cs`
- Modify: `src/Services/SshClient.cs`, `src/ViewModels/AppState.cs`, `src/ViewModels/MainViewModel.cs`, `src/Program.cs`
- Test: `tests/CliTests.cs`

**Interfaces:**
- Consumes: semua hasil Task 2 sampai 5
- Produces:

```csharp
// Satu pesan = satu baris JSON (UTF-8), diserialisasi lewat JsonSerializerContext.
// docker.exe -> aplikasi: "request" (Version=1, Args, Cwd, Env, Tty, CanAsk), "answer" (Yes), "exit" (Code)
// aplikasi -> docker.exe: "info" (Text), "ask" (Text), "run" (Exe, Arguments), "done" (Code), "fail" (Text)
public class CliMessage { public string Type; public int Version; public string[] Args; public string Cwd;
    public Dictionary<string, string> Env; public bool Tty, CanAsk, Yes; public int Code; public string Text, Exe, Arguments; }
public static class CliProtocol
{
    public static string InstanceId(string configPath);  // dipindah dari Program.Main; juga menjadi nama pipe
    public static Task Write(Stream s, CliMessage m, CancellationToken ct);
    public static Task<CliMessage> Read(StreamReader r, CancellationToken ct); // null jika terputus
}
// SshClient:
public static string TerminalCommand(string script);            // seperti RemoteCommand, tanpa setsid
// AppState:
public enum PowerPhase { None, Starting, Stopping }
public PowerPhase Power { get; set; }
public int ActiveCommands { get; }                              // perintah terminal yang sedang berjalan
public Task EnsureVm(Action<string> info, CancellationToken ct);
// CliHost:
public CliHost(AppState app, string pipeName);
public void Start();                                            // dipanggil dari MainViewModel.Begin
public static string Script(string vmPath, IEnumerable<string> args, IReadOnlyDictionary<string, string> env, string id);
```

- [x] **Step 1: Tulis tes yang gagal:**

```csharp
Ok(CliHost.Script("/home/dev/a b", new[] { "compose", "up", "it's" }, new Dictionary<string, string> { ["TAG"] = "v 2" }, "x1").EndsWith(
    "mkdir -p '/home/dev/a b' && cd '/home/dev/a b' && exec env 'TAG=v 2' docker 'compose' 'up' 'it'\\''s'"), "skrip VM dikutip aman");
Ok(!SshClient.TerminalCommand("x").Contains("setsid"), "perintah terminal tetap terhubung ke Ctrl+C");
```

Dengan pipe sungguhan dan `AppState` uji tanpa VM (`SshPort = 1`), pastikan:

| Skenario | Hasil yang diperiksa |
| --- | --- |
| `Version = 99` | `fail`, teksnya meminta membuka ulang VM Control |
| `compose up` dari folder tanpa penanda | `fail`, menyebut folder itu |
| `run -v D:\lain:/x y` | `fail`, menyebut `D:\lain` |
| `Power = Stopping` | `fail`, "VM sedang dimatikan" |
| Klien memutus koneksi | `ActiveCommands` kembali 0, dan klien berikutnya tetap dilayani |
| Dua klien bersamaan | Keduanya mendapat jawaban |
| `ActiveCommands` berisi `compose down`, lalu container hilang pada pengecekan berkala | `FakeDialogs.Notified` kosong |

- [x] **Step 2:** Jalankan tes. Harus gagal dibangun.
- [x] **Step 3: Implementasikan protokol dan `EnsureVm`.**
  - VM mati: jalankan `App.Run` yang memanggil `Qemu.Start`, tanpa menyalakan proyek `AutoStart`.
  - VM sedang dinyalakan: tunggu pekerjaan itu selesai.
  - Setelahnya, jika `Status.SshOk` masih salah, lempar isi `StatusDetail`.
  - `MainViewModel` mengisi `Power` pada Start, Stop, dan Restart. `SettingsViewModel` mengisi `Stopping` selama operasi snapshot.
- [x] **Step 4: Implementasikan urutan `CliHost`** untuk tiap permintaan:
  1. `Parse`, lalu `Find` jika `NeedsProject`. Perintah lain memakai `/home/<user>`.
  2. `Translate` dan `Select` **sebelum** VM dinyalakan, supaya kesalahan ketik langsung terlihat.
  3. `EnsureVm`.
  4. Proyek baru: jalankan `Measure`. Minta konfirmasi jika melewati 1 GB atau 50.000 file; jika `CanAsk` salah, kirim `fail`. Simpan ke `config.json`, lalu sebutkan folder yang dilewati karena `.gitignore`.
  5. `Flush`. Jika `Missed` tidak kosong, kirim `fail` dengan nama filenya. Jika ada `Conflicts`, `Kept`, atau `CrlfScripts`, kirim `info` berisi paling banyak lima nama untuk masing-masing. Untuk `CrlfScripts`, sebutkan aturan `.gitattributes`. Jika `AutoSync` mati, lewati dan kirim `info`.
  6. Kirim `run`. Dengan `Tty`, pakai `-t` dan `TerminalCommand`; selain itu pakai `-T` dan `RemoteCommand`.
  7. Terima `exit`, jalankan `Refresh(false)`, lalu kirim `done`.
- [x] **Step 5: Implementasikan dua pengaman koneksi.**
  - Awal skrip menulis PID ke `/tmp/vmcontrol-<id>.pid`. Jika pipe terputus sebelum `exit`, kirim `kill -INT` ke grup proses itu, lalu `-TERM` setelah 15 detik. File PID dihapus di akhir.
  - Jika `exit` berisi 255 dan file PID **tidak ada**, perintah belum pernah berjalan. Kirim `run` lagi, paling banyak tiga kali.
- [x] **Step 6:** Ubah `Program.Main`: aplikasi kedua yang dibuka dengan `--tray` langsung keluar tanpa menampilkan jendela. Tambahkan jumlah `ActiveCommands` pada pertanyaan Stop, Restart, dan Keluar jika lebih dari 0.
- [x] **Step 7:** Jalankan tes. Harus `SEMUA LULUS`.
- [x] **Step 8:** Commit: `Layani perintah docker lewat named pipe`

### Task 7: Memasang `docker.exe` ke PATH pengguna

**Files:**
- Create: `src/Services/CliInstaller.cs`
- Modify: `src/ViewModels/SettingsViewModel.cs`, `src/Views/SettingsPage.xaml`, `src/ViewModels/MainViewModel.cs`
- Test: `tests/CliTests.cs`

**Interfaces:**
- Produces:

```csharp
public class CliInstaller
{
    public CliInstaller(string binDir, RegistryKey environmentKey, Func<Stream> openExe);
    public bool Enabled { get; set; }             // memasang atau melepas dari PATH pengguna
    public void Update();                         // memperbarui docker.exe dan app.path jika Enabled
    public static string OtherDocker(string machinePath, string userPath, string binDir); // null jika tidak ada
}
```

- [x] **Step 1: Tulis tes yang gagal** memakai kunci registry sementara `HKCU\Software\VMControlTes-<guid>`:
  - PATH berisi `%USERPROFILE%\x` bertipe `REG_EXPAND_SZ` tetap sama persis dan tetap bertipe itu setelah pasang lalu lepas.
  - Memasang dua kali tidak menggandakan isi PATH.
  - PATH yang belum ada berhasil dibuat.
  - `Update()` berhasil saat `docker.exe` lama sedang berjalan.
  - `OtherDocker` menemukan `docker.exe` di PATH sistem.
- [x] **Step 2:** Jalankan tes. Harus gagal dibangun.
- [x] **Step 3: Implementasikan.** Tulis PATH langsung ke registry lalu kirim `WM_SETTINGCHANGE` lewat CsWin32; jangan memakai `Environment.SetEnvironmentVariable` karena bisa mengubah tipe nilainya. `docker.exe` yang sedang dipakai diganti namanya menjadi `docker.old.exe`, dan dihapus pada pembaruan berikutnya. `app.path` di folder yang sama berisi lokasi `VMControl.exe`.
- [x] **Step 4:** Tambahkan kotak centang di Setelan: **Aktifkan perintah docker di terminal Windows**. Bawaannya mati pada tahap ini. Setelah disimpan, tampilkan "Buka terminal baru supaya perintah docker dikenali." Jika `OtherDocker` tidak null, tampilkan lokasinya sebagai peringatan.
- [x] **Step 5:** Jalankan tes. Harus `SEMUA LULUS`.
- [x] **Step 6:** Commit: `Pasang perintah docker ke PATH pengguna`

### Task 8: Program `docker.exe`

**Files:**
- Create: `cli/DockerCli.csproj`, `cli/Program.cs`, `cli/SshProcess.cs`
- Modify: `VmControl.slnx`, `src/VmControl.csproj`, `build.ps1`
- Test: `tests/CliTests.cs`

**Interfaces:**
- Consumes: `CliProtocol` (Task 6), `app.path` (Task 7)
- Produces: `docker.exe`; `static int SshProcess.Run(string exe, string arguments)`

- [x] **Step 1: Siapkan proyek.** `AssemblyName` `docker`, `OutputType` `Exe`, satu file, self-contained, dipangkas (`PublishTrimmed`), dan menautkan `..\src\Services\CliProtocol.cs`. `build.ps1` membangunnya lebih dulu ke `artifacts\cli`, lalu `VmControl.csproj` menyertakannya sebagai `EmbeddedResource` bernama `docker.exe` jika filenya ada. `build.ps1 -Test` juga membangunnya.
- [x] **Step 2: Tulis tes yang gagal.** Tes menjalankan `docker.exe` sungguhan dengan `VMCONTROL_CONFIG` mengarah ke folder uji, dan pelayan pipe palsu yang membalas `run` dengan `cmd.exe`:

| Pelayan membalas | Yang diperiksa |
| --- | --- |
| `info` lalu `run` `/c echo halo& exit 7` | stdout tepat `halo`, stderr memuat `[VM Control] `, kode keluar 7 |
| `run` `/c findstr x` dengan stdin `x1` | stdout `x1` |
| `fail` "pesan" | stderr memuat pesan, stdout kosong, kode keluar 1 |
| Pipe terputus sebelum `run` | Kode keluar 1 dan pesan untuk membuka VM Control |
| Proses `docker.exe` dimatikan saat `run` | Proses anaknya ikut mati |

- [x] **Step 3:** Jalankan `.\build.ps1 -Test`. Harus gagal.
- [x] **Step 4: Implementasikan.**
  - `Tty` benar hanya jika stdin **dan** stdout tidak dialihkan. `CanAsk` benar jika stdin dan stderr tidak dialihkan.
  - Jika pipe tidak ada, jalankan aplikasi dari `app.path` dengan `--tray` (`UseShellExecute = true`) dan tunggu sampai 30 detik.
  - `ssh.exe` mewarisi stdin, stdout, dan stderr, serta dimasukkan ke Job Object `KILL_ON_JOB_CLOSE` lewat CsWin32.
  - Ctrl+C tidak menghentikan `docker.exe` sendiri selama `ssh.exe` masih berjalan; tunggu kode keluarnya.
- [x] **Step 5:** Jalankan `.\build.ps1 -Test`, lalu `.\build.ps1`. Tes harus `SEMUA LULUS` dan `dist\VMControl.exe` terbentuk.
- [x] **Step 6:** Commit: `Tambah program docker.exe untuk terminal Windows`

### Task 9: Uji menyeluruh dan dokumentasi

**Files:**
- Modify: `tests/Tests.cs` (bagian baru `cli` di `Live`), `build.ps1` (tambahkan `'cli'` ke daftar `-TestVm`), `README.md`

**Interfaces:**
- Consumes: semua task sebelumnya

- [x] **Step 1: Tulis tes VM `cli`** yang memakai `docker.exe` sungguhan, konfigurasi sementara, dan proyek uji berisi `.git` serta `compose.yml` dengan image yang sudah ada di VM:
  - `docker compose up -d` dari subfolder menghasilkan kode 0, proyek terdaftar otomatis, dan container dikenali sebagai miliknya.
  - Mengubah file lalu `docker compose exec -T uji cat` langsung menampilkan isi baru.
  - `docker compose exec -T uji sh -c "exit 7"` menghasilkan kode 7.
  - Dua perintah bersamaan pada dua proyek sama-sama berhasil.
  - Menghapus satu file saat VM Control tertutup, lalu menjalankan `docker compose exec -T uji ls`, tidak lagi menampilkan file itu.
  - Mematikan `docker.exe` saat `docker compose build` yang lama menghentikan prosesnya di VM dalam 30 detik.
  - Setelah selesai: container, folder VM, dan file PID uji dibersihkan.
- [x] **Step 2:** Jalankan `.\build.ps1 -TestVm` dengan VM menyala. Harus `SEMUA LULUS`. Perbaiki penyebabnya jika gagal; jangan melonggarkan tes.
- [x] **Step 3: Uji manual** di Windows Terminal, terminal VS Code, dan Git Bash, dimulai dari VM mati:
  - `docker compose up -d` pada proyek nyata.
  - `git switch` ke branch lain lalu kembali: isi folder di VM mengikuti, dan aplikasi tetap berjalan.
  - `docker compose exec <layanan> sh`: panah, Tab, dan Ctrl+C.
  - `docker compose up` tanpa `-d`, lalu Ctrl+C menghentikan container dengan rapi.
  - `docker compose down` tidak memunculkan notifikasi container berhenti.
- [x] **Step 4: Perbarui README:** cara mengaktifkan perintah `docker`, contoh harian, dan tabel "Batas tahap 1" di atas.
- [x] **Step 5:** Commit: `Uji dan dokumentasikan perintah docker di Windows`

## Selesai jika

Dari terminal IDE di PC sekarang, `docker compose up -d` pada proyek yang belum pernah didaftarkan berhasil dari keadaan VM mati. Perintah yang gagal mengembalikan kode keluar yang benar, dan tidak ada perintah yang berjalan dengan kode lama tanpa pemberitahuan.
