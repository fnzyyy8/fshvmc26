# Tampilan baru dan dua bahasa: Rencana Kerja

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** VM Control bisa dipakai developer baru tanpa memahami VM, dalam bahasa Indonesia atau Inggris.

**Architecture:** Semua teks pindah ke file JSON, satu file tiap bahasa, dan disimpan di Lepo.i18n saat aplikasi berjalan. Kelas `T` memberi nama yang diperiksa saat dibangun, dan penghubung buatan sendiri mengganti teks di layar tanpa menutup jendela. Setelah itu menu, status, dan halaman disusun ulang. Keputusan "tombol mana yang tampil" ditulis sebagai fungsi murni di ViewModel dan diuji tanpa jendela.

**Tech Stack:** C# / .NET 10, WPF, WPF UI 4.3.0, CommunityToolkit.Mvvm 8.4.2, Lepo.i18n 2.1.0 (satu-satunya paket baru).

**Spec:** [rancangan-tampilan.md](rancangan-tampilan.md), disetujui 26 Desember 2026.

Status per 26 Desember 2026: Task 1 sampai 15 (dua bahasa, menu, status, penguncian, halaman Proyek, halaman Siapkan, dialog, Ubah proyek, Setelan, Panduan, dan pemeriksaan akhir) selesai di branch lokal `tampilan-dua-bahasa`, belum dipasang. Yang tersisa mengulang tes `cli` saat laptop memakai charger (Task 15, Step 3) dan uji dengan orang (Step 5).

| Kelompok | Task | Langkah di rancangan |
| --- | --- | --- |
| Dua bahasa | 1 sampai 6 | T0 |
| Kerangka jendela | 7 dan 8 | T1 |
| Halaman Proyek | 9 dan 10 | T2 |
| Halaman Siapkan | 11 | T4 (Task 4.6) |
| Dialog dan Setelan | 12 dan 13 | T3 |
| Panduan dan penutup | 14 dan 15 | T5 (Task 5.2) |

Setelah tiap kelompok, aplikasinya utuh dan bisa dipakai. Titik berhenti yang wajar ada setelah Task 6, 10, dan 11.

## Global Constraints

- Branch lokal baru `tampilan-dua-bahasa`, dimulai dari `tampilan-wpf-ui`. Tanpa push, tanpa merge ke `main`, dan tanpa menulis ke `dist`.
- Semua berjalan sebagai akun Windows biasa, tanpa admin. Kode proyek pengguna tidak disentuh.
- `Models`, `Services`, `ViewModels`, dan `Texts` tidak memakai `System.Windows` (dijaga tes `Layers`).
- Setiap kalimat baru ditambahkan di tiga tempat sekaligus: `T`, `id.json`, dan `en.json`. Task di bawah hanya menyebut file `T`-nya.
- Kalimat Indonesia dipindahkan **persis sama** di Task 1 sampai 6. Tes lama yang membaca kalimat harus lulus tanpa diubah. Kalimat baru dari rancangan masuk mulai Task 7.
- Bawaan bahasa Indonesia. Nama bahasa di layar: `Indonesia` dan `English`.
- Paket yang ditambahkan hanya `Lepo.i18n` 2.1.0. `Lepo.i18n.Wpf` tidak dipakai, karena teks dari XAML-nya tidak berganti di jendela yang terbuka (diuji 26 Desember 2026).
- Tidak diterjemahkan: keluaran Docker, Ubuntu, dan `ssh`; isi log container; baris Aktivitas yang sudah tertulis; nama proyek dan perintah; komentar kode.
- Layar harian memakai kata "Docker". Kata "VM" hanya di Lanjutan dan di **Ganti file di VM dengan versi Windows**.
- Warna memakai `DynamicResource`. Jendela terkecil 980 × 560. Kontras teks minimal 4,5 : 1.
- Uji VM memakai VM yang sedang menyala hanya lewat proyek sementara. Penyiapan diuji dengan `siap`, bukan VM pengguna.

**Perintah uji** (dari akar repo, PowerShell):

| Nama | Perintah | Lulus jika |
| --- | --- | --- |
| Unit | `.\build.ps1 -Test` | baris terakhir `SEMUA LULUS` |
| Gambar | `.\artifacts\bin\Tests\release\Tests.exe gambar artifacts\ui` | `SEMUA LULUS`, lalu gambarnya dilihat |
| VM | `.\build.ps1 -TestVm` | `SEMUA LULUS` |
| Aplikasi | `.\build.ps1 -TestUi` | `SEMUA LULUS` |

Tiap task memakai urutan yang sama: tulis tes, jalankan Unit dan lihat gagal karena alasan yang benar, buat kodenya, jalankan Unit sampai lulus, lalu commit.

## Review Focus

1. **`docker compose` diketik sebelum penyiapan selesai:** terminal harus menjawab "Docker belum disiapkan", bukan mencoba menyalakan VM yang belum ada. Tes di Task 11.
2. **Disk VM lama tidak ditemukan**, misalnya foldernya dipindah: halaman Siapkan harus menyebut lokasi yang dicari, supaya pengguna lama tidak mengira datanya hilang. Tes di Task 11.
3. **RAM diketik `6,5` atau `6.5`:** keduanya berarti sama dalam kedua bahasa. RAM lama yang tidak bulat tidak berubah jika tidak disentuh. Tes di Task 13.
4. **Bahasa diganti saat log berjalan atau proyek lain dipilih:** pilihan, tab, dan log tidak berubah. Tes di Task 6.
5. **Proses gagal saat pengguna di halaman lain:** pesannya tetap terlihat sampai ditutup. Tes di Task 8.

## Struktur file

| File | Tanggung jawab |
| --- | --- |
| `src/Texts/Lang.cs` (baru) | Penghubung ke Lepo.i18n: memuat JSON, mengambil teks, dan memberi tahu saat bahasa berganti. Hanya file ini yang mengenal Lepo.i18n |
| `src/Texts/id.json`, `src/Texts/en.json` (baru) | Semua kalimat aplikasi: `{ "Kunci": "kalimat" }`, isian ditulis `{0}`, `{1:N0}`, dan `{1:?file\|files}` untuk tunggal dan jamak |
| `src/Texts/cli.id.json`, `src/Texts/cli.en.json` (baru) | Kalimat `docker.exe` |
| `src/Texts/T.*.cs` (baru) | Nama tiap kalimat tanpa isinya, satu file tiap bagian: `Common`, `Shell`, `Projects`, `Vm`, `Settings`, `Services`, `Sync`, `Setup`, `Guide` |
| `src/Texts/CliText.cs` (baru) | Nama kalimat `docker.exe`. Dipakai juga oleh proyek `cli` |
| `src/Views/TextExtension.cs` (baru) | `{v:Text Kunci}` di XAML, berganti langsung |
| `src/ViewModels/StatusHead.cs` (baru) | Status di atas jendela: judul, keterangan, tombol |
| `src/ViewModels/ProjectButtons.cs` (baru) | Tombol proyek yang tampil di tiap keadaan |
| `src/ViewModels/SetupViewModel.cs`, `src/Views/SetupPage.xaml` (baru) | Halaman Siapkan |
| `src/ViewModels/GuideViewModel.cs`, `src/Views/GuidePage.xaml` (baru) | Halaman Panduan |
| `tests/LanguageTests.cs`, `tests/ShellTests.cs`, `tests/SetupPageTests.cs` (baru) | Tes rencana ini |

Tes baru dipanggil dari `Tests.Main` bersama tes unit lain.

---

# Dua bahasa

### Task 1: Dasar bahasa

**Files:** Create `src/Texts/Lang.cs`, `src/Texts/T.Common.cs`, `src/Texts/id.json`, `src/Texts/en.json`, `tests/LanguageTests.cs`. Modify `src/VmControl.csproj` (paket, dan `Texts\*.json` sebagai `EmbeddedResource` dengan `LogicalName` `texts.<nama file>`), `src/Models/Config.cs`, `src/Services/SshClient.cs:118`, `src/Services/SetupService.cs:215`, `src/Program.cs`, `tests/ViewModelTests.cs` (`Layers`).

**Interfaces — Produces:**

```csharp
public enum Language { Indonesian, English }
public static class Lang
{
    public static Language Current { get; }               // aman dibaca dari thread mana pun
    public static CultureInfo Culture { get; }            // id-ID atau en-US
    public static event Action Changed;
    public static void Use(Language language);            // Changed hanya jika benar-benar berganti
    public static Language Parse(string code);            // "en" = English; selain itu Indonesian
    public static string Code(Language language);         // "id" atau "en"
    /// Mengambil kalimat bernama key dan mengisinya dengan args memakai Culture.
    public static string Text(object[] args = null, [CallerMemberName] string key = null);
}
public static partial class T { }                          // nama kalimat, contoh di Step 3
public class ExitCodeException(int code, string message) : Exception(message) { public int Code { get; } }
// AppConfig: public string Language { get; set; }  bawaan "id"
```

- [x] **Step 1: Tes yang gagal** (`LanguageBasics`):

```csharp
Ok(Lang.Parse(null) == Language.Indonesian && Lang.Parse("fr") == Language.Indonesian && Lang.Parse("EN") == Language.English, "kode bahasa yang tidak dikenal berarti Indonesia");
Ok(AppConfig.Load(lama).Language == "id", "setelan lama tanpa bahasa memakai Indonesia"); // lama: config.json tanpa isian Language
Lang.Use(Language.English);
Ok(T.Ready == "Ready" && T.FilesSent("BUKU", 1234) == "BUKU: 1,234 files sent to the VM.", "Inggris: kalimat dan angka");
Lang.Use(Language.Indonesian);
Ok(T.Ready == "Siap" && T.FilesSent("BUKU", 1234) == "BUKU: 1.234 file dikirim ke VM.", "Indonesia: kalimat dan angka");
Ok(Throws(() => Lang.Text(key: "TidakAda")), "kunci yang tidak ada melempar, bukan menampilkan nama kuncinya");
```

Tambahkan juga: `Use` dengan bahasa yang sama tidak memicu `Changed`; `CultureInfo.CurrentCulture` tidak berubah setelah `Use`, supaya angka yang dikirim ke VM tidak ikut berubah; dan membaca `T.Ready` dari thread lain selama bahasa berganti tidak pernah melempar. Di `tests/SetupRunTests.cs`, `InVm` yang melempar `ExitCodeException(255, "apa saja")` pada langkah `Install` menghasilkan pesan "VM berhenti di tengah pemasangan Docker", karena QEMU tidak berjalan di tes ini. `ExitCodeException(1, "apa saja")` menghasilkan "Docker belum terpasang di VM".

- [x] **Step 2: Tes kelengkapan** (`TextsComplete`). Lepo.i18n diam saja jika kunci atau terjemahan tidak ada, jadi tes ini yang menangkapnya. File JSON dibaca langsung dari `src/Texts`:
  - Kunci di `id.json` dan `en.json` sama persis dengan anggota `string` publik `T`; begitu juga `cli.*.json` dengan `CliText` (mulai Task 5). Kunci yang kurang, berlebih, ganda, atau dipakai di kedua kelas dianggap gagal.
  - Tidak ada terjemahan kosong. Nomor isian di kedua bahasa sama, dan jumlahnya sama dengan jumlah parameter anggota `T`.
- [x] **Step 3: Implementasikan.** Bentuk tiap kalimat:

```csharp
public static string Ready => Lang.Text();
public static string FilesSent(string project, int count) => Lang.Text([project, count]);
```

```json
"Ready": "Siap",
"FilesSent": "{0}: {1:N0} file dikirim ke VM."
```

`Lang` membaca JSON dengan `JsonDocument`, bukan paket `Lepo.i18n.Json`, karena kode yang sama dipakai `docker.exe` yang dipangkas. Isinya didaftarkan lewat `LocalizationBuilder.AddLocalization(CultureInfo, ...)`, lalu diambil dengan `GetLocalizationSet(culture, null)`. Bahasa yang dipakai disimpan di `Lang` sendiri. `SetCulture` dari paket hanya dipanggil sekali saat menyusun, tidak saat berganti.

`SshClient.Stream` melempar `ExitCodeException` dengan kalimat yang sama seperti sekarang; waktu habis tetap `Exception` biasa. `SetupService` memeriksa `Code == 255`. `Program.Open` memanggil `Lang.Use(Lang.Parse(config.Language))` sebelum membuat ViewModel.
- [x] **Step 4:** Unit lulus. Commit: `Siapkan dasar dua bahasa`

### Task 2: Teks di XAML, dialog, dan tray

**Files:** Create `src/Views/TextExtension.cs`, `src/Texts/T.Shell.cs`, `T.Projects.cs`, `T.Vm.cs`, `T.Settings.cs`. Modify semua `src/Views/*.xaml`, `Dialogs.cs`, `DialogWindow.cs`, `PickWindow.cs`, `TrayIcon.cs`, `Behaviors.cs`.

**Interfaces — Produces:** `{v:Text Nama}` untuk properti `T.Nama` tanpa isian. Kunci yang tidak ada melempar saat halaman dibuat.

- [x] **Step 1: Tes yang gagal.** `NoLooseText(params string[] folders)` di `LanguageTests.cs`:
  - XAML: atribut `Text`, `Header`, `ToolTip`, `Content`, `PlaceholderText`, `Title`, `Description`, dan isi elemen harus berupa `{...}`, kosong, tanpa huruf, atau salah satu dari `VM Control`, `CPU`, `RAM`, `RAM %`.
  - C#: komentar dibuang, lalu literal yang memuat salah satu kata utuh ini dianggap tertinggal: `yang, tidak, belum, sudah, untuk, dari, dengan, gagal, sedang, selesai, proyek, tekan, buka, pilih, hapus, jalankan, memeriksa, menunggu, periksa, lalu, akan, bisa`.
  - Baris yang memang bukan kalimat untuk pengguna masuk daftar pengecualian di tes, dengan alasannya. Daftarnya harus tetap pendek.
  - Dipanggil dengan `src/Views` di task ini.
- [x] **Step 2: Tes `gambar`:** buka jendela utama, `Lang.Use(English)`, lalu judul menu pertama berubah tanpa membuat jendela baru.
- [x] **Step 3: Implementasikan.** `TextExtension` mengembalikan `Binding` ke pengindeks satu objek bersama. Pengindeksnya memanggil `Lang.Text(key: ...)`, dan objeknya memicu `PropertyChanged("Item[]")` saat `Lang.Changed`. Menu tray dibuat ulang saat bahasa berganti.
- [x] **Step 4:** Unit dan Gambar lulus. Commit: `Pindahkan teks tampilan ke dua bahasa`

### Task 3: Teks di ViewModel dan Model

**Files:** Modify semua `src/ViewModels/*.cs` dan `src/Models/*.cs` yang memuat kalimat; `src/Texts/T.*.cs`.

- [x] **Step 1: Tes yang gagal:** tambahkan `src/ViewModels` dan `src/Models` ke `NoLooseText`. Tes baru `SwitchLive`: buat `MainViewModel` dengan status palsu, ganti ke Inggris, lalu `Headline`, `Projects.Subtitle`, `Projects.EmptyText`, `Settings.CpuHint`, dan `App.StatusText` berbahasa Inggris tanpa menunggu pengecekan status.
- [x] **Step 2: Implementasikan.** `AppState` mendengarkan `Lang.Changed`: jika tidak sibuk, `StatusText` kembali ke `T.Ready`, lalu `RaiseRefreshed()`. Properti hitungan memanggil `OnPropertyChanged("")`.
- [x] **Step 3:** Unit lulus, termasuk semua tes lama tanpa diubah. Commit: `Pindahkan teks halaman ke dua bahasa`

### Task 4: Teks di Services

**Files:** Modify semua `src/Services/*.cs` yang memuat kalimat; create `src/Texts/T.Services.cs`, `T.Sync.cs`, `T.Setup.cs`.

- [x] **Step 1: Tes yang gagal:** tambahkan `src/Services` ke `NoLooseText`. Tambahkan tes `CommandsUnchanged`: `DockerService.Script`, `DockerService.Arguments`, `QemuService.QemuArgs()`, `CliHost.Script`, dan isi ISO dari `SeedIso` sama persis dalam kedua bahasa.
- [x] **Step 2: Implementasikan.** Skrip pemasangan di `SeedIso` mencetak kode (`@@PASANG`, `@@ULANG 2 perintahnya`, `@@SIAP`), lalu `SetupService` mengubahnya menjadi kalimat; dengan begitu ISO tidak bergantung pada bahasa. `const string` yang berisi kalimat menjadi properti. Kalimat yang dipakai sebagai kunci, misalnya pilihan log di `VmViewModel`, diganti enum.
- [x] **Step 3:** Unit dan VM lulus. Commit: `Pindahkan teks layanan ke dua bahasa`

### Task 5: Teks `docker.exe`

**Files:** Create `src/Texts/CliText.cs`, `src/Texts/cli.id.json`, `src/Texts/cli.en.json`. Modify `cli/DockerCli.csproj` (paket `Lepo.i18n`, tautkan `Lang.cs` dan `CliText.cs`, sertakan hanya `cli.*.json`), `cli/Program.cs`, `tests/DockerExeTests.cs`.

**Interfaces — Produces:** `public static Language CliText.FromConfig(string path)`; file yang tidak ada, rusak, atau terkunci berarti Indonesia dan tidak pernah melempar.

- [x] **Step 1: Tes yang gagal** di `DockerExeTests.cs`, dengan `docker.exe` sungguhan dan `VMCONTROL_CONFIG`:
  - `"Language": "en"` dan aplikasi tidak ditemukan → stderr memuat `[VM Control] VM Control is not running`.
  - Tanpa isian bahasa → kalimat Indonesia yang sekarang.
  - `docker.exe` hasil publish dibangun tanpa peringatan pemangkasan, dan ukurannya bertambah kurang dari 1 MB.
  - Pertanyaan berbahasa Inggris berakhir `(y/n)`, Indonesia `(y/t)`. `y`, `ya`, dan `yes` diterima di keduanya.
- [x] **Step 2: Implementasikan.** Bahasa di `config.json` juga dibaca dengan `JsonDocument`. Tambahkan `cli` ke `NoLooseText`.
- [x] **Step 3:** Unit lulus. Commit: `Pakai bahasa pilihan di perintah docker`

### Task 6: Pilihan bahasa di Setelan

**Files:** Modify `src/ViewModels/SettingsViewModel.cs`, `src/Views/SettingsPage.xaml`, `tests/ViewModelTests.cs`, `tests/UiTests.cs`, `README.md`.

**Interfaces — Produces:** `public record LanguageChoice(Language Value, string Name)`; `SettingsViewModel.Languages`; `SettingsViewModel.Language` (`LanguageChoice`), langsung tersimpan saat dipilih. Task 11 memakai keduanya.

- [x] **Step 1: Tes yang gagal:**

```csharp
settings.Language = settings.Languages.Single(x => x.Name == "English");
Ok(AppConfig.Load(path).Language == "en" && Lang.Current == Language.English, "bahasa langsung tersimpan dan dipakai");
Ok(projects.SelectedKey == key && projects.SelectedTab == tab && projects.Log.Lines.Count == lines, "pilihan proyek, tab, dan log tidak berubah");
```

Tambahkan: setelan yang gagal disimpan membuat bahasa kembali ke semula dengan pesan di `StatusText`; pilihan terkunci selama `IsBusy`.
- [x] **Step 2: `gambar` dua bahasa:** simpan `<bahasa>-<tema>-<halaman>-<ukuran>.png` untuk 1180 × 760 dan 980 × 560. Tes gagal jika tulisan tombol terpotong: `DesiredSize.Width > ActualWidth + 1` pada `ui:Button` yang terlihat.
- [x] **Step 3: Implementasikan**, lalu lihat semua gambar Inggris dan perbaiki terjemahan yang janggal.
- [x] **Step 4:** Unit, Gambar, dan Aplikasi lulus. Perbarui README. Commit: `Tambah pilihan bahasa Indonesia dan Inggris`

---

# Kerangka jendela

### Task 7: Menu dan status di atas

**Files:** Create `src/ViewModels/StatusHead.cs`, `tests/ShellTests.cs`. Modify `src/ViewModels/MainViewModel.cs`, `src/Views/MainWindow.xaml`, `src/Views/TrayIcon.cs`, `src/Views/VmPage.xaml`, `src/ViewModels/VmViewModel.cs`, `src/Views/Theme.xaml`, `tests/UiTests.cs`, `tests/UiActionTests.cs`.

**Interfaces — Produces:**

```csharp
public enum DockerState { Unknown, Off, Starting, Stopping, Ready, Attention, DockerDown, Lost, Crashed }
public enum HeadAction { None, TurnOn, Look, Restart }
public record StatusHead(DockerState State, Health Health, string Title, string Detail, HeadAction Action, string LookKey)
{
    public static StatusHead Of(VmStatus s, bool loaded, bool wasOk, PowerPhase power, IReadOnlyList<ProjectConfig> projects);
}
public enum Page { Projects, Settings, Vm, Console, System } // Setup dan Guide ditambahkan di Task 11 dan 14
// MainViewModel: StatusHead Head; Page SelectedPage; bool AdvancedOpen; ToggleAdvancedCommand; HeadCommand
```

- [x] **Step 1: Tes yang gagal**, satu untuk tiap baris tabel bagian 4 rancangan:

| Keadaan | `State` | Judul | `Action` |
| --- | --- | --- | --- |
| `loaded` false | `Unknown` | Memeriksa... | `None` |
| VM mati | `Off` | Docker mati | `TurnOn` |
| VM mati, `power` Starting | `Starting` | Docker sedang dinyalakan | `None` |
| Menyala, SSH belum, `wasOk` false | `Starting` | Docker sedang dinyalakan | `None` |
| SSH siap, Docker belum, `power` Starting | `Starting` | Docker sedang dinyalakan | `None` |
| VM menyala, `power` Stopping | `Stopping` | Docker sedang dimatikan | `None` |
| Menyala, SSH putus, `wasOk` true | `Lost` | Koneksi ke Docker terputus | `None` |
| `Panic` | `Crashed` | Docker berhenti mendadak | `Restart` |
| `DockerOk` false | `DockerDown` | Docker bermasalah | `Restart` |
| Alamat BUKU gagal | `Attention` | Docker siap, ada yang perlu dicek | `Look`, `LookKey` "p:BUKU", keterangan "BUKU belum bisa dibuka" |
| Semua baik | `Ready` | Docker siap | `None`, keterangan "5 container berjalan" |

Baris `Stopping` belum ada di rancangan. Ditambahkan supaya judulnya tidak tetap "Docker siap" selama Docker dimatikan. Mengisi `AppState.Power` memicu `RaiseRefreshed`, supaya judulnya langsung berganti.

Container yang sengaja dihentikan bukan masalah. Yang tidak sehat atau berhenti karena error (`Health.Bad`) termasuk `Attention`.

- [x] **Step 2: Tes menu:** `AdvancedOpen` false saat aplikasi dibuka; `Console.Opened` membuka Lanjutan dan memilih Konsol; menutup Lanjutan saat halamannya sedang dipilih kembali ke Proyek; `Look` memilih proyek yang bermasalah.
- [x] **Step 3: Implementasikan.** `TabControl` `Tabs` tetap menampung halaman dengan deretan tab disembunyikan, dan menunya berupa `RadioButton` yang terikat ke `SelectedPage`. Start, Stop, dan Restart pindah ke menu **⋯** (`Matikan` atau `Nyalakan`, `Nyalakan ulang`). Beban CPU menjadi kartu di halaman VM. Tray berisi **Buka VM Control**, **Nyalakan Docker** atau **Matikan Docker**, dan **Keluar (Docker tetap berjalan)**; keterangan ikonnya `Head.Title`. Tombol ⋯ diberi `AutomationProperties.Name`.
- [x] **Step 4:** Unit, Gambar, dan Aplikasi lulus. Commit: `Susun ulang menu dan status Docker`

### Task 8: Bilah bawah dan penguncian

**Files:** Modify `src/ViewModels/AppState.cs`, `PageViewModel.cs`, semua ViewModel halaman, `src/Views/MainWindow.xaml`, `tests/ShellTests.cs`, `tests/UiTests.cs` (`Locking`).

**Interfaces — Produces:** `AppState.Failure` (string, kosong jika tidak ada) dan `DismissFailureCommand`; `AppState.ShowDetails` (bool) dan `ToggleDetailsCommand`; `PageViewModel.LockWhileBusy(params IRelayCommand[] commands)`, yang memanggil `NotifyCanExecuteChanged` saat `IsBusy` berubah.

- [x] **Step 1: Tes yang gagal:** selama satu pekerjaan berjalan, kumpulkan semua `IRelayCommand` semua halaman lewat reflection. Yang boleh aktif hanya yang tidak mengubah apa pun: `OpenLink`, `Toggle`, `Log.Copy`, `LoadLog`, `OpenRecovery`, terminal dan shell (`Terminal`, `RootTerminal`, `OpenShell`), `Portainer`, `RemoteDesktop`, `Cancel`, `ToggleDetails`, `ToggleAdvanced`, `DismissFailure`. `SelectedPage` dan `Projects.SelectKey` tetap bisa diganti, dan log yang dipilih tetap mengalir.
- [x] **Step 2: Tes yang gagal:** pekerjaan yang melempar "rusak" membuat `Failure` memuat "rusak". Isinya bertahan setelah ganti halaman dan pengecekan status, lalu kosong setelah `DismissFailure` atau saat pekerjaan berikutnya dimulai. Pembatalan tidak mengisi `Failure`.
- [x] **Step 3: Implementasikan.** Hapus `IsEnabled="{Binding App.IsIdle}"` dari `Tabs`. Semua `CanExecute` yang mengubah sesuatu ditambah `app.IsIdle`. Panel keluaran tertutup sampai **Rincian** ditekan.
- [x] **Step 4:** Unit dan Aplikasi lulus. Commit: `Biarkan halaman dibaca saat proses berjalan`

---

# Halaman Proyek

### Task 9: Tombol sesuai keadaan dan menu ⋯

**Files:** Create `src/ViewModels/ProjectButtons.cs`. Modify `src/ViewModels/ProjectsViewModel.cs`, `src/Views/ProjectsPage.xaml`, `src/Views/Theme.xaml`, `tests/ViewModelTests.cs`, `tests/UiActionTests.cs`.

**Interfaces — Produces:**

```csharp
public enum MainAction { None, Run, Open, TurnOnAndRun }
public record ProjectButtons(MainAction Main, bool Open, bool Stop, bool Restart) // Open: tombol Buka kedua, di samping Jalankan
{
    public static ProjectButtons For(bool dockerOn, int total, int running, int links);
}
// ProjectsViewModel: ProjectButtons Buttons; List<WebLink> OpenLinks; RunMainCommand
```

- [x] **Step 1: Tes yang gagal:**

```csharp
Ok(ProjectButtons.For(false, 4, 0, 0) == new ProjectButtons(MainAction.TurnOnAndRun, false, false, false), "Docker mati");
Ok(ProjectButtons.For(true, 0, 0, 0) == new ProjectButtons(MainAction.Run, false, false, false), "belum dibuat");
Ok(ProjectButtons.For(true, 4, 0, 0) == new ProjectButtons(MainAction.Run, false, false, false), "berhenti");
Ok(ProjectButtons.For(true, 4, 3, 1) == new ProjectButtons(MainAction.Run, true, true, true), "sebagian berjalan");
Ok(ProjectButtons.For(true, 4, 4, 2) == new ProjectButtons(MainAction.Open, false, true, true), "berjalan dengan alamat web");
Ok(ProjectButtons.For(true, 2, 2, 0) == new ProjectButtons(MainAction.None, false, true, true), "berjalan tanpa alamat web");
```

- [x] **Step 2: Tes yang gagal:** `TurnOnAndRun` memanggil `AppState.EnsureVm` lalu `Up`, sekali masing-masing, dan tidak menjalankan proyek lain yang bertanda jalankan otomatis. Jika menyalakan gagal, `Up` tidak dipanggil dan `Failure` terisi. `EnsureVm` dipanggil sebelum `App.Run`, karena ia menjalankan `App.Run` sendiri.
- [x] **Step 3: Tes `gambar`:** menu ⋯ proyek memuat tepat sembilan perintah dalam tiga kelompok sesuai bagian 5 rancangan. Tiga yang berisiko ada di kelompok terakhir dengan gaya merah: **Ganti file di VM dengan versi Windows**, **Hapus container**, **Lepas dari daftar**.
- [x] **Step 4: Implementasikan.** Satu alamat web memakai tombol **Buka localhost:PORT**; lebih dari satu memakai `ui:DropDownButton`. Container memakai Start atau Stop sesuai keadaan, Restart, Shell, dan **Hapus** di menu ⋯. Tooltip tombol redup tampil lewat `ToolTipService.ShowOnDisabled`.
- [x] **Step 5:** Unit, Gambar, dan Aplikasi lulus. Commit: `Tampilkan tombol proyek sesuai keadaannya`

### Task 10: Ringkasan port dan daftar kosong

**Files:** Modify `src/ViewModels/ProjectsViewModel.cs`, `src/Views/ProjectsPage.xaml`, `tests/PortTests.cs`, `tests/ViewModelTests.cs`.

**Interfaces — Produces:** `ProjectsViewModel.PortSummary` (string), `ShowPortProblems` (bool), `TogglePortProblemsCommand`, `CopyStartCommand`, `EnableDockerCommand`, `DockerCommandOff` (bool). Konstruktor menjadi `ProjectsViewModel(AppState app, CliInstaller cli)`.

- [x] **Step 1: Tes yang gagal:** 0 masalah → `PortSummary` kosong; 1 masalah → kalimat masalahnya; 2 masalah → "2 port tidak bisa dibuka", dan rinciannya tampil setelah `TogglePortProblems`. Memilih proyek lain menutup rinciannya. Port tanpa alamat web tetap berupa teks yang bisa disalin.
- [x] **Step 2: Tes yang gagal:** tanpa proyek dan tanpa container, daftar kosong memuat `docker compose up -d` dengan **Salin**. Jika perintah `docker` belum aktif, yang tampil **Aktifkan perintah docker**; menekannya mengisi `cli.Enabled` dan mengganti isinya. Pencarian tanpa hasil tetap memakai pesan yang sekarang.
- [x] **Step 3:** Implementasikan. Unit, Gambar, dan Aplikasi lulus. Commit: `Ringkas masalah port dan bantu proyek pertama`

---

# Halaman Siapkan

### Task 11: Siapkan Docker (Task 4.6 di peta jalan)

**Files:** Create `src/ViewModels/SetupViewModel.cs`, `src/Views/SetupPage.xaml`, `src/Views/SetupPage.xaml.cs`, `tests/SetupPageTests.cs`. Modify `src/ViewModels/MainViewModel.cs`, `src/ViewModels/AppState.cs` (`EnsureVm`), `src/Views/MainWindow.xaml`, `docs/peta-jalan.md`.

**Interfaces — Consumes:** `SetupService.Needed(AppConfig)`, `SetupService.Run(IProgress<(SetupStep Step, string Text)>, CancellationToken)`, `SettingsViewModel.Languages` dan `Language`.
**Produces:**

```csharp
public enum SetupState { Fresh, Running, Failed, Unfinished, Done }
public enum RowState { Waiting, Now, Done, Failed, Paused }
public partial class SetupRow : ObservableObject { public string Title; public RowState State; public string Note; }
public partial class SetupViewModel : PageViewModel
{
    public SetupViewModel(AppState app, Func<IProgress<(SetupStep Step, string Text)>, CancellationToken, Task> run);
    public SetupState State; public List<SetupRow> Rows; public string Problem, Warning, MissingDisk;
    // RunCommand (Siapkan, Coba lagi, Lanjutkan), CopyStartCommand, FinishCommand
    public event Action Finished;
}
// Page ditambah Setup
```

- [x] **Step 1: Tes yang gagal**, dengan `run` palsu:
  - Tujuh baris sesuai tabel langkah bagian 6 rancangan; `Disk` dan `Identity` berbagi satu baris.
  - Laporan `Boot` membuat baris sebelumnya `Done` dan baris itu `Now`. `Download` menampilkan persen.
  - Gagal: baris itu `Failed`, `Problem` berisi pesan utuh, dan baris sebelumnya tetap `Done`.
  - Dibatalkan: `Unfinished` dan baris itu `Paused`. Aplikasi dibuka lagi dengan `SetupMarker` atau file `*.sebagian` di cache: juga `Unfinished`.
  - Berhasil: `Done`, notifikasi terkirim jika jendela tersembunyi, dan `FinishCommand` memilih Proyek.
- [x] **Step 2: Tes yang gagal** untuk kerangka: selama `Needed`, menu hanya Siapkan (dan Panduan setelah Task 14). Setelah selesai, Siapkan hilang tanpa membuka ulang aplikasi. Pada VM yang sudah ada, halamannya tidak pernah dibuat.
- [x] **Step 3: Tes yang gagal** untuk Review Focus 1 dan 2: `EnsureVm` saat `Needed` melempar "Docker belum disiapkan. Buka VM Control, lalu tekan Siapkan." tanpa menjalankan QEMU; saat penyiapan berjalan pesannya "Docker sedang disiapkan. Tunggu sampai selesai, lalu ulangi perintahnya." Jika `Config.Projects` tidak kosong tetapi disknya tidak ada, `MissingDisk` menyebut `QemuDir` dan sarannya memeriksa folder itu dulu.
- [x] **Step 4: Implementasikan.** Pekerjaan dijalankan lewat `App.Run` dengan `App.Power = PowerPhase.Starting`. `Progress` meneruskan ke `App.OnUi`. Sumber QEMU: `Path.Combine(AppContext.BaseDirectory, "qemu")`, diisi installer di Task 4.7. Kalimat layar persis seperti bagian 6 rancangan. Pilihan bahasa di kanan atas memakai properti Setelan.
- [x] **Step 5:** Unit dan Gambar lulus (kelima keadaan, dua bahasa). Jalankan `Tests.exe siap <folder baru>` sampai `SEMUA LULUS`. Centang 4.6. Commit: `Tambah halaman Siapkan`

---

# Dialog dan Setelan

### Task 12: Dialog dan Ubah proyek

**Files:** Modify `src/ViewModels/IDialogs.cs`, `src/Views/Dialogs.cs`, `src/Views/DialogWindow.cs`, semua pemanggil `Ask`, `src/Views/ProjectWindow.xaml`, `src/ViewModels/ProjectEditViewModel.cs`, `tests/ViewModelTests.cs` (`FakeDialogs`), `tests/UiActionTests.cs`.

**Interfaces — Produces:** `bool IDialogs.Ask(string question, string yes, string no = null, bool danger = false)`; `no` kosong berarti **Batal**. `ProjectEditViewModel.ShowMore` (bool).

- [x] **Step 1: Tes yang gagal** memeriksa teks tombol tiap pertanyaan:

| Pertanyaan | `yes` | `no` | `danger` |
| --- | --- | --- | --- |
| Matikan Docker | Matikan | Batal | tidak |
| Nyalakan ulang | Nyalakan ulang | Batal | tidak |
| Matikan paksa | Matikan paksa | Tunggu dulu | ya |
| Hapus container (proyek atau satuan) | Hapus container | Batal | ya |
| Ganti file di VM | Ganti file | Batal | ya |
| Lepas dari daftar | Lepas | Batal | tidak |
| Banyak file dihapus di VM | Hapus di Windows | Kirim kembali ke VM | ya |
| Snapshot | Kembalikan atau Hapus | Batal | ya |
| Keluar saat ada pekerjaan | Keluar | Batal | tidak |

Pertanyaan lain yang ditemukan memakai kata kerja tindakannya. Enter, Esc, dan X selalu berarti `no`. Kalimat pertama pertanyaan menyebut yang akan terjadi, kalimat kedua menyebut yang hilang dan yang tetap ada.
- [x] **Step 2: Tes yang gagal:** `ShowMore` false untuk proyek baru; true jika simpan gagal karena isian di **Pengaturan lain**, supaya kesalahannya terlihat. Mengubah nama saja tidak mengubah isian tersembunyi.
- [x] **Step 3:** Implementasikan dengan `Expander`. Unit, Gambar, dan Aplikasi lulus. Commit: `Perjelas tombol dialog dan ringkas Ubah proyek`

Yang diputuskan saat mengerjakan:

- Pertanyaan lain: **Hentikan** atau **Restart** untuk layanan, **Perbarui** untuk paket Ubuntu, dan **Hapus** untuk cache build. Keempatnya tidak merah.
- Folder VM kini tersembunyi, jadi untuk proyek baru isinya mengikuti folder Windows, baik dipilih maupun diketik, selama belum diubah sendiri oleh pengguna.
- Jika **Pengaturan lain** dibuka di dekat tepi bawah layar, jendelanya naik supaya **Simpan** tetap terlihat.

### Task 13: Setelan

**Files:** Modify `src/ViewModels/SettingsViewModel.cs`, `src/Views/SettingsPage.xaml`, `src/Views/SystemPage.xaml`, `src/ViewModels/SystemViewModel.cs`, `tests/ViewModelTests.cs`.

**Interfaces — Produces:** `SettingsViewModel.MemoryGb` (string, menggantikan `Memory`), `SaveCapacityCommand`, `SaveAdvancedCommand`, `ShowAdvanced` (bool, bawaan false).

- [x] **Step 1: Tes yang gagal:** `Notify`, `OpenAtLogin`, dan `DockerCommand` tersimpan saat diubah, sedangkan `Load()` sendiri tidak menulis apa pun. Jika gagal, pilihannya kembali ke semula dengan pesan. `DockerTunnel` baru berubah setelah `SaveAdvanced`.
- [x] **Step 2: Tes yang gagal:** 6144 MB tampil `6`; `6,5` dan `6.5` sama-sama menjadi 6656 MB dalam kedua bahasa; 6000 MB yang tidak disentuh tetap 6000 setelah CPU disimpan; `abc`, `1`, dan nilai di atas batas ditolak dengan menyebut rentangnya dalam GB.
- [x] **Step 3: Tes yang gagal:** tombol layanan di halaman Sistem mati sampai satu layanan dipilih.
- [x] **Step 4:** Implementasikan. Unit, Gambar, dan Aplikasi lulus. Commit: `Rapikan Setelan`

Yang diputuskan saat mengerjakan:

- Selama ada pekerjaan yang berjalan, pilihan di Umum terkunci, sama seperti bahasa.
- RAM lama di luar batas tidak menghalangi penggantian CPU, selama RAM-nya tidak diubah.
- Tombol layanan yang mati menyebut alasannya saat ditunjuk.

---

# Panduan dan penutup

### Task 14: Halaman Panduan (Task 5.2 di peta jalan)

**Files:** Create `src/ViewModels/GuideViewModel.cs`, `src/Views/GuidePage.xaml`, `src/Views/GuidePage.xaml.cs`, `src/Texts/T.Guide.cs`. Modify `src/ViewModels/MainViewModel.cs`, `src/Views/MainWindow.xaml`, `tests/ShellTests.cs`.

**Interfaces — Produces:** `public record GuideBlock(string Text, string Command)` (`Command` null untuk paragraf); `public record GuideSection(string Key, string Title, List<GuideBlock> Blocks)`; `GuideViewModel.Sections`, `Selected`, `Open(string key)`, `CopyCommand`. `Page` ditambah `Guide`.

- [x] **Step 1: Tes yang gagal:** lima bagian dengan kunci `mulai`, `harian`, `github`, `berbeda`, `masalah`; tiap bagian tidak kosong dalam kedua bahasa; perintahnya sama persis di kedua bahasa; ganti bahasa mempertahankan bagian yang dipilih; halaman bisa dibuka selama penyiapan; tombol **Buka Panduan** di keadaan `Done` halaman Siapkan membuka `mulai`.
- [x] **Step 2: Tulis isinya.** Tiap bagian memuat paling sedikit:

| Bagian | Isi | Perintah |
| --- | --- | --- |
| `mulai` | Terminal baru di folder proyek, jalankan, buka alamat yang ditampilkan | `docker compose up -d` |
| `harian` | Log, berhenti, masuk container dengan `bash` | `docker compose logs -f`, `docker compose stop`, `docker compose exec app bash` |
| `github` | Setelah `pull`, kapan perlu `--build`, migrasi, akhiran baris | `docker compose up -d --build`, `*.sh text eol=lf` |
| `berbeda` | Lebih lambat, `host.docker.internal` tidak tersedia, UDP tidak didukung, folder dependensi tinggal di VM, alasan Docker Desktop tidak dipakai | |
| `masalah` | Port terpakai, Docker gagal menyala, disk penuh, file container tidak muncul (nyalakan dua arah lewat Ubah proyek) | `docker system df` |

- [x] **Step 3:** Implementasikan. Pesan port terpakai dan Docker bermasalah mendapat tautan **Pelajari** ke `masalah`. Unit dan Gambar lulus. Commit: `Tambah halaman Panduan`

Yang diputuskan saat mengerjakan:

- `GuideBlock` ditambah `IsHeading`, supaya **Yang berbeda di laptop ini** dan **Masalah umum** punya judul kecil.
- Nama tombol dan halaman di dalam Panduan diambil dari teksnya sendiri, jadi ikut berganti jika namanya diubah.
- Jika Panduan dibuka selama penyiapan, kemajuan dan tombol **Batal** tampil di bilah bawah. Penyiapan yang selesai tidak menutup Panduan.
- **Pelajari** di atas hanya tampil saat Docker bermasalah atau berhenti mendadak, bukan saat container proyek yang bermasalah.
- Panduan juga menyebut bahwa hasil `docker login` tersimpan di dalam VM. Laporan diagnosa belum disebut, karena fiturnya belum ada.

### Task 15: Pemeriksaan akhir

**Files:** Modify `tests/ShellTests.cs`, `tests/UiTests.cs`, `README.md`, `docs/rancangan-tampilan.md`, `docs/peta-jalan.md`.

- [x] **Step 1: Tes `AllReachable`:** setiap `IRelayCommand` semua ViewModel dipakai oleh paling sedikit satu elemen XAML, menu tray, atau daftar pengecualian yang ditulis di tes beserta alasannya.
- [x] **Step 2: Tes `gambar`:** semua tombol tanpa tulisan punya `AutomationProperties.Name`; kontras `TextFillColorPrimary`, `TextFillColorSecondary`, tulisan tombol utama, dan merah terhadap latarnya minimal 4,5 : 1 di kedua tema; Tab dari menu mencapai tombol utama tiap halaman.
- [ ] **Step 3:** Jalankan Unit, Gambar, VM, dan Aplikasi, lalu `Tests.exe snapshot`. Lihat semua gambar dalam dua bahasa.
- [x] **Step 4:** Perbarui README, status rancangan, dan peta jalan. Commit: `Selesaikan tampilan baru dan dokumentasinya`
- [ ] **Step 5: Uji dengan orang:** satu developer yang belum mengenal aplikasi menjalankan satu proyek tanpa bantuan. Catat tempat ia berhenti atau bertanya. *Dilakukan pengguna, setelah versi ini dipasang dengan izinnya.*

Yang diputuskan saat mengerjakan:

- `AllReachable` tidak memerlukan daftar pengecualian. Pemilik perintah ikut diperiksa, begitu juga pilihan di dalam satu perintah, misalnya **Hapus container**.
- Kontras diukur pada semua tulisan yang tergambar di kedua tema, bukan hanya warna yang disebut di atas. Tombol yang redup dan tombol yang sedang ditekan tidak dihitung.
- Tes `cli` belum lulus pada versi ini. Semua bagian lain lulus. Laptop memakai baterai saat itu, sehingga Windows dan VM terlalu lambat untuk batas waktu tes. Ulangi dengan charger terpasang.
- Urutan Tab diuji di jendela yang berada di luar layar dan tidak mengambil fokus.
- Pembaca layar kini membacakan nama proyek, bagian Panduan, dan baris log. Sebelumnya yang dibacakan nama kelas program.
