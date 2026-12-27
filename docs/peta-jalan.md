# Peta Jalan VM Control: dari Sekarang sampai Rilis Final

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Tujuan akhir:** developer menerima laptop kantor, memasang VM Control, menekan **Siapkan**, lalu `docker compose up -d` bekerja seperti di laptop pribadi.

| Dokumen | Isi |
| --- | --- |
| **peta-jalan.md** (ini) | Urutan kerja, paket NuGet, rincian tahap 2 sampai 5, daftar centang |
| [rancangan-pengganti-docker-desktop.md](rancangan-pengganti-docker-desktop.md) | Alasan dan keputusan |
| [rencana-tahap-0-dan-1.md](rencana-tahap-0-dan-1.md) | Langkah rinci tahap 0 dan 1 |
| [hasil-tahap-0.md](hasil-tahap-0.md) | Hasil ukur dan uji coba |
| [rancangan-tampilan.md](rancangan-tampilan.md) | Rancangan pengalaman pengguna dan tampilan, disetujui 26 Desember 2026 |
| [rencana-tampilan.md](rencana-tampilan.md) | Langkah rinci tampilan baru dan dua bahasa, termasuk Task 4.6 dan 5.2 |

Status per 28 Desember 2026:

| Tahap | Keadaan | Branch lokal |
| --- | --- | --- |
| 0 | Selesai, kecuali 0D yang menunggu laptop baru | `tahap-1-perintah-docker` |
| 1 | Selesai dan terpasang | `tahap-1-perintah-docker` |
| 2 | Selesai dan terpasang. Sisa: uji manual tampilan port (2.5) | `tahap-2-port-otomatis` |
| 3 | Selesai dan terpasang, bawaannya mati. Sisa: masa percobaan di proyek nyata (3.8) | `tahap-3-sinkron-dua-arah` |
| 4 | Task 4.1 sampai 4.6 selesai dan terpasang. [Rencana tampilan](rencana-tampilan.md) juga selesai, kecuali uji dengan orang. Installer (4.7) sudah dibuat, tinggal diuji di laptop baru (0D). Pembaruan aplikasi (4.8) juga sudah dibuat. Berikutnya Tahap 5 | `tahap-4-installer` |
| 5 | Task 5.1, 5.3, 5.4, 5.5, 5.8, 5.9, dan 5.10 selesai dan terpasang. 5.6 lulus sejauh yang bisa diuji di laptop ini. 5.7 terbit sebagai `vmc-3.0.0`, tinggal dipasang dari sana di satu laptop | `tahap-5-proyek-dan-port` |

Tampilan baru dengan WPF UI (di luar daftar task, diminta 26 Desember 2026) selesai di branch `tampilan-wpf-ui`, terpasang. Semua tombol sudah diuji, kecuali Start, Stop, dan Restart VM karena itu mematikan VM yang dipakai.

Dua bahasa, Indonesia dan Inggris (Task 1 sampai 6 di [rencana-tampilan.md](rencana-tampilan.md)), selesai di branch `tampilan-dua-bahasa`, terpasang. Branch itu sudah memuat `tampilan-wpf-ui`.

Menu baru, status Docker di atas, dan halaman yang tetap bisa dibaca saat proses berjalan (Task 7 dan 8) selesai di branch yang sama, terpasang. Menyalakan dan mematikan Docker sungguhan dari menu baru belum diuji, karena semua proyek ikut berhenti.

Halaman **Siapkan** (4.6) selesai di branch `tampilan-dua-bahasa`, terpasang. Penyiapan sungguhan lewat halaman itu diuji di VM terpisah, termasuk VM yang mati paksa dan pembatalan. Program QEMU-nya dibawa oleh installer (4.7).

Jam VM yang tertinggal setelah laptop tidur (di luar daftar task, diminta 27 Desember 2026) dibetulkan di branch `perbaikan-jam-vm`, terpasang. Penghitung waktu QEMU kehilangan kelipatan 43 detik selama laptop tidur, dan Ubuntu baru mencocokkannya lewat internet sampai 34 menit kemudian. VM Control sekarang mencocokkannya dengan jam Windows begitu laptop bangun dan sebelum sinkron. Diuji di VM terpisah dengan membekukan QEMU (`Tests.exe jam-vm`), lalu terbukti saat laptop tidur 3 menit pada 27 Desember 2026: jam dibetulkan 1 detik setelah laptop bangun.

Halaman baru memakai gaya di `src/Views/Theme.xaml`.

Yang terpasang di `dist` adalah versi 3.0.0 (`d54795d`), dipasang 27 Desember 2026 sebelum rilis. Rilisnya (`16b1b89`) menambah satu perbaikan port: port proyek dilepas jika kemudian dibutuhkan VM Control. Versi sebelumnya (`ef49b04`) disimpan di `artifacts/VMControl-jam-vm.exe`, dan setelannya di `artifacts/config-sebelum-3.0.0.json`. Semua pekerjaan sudah ada di `main` di <https://github.com/fnzyyy8/fshvmc26>, dan 3.0.0 terbit 28 Desember 2026 di <https://github.com/fnzyyy8/fshvmc26/releases/tag/vmc-3.0.0>.

**Menunggu Anda:**

1. Memakai **Ambil juga perubahan dari VM** di satu proyek nyata selama beberapa hari (3.8).
2. Melihat tampilan port di aplikasi yang terpasang (2.5).
3. Menguji installer 3.0.0 dari halaman rilis di laptop baru (0D, 5.7) sebelum aplikasi dibagikan. Unduh lewat browser, supaya peringatan Windows untuk program tanpa tanda tangan ikut terlihat.
4. Meminta satu developer yang belum mengenal aplikasi menjalankan satu proyek tanpa bantuan ([rencana-tampilan.md](rencana-tampilan.md), Task 15).

## 1. Cara mencicil

1. Kerjakan satu task sampai selesai, baru pindah. Tiap task berakhir dengan aplikasi yang tetap bisa dipakai.
2. Satu tahap satu branch lokal, dengan satu commit atau lebih untuk tiap task. Branch tahap berikutnya dimulai dari branch sebelumnya, dan digabungkan ke `main` setelah disetujui.
3. Tulis tesnya dulu, lalu kodenya. Tes tanpa VM: `.\build.ps1 -Test`. Tes dengan VM: `.\build.ps1 -TestVm`. Lulus berarti baris terakhir `SEMUA LULUS`.
4. Centang task di dokumen ini, dan sertakan perubahannya di commit yang sama.
5. Untuk melanjutkan bersama Claude di sesi baru, sebutkan nomor task-nya, misalnya: `Kerjakan Task 3.8 dari docs/peta-jalan.md`.

**Titik berhenti yang aman:** setelah tahap mana pun, hasilnya sudah berguna walaupun tahap berikutnya belum dikerjakan.

| Setelah tahap | Yang sudah Anda dapat |
| --- | --- |
| 1 | `docker compose up -d` dari terminal IDE |
| 2 | Aplikasi langsung terbuka di `localhost` |
| 3 | File buatan container muncul di Windows |
| 4 | Laptop lain bisa memasangnya sendiri |
| 5 | Siap dipakai tim |

**Urutan dan ketergantungan:**

```text
Tahap 0 ──► Tahap 1 ──► Tahap 2 ──► Tahap 3 ──► Tahap 5
                   └──────────► Tahap 4 ───────────┘
```

Tahap 4 hanya bergantung pada tahap 1. Jika laptop tim datang lebih cepat, kerjakan sebelum tahap 2 dan 3.

## 2. Paket NuGet

Versi diperiksa di nuget.org pada 25 Desember 2026 (Lepo.i18n pada 26 Desember 2026).

### Disarankan

| Paket | Versi | Untuk | Mengapa membantu | Dipakai di |
| --- | --- | --- | --- | --- |
| [SSH.NET](https://www.nuget.org/packages/SSH.NET) | 2026.0.1 | Perintah latar | Satu koneksi dipakai berulang, tanpa login lagi untuk tiap perintah | Tahap 2, hanya untuk perintah; port tetap lewat `ssh.exe` |
| [Ignore](https://www.nuget.org/packages/Ignore) | 0.2.1 | Membaca pola `.gitignore` | Aturan `.gitignore` rumit dan mudah salah jika ditulis sendiri | Tahap 1, Task 5 |
| [WPF-UI](https://www.nuget.org/packages/WPF-UI) | 4.3.0 | Tampilan Windows 11, tema terang dan gelap | Diminta pengguna 26 Desember 2026, sebelum halaman Siapkan dibuat | Tahap 4, sebelum Task 4.6 |
| [Microsoft.Windows.CsWin32](https://www.nuget.org/packages/Microsoft.Windows.CsWin32) | 0.3.382 | Memanggil fungsi Windows | Deklarasi dibuat otomatis. Hanya dipakai saat build, tidak ikut ke aplikasi | Tahap 1, Task 7 dan 8; Tahap 2 |
| [LTRData.DiscUtils.Iso9660](https://www.nuget.org/packages/LTRData.DiscUtils.Iso9660) | 1.0.93 | Membuat ISO untuk menyiapkan Ubuntu | Memasukkan kunci dan setelan ke VM tanpa admin dan tanpa program tambahan | Tahap 4 |
| [Lepo.i18n](https://www.nuget.org/packages/Lepo.i18n) | 2.1.0 | Menyimpan teks dua bahasa | Pilihan pengguna 26 Desember 2026. Penghubung ke tampilan dibuat sendiri, karena paketnya tidak mengganti teks di jendela yang terbuka | [Rencana tampilan](rencana-tampilan.md), Task 1 |
| [Velopack](https://www.nuget.org/packages/Velopack) | 1.2.161 | Installer dan pembaruan | Menghasilkan `Setup.exe` yang memasang ke folder pengguna tanpa admin, dan bisa membaca rilis GitHub | Tahap 4 |

Semua bisa dipakai di .NET 10 dan berlisensi MIT. Semuanya sudah dipakai.

Catatan:

- **`Ignore`** terakhir dirilis Juli 2024. Paket ini kecil dan dibungkus kelas `GitIgnore`, sehingga mudah diganti jika bermasalah.
- **SSH.NET tidak menggantikan terminal interaktif.** `docker exec -it` tetap memakai `ssh.exe` bawaan Windows, karena warna, tombol panah, dan ukuran jendela sudah ditangani di sana.
- Kunci versi paket di file proyek. Naikkan versi dalam commit tersendiri.

### Tidak perlu

| Paket | Alasan |
| --- | --- |
| Docker.DotNet | Perintah `docker` lewat SSH sudah cukup, dan rilis stabil terakhirnya tahun 2023 |
| YamlDotNet | VM Control tidak perlu memahami isi Compose; Docker yang membacanya |
| Downloader | Satu file yang bisa dilanjutkan cukup dengan `HttpClient` |
| Pembaca tar | Sudah ada di .NET: `System.Formats.Tar` |

CommunityToolkit.Mvvm 8.4.2 yang sudah dipakai adalah versi stabil terbaru.

## 3. Aturan untuk semua tahap

- Berjalan sebagai akun Windows biasa, tanpa admin dan tanpa izin IT.
- Program yang diblokir kebijakan laptop tidak diakali.
- Data developer tidak boleh hilang diam-diam. Jika ragu, simpan dua versi.
- Tidak ada perintah yang berjalan dengan kode lama tanpa pemberitahuan.
- Tidak ada bahasa pemrograman yang diperlakukan khusus.
- Perubahan kode tim hanya lewat GitHub. VM Control tidak mengubah `.git`.
- VM, proyek, dan setelan lama Anda tetap bekerja di setiap tahap.
- `Models`, `Services`, dan `ViewModels` tidak memakai `System.Windows`.
- Hanya paket NuGet di bagian 2 yang ditambahkan.

## 4. Papan kemajuan

Ukuran relatif: K = kecil, S = sedang, B = besar.

### Persiapan

- [x] **P1** (K) Selesaikan dan commit perubahan uji tampilan yang masih terbuka di `tests/`.
- [x] **P2** (K) Commit ketiga dokumen di `docs/`.
- [x] **P3** (K) Buat repo GitHub dan push `main`: selesai 27 Desember 2026. Pastikan tidak ada kunci SSH, `config.json`, atau disk VM di dalamnya.

### Tahap 0: uji coba

- [x] **0A** (S) Terminal, waktu, dan jumlah CPU. *Wajib sebelum tahap 1*
- [x] **0B** (K) Hak akses file. *Wajib sebelum tahap 3*
- [x] **0C** (S) Kunci SSH saat booting pertama. *Wajib sebelum tahap 4*
- [ ] **0D** (K) Laptop baru pertama. *Saat laptopnya datang.* Dilewati dulu atas permintaan pengguna, 25 Desember 2026.
- [x] **0E** (K) SSH.NET. *Wajib sebelum tahap 2.* Perintah lulus, port tidak: lihat [hasilnya](hasil-tahap-0.md).

### Tahap 1: perintah `docker`

- [x] **1.1** (K) Container dari subfolder dikenali
- [x] **1.2** (S) Mengenali proyek dari folder
- [x] **1.3** (S) Memahami argumen Docker
- [x] **1.4** (K) Variabel lingkungan
- [x] **1.5** (B) Aturan salin dan sinkronisasi yang bisa dipercaya
- [x] **1.6** (B) Protokol dan pelayan perintah
- [x] **1.7** (S) Memasang `docker.exe` ke PATH pengguna
- [x] **1.8** (S) Program `docker.exe`
- [x] **1.9** (S) Uji menyeluruh dan dokumentasi

Task 1.1 sampai 1.9 sama dengan Task 1 sampai 9 di rencana tahap 1.

### Tahap 2: port otomatis

- [x] **2.1** (B) Satu koneksi SSH untuk semua
- [x] **2.2** (K) Membaca port container
- [x] **2.3** (S) Membuka port dan menjelaskan bentrok
- [x] **2.4** (S) Bereaksi langsung saat container berubah
- [ ] **2.5** (K) Tampilan port. Kodenya selesai, sisa uji manual dengan proyek nyata

### Tahap 3: sinkronisasi dua arah

- [x] **3.1** (S) Hak akses folder proyek
- [x] **3.2** (S) Keputusan sinkronisasi
- [x] **3.3** (B) Mengambil file dari VM
- [x] **3.4** (S) Folder konflik dan pemulihan
- [x] **3.5** (S) Mendeteksi perubahan di VM
- [x] **3.6** (S) Sambungkan ke perintah `docker`
- [x] **3.7** (K) Folder dependensi untuk IDE
- [ ] **3.8** (S) Uji acak anti-kehilangan data. Tesnya lulus, sisa masa percobaan di proyek nyata

### Tahap 4: penyiapan dan rilis

- [x] **4.1** (S) Pemeriksaan laptop
- [x] **4.2** (S) Unduhan yang bisa dilanjutkan
- [x] **4.3** (S) Identitas dan ISO penyiapan
- [x] **4.4** (S) Argumen QEMU untuk VM baru
- [x] **4.5** (B) Rangkaian penyiapan
- [x] **4.6** (S) Halaman Siapkan, lewat Task 11 di [rencana-tampilan.md](rencana-tampilan.md)
- [ ] **4.7** (S) Installer. Sudah dibuat dan diuji di laptop ini, sisa uji di laptop baru
- [x] **4.8** (K) Pembaruan aplikasi: selesai, alamat halaman rilisnya sudah diisi

### Tahap 5: final

- [x] **5.1** (K) Aplikasi benar-benar kosong
- [ ] **5.2** (S) Halaman Panduan. Sudah dibuat lewat Task 14 di [rencana-tampilan.md](rencana-tampilan.md), tinggal dibaca satu orang yang belum mengenal aplikasi ini
- [x] **5.3** (K) Pesan kesalahan
- [x] **5.4** (K) Laporan diagnosa
- [x] **5.5** (K) Siap sejak laptop dinyalakan
- [ ] **5.6** (S) Pengujian akhir. Bagian yang bisa diuji di laptop ini lulus, sisa uji di laptop baru
- [ ] **5.8** (S) Pengingat versi besar. Sudah dibuat, sisa uji dengan rilis sungguhan: lihat [rencana-pembaruan.md](rencana-pembaruan.md)
- [x] **5.10** (K) Pilihan simpan atau hapus data saat aplikasi dicopot
- [x] **5.9** (B) Jumlah proyek, port otomatis, dan koneksi proyek: lihat [rencana-proyek-dan-port.md](rencana-proyek-dan-port.md)
- [ ] **5.7** (K) Rilis 3.0.0. Sudah terbit, tinggal dipasang dari sana di satu laptop

---

## 5. Tahap 0 dan 1

Langkah rincinya ada di [rencana-tahap-0-dan-1.md](rencana-tahap-0-dan-1.md). Yang ditambahkan di sini hanya uji 0E.

### Task 0E: SSH.NET

- [x] Buat program konsol sementara di luar repo dengan paket SSH.NET dan kunci VM yang ada.
- [x] Ukur 20 perintah `true` lewat `ssh.exe`, lalu lewat satu koneksi SSH.NET.
- [x] Buka satu port lewat `ForwardedPortLocal`, lalu kirim 24 permintaan HTTP bersamaan.
- [x] Putuskan jaringan VM sebentar (ditiru di perantara lokal), lalu pastikan putusnya terdeteksi dan sambungan bisa dibuat ulang.
- [x] Catat hasilnya di `docs/hasil-tahap-0.md`.

**Lulus jika** SSH.NET lebih cepat, semua 24 permintaan berhasil, dan pemutusan terdeteksi. **Jika gagal,** lewati Task 2.1 dan tetap gunakan `ssh.exe`; task lain di tahap 2 tidak berubah.

**Hasil:** perintah lulus, port tidak. Diputuskan: SSH.NET hanya untuk perintah latar, sedangkan port, log, dan terminal tetap lewat `ssh.exe`.

---

## 6. Tahap 2: port otomatis

**Selesai jika** proyek yang belum pernah diatur portnya bisa dibuka di `http://localhost:<port>` segera setelah `docker compose up -d`.

### Task 2.1: Satu koneksi SSH untuk semua

**File:** buat `src/Services/SshConnection.cs`; ubah `src/Services/SshClient.cs`, `src/Services/LogStream.cs`

```csharp
public class SshConnection : IDisposable
{
    public Task<CmdResult> Run(string command, int timeoutSec, Action<string> onLine, CancellationToken ct);
}
```

- Port tetap lewat `ssh.exe` sesuai hasil 0E, jadi `Forward` tidak dibuat. Log langsung juga tetap lewat `ssh.exe`, karena VM mengenali putusnya dari stdin yang ditutup.
- `SshClient.Run` dan `Stream` mempertahankan bentuknya yang sekarang, sehingga service lain tidak berubah.
- Terminal interaktif dan pengiriman tar tetap memakai `ssh.exe`.
- Sidik kunci server disimpan saat pertama tersambung. Jika kemudian berbeda, koneksi ditolak dengan pesan jelas.
- Perintah yang terputus di tengah jalan **tidak** diulang otomatis, karena mungkin sudah berjalan.

- [x] Tes: kode keluar, stdout dan stderr terpisah, pembatalan menghentikan proses di VM, sambungan pulih setelah putus (ditiru di perantara lokal), kunci server yang berubah ditolak.
- [x] Semua bagian `-TestVm` yang sudah ada tetap lulus tanpa diubah.
- [x] Commit: `Pakai satu koneksi SSH untuk perintah latar`

### Task 2.2: Membaca port container

**File:** buat `src/Services/DockerPorts.cs`

```csharp
public record PublishedPort(string Host, int Port, int Inner); // Inner: port di dalam container
public static List<PublishedPort> DockerPorts.Parse(string ports); // kolom Ports dari docker ps
```

- [x] Tes dengan kasus berikut:

| Masukan | Hasil |
| --- | --- |
| `0.0.0.0:8000->80/tcp, [::]:8000->80/tcp` | `127.0.0.1:8000`, satu kali |
| `127.0.0.1:5432->5432/tcp` | `127.0.0.1:5432` |
| `0.0.0.0:3000-3002->3000-3002/tcp` | 3000, 3001, 3002 |
| `80/tcp` | kosong, karena tidak dipublikasikan |
| `0.0.0.0:53->53/udp` | kosong |

- [x] Commit: `Baca port yang dipublikasikan container`

### Task 2.3: Membuka port dan menjelaskan bentrok

**File:** buat `src/Services/PortOwner.cs`; ubah `src/Services/TunnelService.cs`, `src/ViewModels/AppState.cs`

```csharp
public static string PortOwner.Find(int port);              // nama program, atau null
public record PortState(int Port, bool Open, string Problem);
public List<PortState> TunnelService.Ensure(IEnumerable<PublishedPort> wanted);
```

- Buka di `127.0.0.1` dan `::1`. Kegagalan `::1` saja bukan kesalahan.
- Hapus daftar tetap 8000, 5173, dan 8080. Port yang diisi manual di proyek lama tetap dibuka.
- Port di bawah 1024, misalnya 80, boleh dicoba. Port milik VM Control sendiri dikecualikan.
- Jangan pernah membuka port di `0.0.0.0`.

- [x] Tes: port yang dipakai program lain menyebut nama programnya; port yang ditolak Windows tanpa pemilik mendapat pesan tersendiri; port ditutup saat container berhenti; `http://localhost:<port>` dan `http://127.0.0.1:<port>` sama-sama terbuka.
- [x] Commit: `Buka port container secara otomatis`

### Task 2.4: Bereaksi langsung saat container berubah

**File:** buat `src/Services/DockerEvents.cs`; ubah `src/ViewModels/AppState.cs`, `src/ViewModels/CliHost.cs`

- Dengarkan `docker events` untuk container `start` dan `die`. Kumpulkan kejadian selama 500 ms, lalu perbarui status sekali.
- Pengecekan berkala yang ada tetap menjadi cadangan.
- Setelah `up`, `start`, `restart`, dan `run`, `docker.exe` menunggu port terbuka paling lama 5 detik, lalu menampilkan alamatnya. Kode keluar tidak terpengaruh.

- [x] Tes: `up -d` menampilkan alamat di stderr; container yang mati sendiri terlihat di aplikasi tanpa menunggu 10 detik; banyak kejadian sekaligus hanya memicu satu pembaruan.
- [x] Commit: `Tampilkan alamat aplikasi setelah docker compose up`

### Task 2.5: Tampilan port

**File:** ubah `src/ViewModels/ProjectsViewModel.cs`, `src/Views/ProjectsPage.xaml`, `src/Views/ProjectWindow.xaml`

- Tombol browser hanya untuk port yang menjawab HTTP atau HTTPS. Port lain tampil sebagai teks yang bisa disalin, misalnya `localhost:5432`.
- Isian alamat dan port di jendela Ubah proyek menjadi opsional, dengan keterangan bahwa port dikenali otomatis.

- [x] Tes: port database tidak mendapat tombol browser; masalah port tampil di samping proyeknya.
- [x] Perbarui README.
- [ ] Uji manual dengan proyek nyata, setelah versi ini dipasang.
- [x] Commit: `Tampilkan port yang dikenali otomatis`

---

## 7. Tahap 3: sinkronisasi dua arah

Tahap paling berisiko, karena menulis ke folder kerja developer. **Kerjakan berurutan, dan uji dulu pada salinan proyek, bukan proyek asli.** Aktifkan lewat setelan per proyek sampai Task 3.8 lulus.

**Selesai jika** semua baris tabel 5.3 di rancangan lulus tes, dan uji acak tidak pernah kehilangan data.

### Task 3.1: Hak akses folder proyek

**File:** ubah `src/Services/ProjectSync.cs`, `src/Services/TarWriter.cs`

Terapkan kombinasi yang dipilih di uji 0B, hanya di dalam folder proyek VM.

- [x] Tes: container dengan user non-root bisa menulis; file milik root bisa diperbarui dari Windows; izin di luar folder proyek tidak berubah.
- [x] Commit: `Izinkan container menulis ke folder proyek`

### Task 3.2: Keputusan sinkronisasi

**File:** buat `src/Services/SyncPlan.cs`; ubah `src/Services/SyncRecord.cs`

```csharp
public enum SyncAction { None, Send, Pull, SendKeepVm, DeleteInVm, RecoverLocal, NeedHash }
public static Dictionary<string, SyncAction> SyncPlan.Decide(
    Dictionary<string, FileEntry> local, Dictionary<string, FileEntry> remote, SyncRecord record);
```

Fungsi ini murni: tidak membaca disk dan tidak menghubungi VM. `NeedHash` berarti kedua sisi berubah dan isinya harus dibandingkan.

- [x] Tes: satu tes untuk tiap baris tabel 5.3; tanpa catatan tidak pernah menghasilkan penghapusan. Batas 2 detik tidak dipakai: uji acak menemukan dua isi berbeda yang dianggap sama. Waktu di tiap sisi dibandingkan tepat, dan tanpa catatan isinya selalu dibandingkan.
- [x] Commit: `Tentukan arah sinkronisasi tiap file`

### Task 3.3: Mengambil file dari VM

**File:** buat `src/Services/VmReader.cs`

```csharp
public Task<List<string>> Pull(ProjectConfig p, IReadOnlyList<string> files, CancellationToken ct); // yang dilewati, beserta alasannya
```

- VM mengirim tar, dibaca dengan `System.Formats.Tar`.
- Tulis ke file sementara di folder yang sama, lalu ganti sekaligus. Samakan waktu ubahnya supaya tidak terkirim balik.
- Lewati dan laporkan: path yang keluar dari proyek, symlink, nama terlarang di Windows (`CON`, `a:b`, akhiran titik), dan dua nama yang hanya berbeda huruf besar-kecil.
- Periksa ulang tepat sebelum mengganti. Jika file Windows berubah sejak keputusan dibuat, batalkan untuk file itu.
- Jangan menulis selama Git sedang bekerja (`GitLock`).

- [x] Tes (VM tiruan): tiap butir di atas; file yang terkunci editor dicoba lagi; `../luar.txt` di dalam tar tidak pernah ditulis.
- [x] Commit: `Ambil file dari VM dengan aman`

### Task 3.4: Folder konflik dan pemulihan

**File:** buat `src/Services/RecoveryStore.cs`

```csharp
public string Save(ProjectConfig p, string relativePath, string sourceFile, string reason);
public void Clean(DateTime now); // hapus yang lebih tua dari 14 hari
```

- Letaknya `%LOCALAPPDATA%\VMControl\pulih\<proyek>\<waktu>\`.
- Penghapusan dari VM ke Windows yang melebihi 100 file atau separuh proyek harus dikonfirmasi. Jawaban tidak berarti file dikirim kembali ke VM.

- [x] Tes: tiap konflik menghasilkan satu cadangan; cadangan gagal ditulis berarti file asli **tidak** diubah; pembersihan hanya menyentuh foldernya sendiri.
- [x] Commit: `Simpan cadangan sebelum menimpa atau menghapus`

### Task 3.5: Mendeteksi perubahan di VM

**File:** buat `src/Services/VmWatcher.cs`

- Pantau dengan inotify langsung dari perl yang sudah ada di VM (bukan `inotifywait`, jadi tidak ada yang dipasang), dengan folder yang diabaikan dikecualikan. Kumpulkan perubahan selama 1 detik.
- Jika koneksi terputus atau antreannya penuh, lakukan perbandingan penuh.
- Jika pemantau tidak bisa berjalan, bandingkan penuh tiap menit dan setelah tiap perintah `docker`.

- [x] Tes: file baru, perubahan, penghapusan, dan folder baru terdeteksi; ribuan file dalam `node_modules` tidak memicu apa pun; tidak ada proses tersisa di VM setelah aplikasi ditutup.
- [x] Commit: `Pantau perubahan file di VM`

### Task 3.6: Sambungkan ke perintah `docker`

**File:** ubah `src/ViewModels/CliHost.cs`, `src/Services/DockerCommandLine.cs`, `src/ViewModels/ProjectsViewModel.cs`, `src/Views/ProjectsPage.xaml`

- Sebelum `docker.exe` keluar, file baru dari VM harus sudah ada di Windows.
- Izinkan `cp` ke Windows, `save -o`, `export -o`, dan `load -i` selama path-nya di dalam proyek.
- Halaman Proyek menampilkan keadaan sinkronisasi, konflik terakhir, dan tombol **Buka folder cadangan**.

- [x] Tes: file yang dibuat `docker compose exec -T uji touch baru.txt` sudah ada di Windows saat perintah kembali; `docker cp uji:/etc/hostname .` berhasil.
- [x] Perbarui dua baris yang sudah terpenuhi di "Batas tahap 1" di README.
- [x] Commit: `Tampilkan file buatan container di Windows`

### Task 3.7: Folder dependensi untuk IDE

- Tombol **Ambil folder dependensi** menampilkan folder yang dilewati `.gitignore` di VM beserta ukurannya, lalu menyalin yang dipilih satu kali.
- Folder itu tetap dikecualikan dari sinkronisasi di kedua arah.

- [x] Tes (VM tiruan): folder tersalin tidak pernah terkirim balik; symlink dilewati dan dilaporkan.
- [x] Commit: `Ambil folder dependensi untuk autocomplete IDE`

### Task 3.8: Uji acak anti-kehilangan data

- Buat tes yang menjalankan ratusan urutan acak: ubah, hapus, ganti nama, dan putus koneksi di kedua sisi. Pakai VM tiruan di memori supaya selesai sekitar satu menit, dan cetak benih acaknya agar kegagalan bisa diulang.
- Aturan yang diperiksa: setiap isi yang pernah ditulis pengguna dan belum ia ganti atau hapus sendiri harus ada di Windows, di VM, atau di folder cadangan.

- [x] Lulus dengan 500 urutan. Pada 26 Desember 2026 juga lulus dengan 5.000 urutan (10 × 500, benih berbeda).
- [x] Jalankan juga satu versi pendek terhadap VM sungguhan.
- [ ] Pakai pada satu proyek nyata selama beberapa hari kerja sebelum menjadikannya bawaan.
- [x] Commit: `Uji sinkronisasi dengan urutan acak`

---

## 8. Tahap 4: penyiapan dan rilis

**Selesai jika** laptop kosong sampai ke "Docker siap dipakai" lewat installer dan satu tombol.

Selama pengembangan, uji di laptop ini memakai `--config` dan `QemuDir` terpisah serta port berbeda. **Jangan pernah memakai VM Anda yang sekarang untuk uji penyiapan.**

### Task 4.1: Pemeriksaan laptop

**File:** buat `src/Services/LaptopCheck.cs`

```csharp
public record CheckResult(string Name, bool Ok, bool Blocking, string Message);
public Task<List<CheckResult>> LaptopCheck.Run(CancellationToken ct);
```

| Diperiksa | Menghentikan penyiapan? |
| --- | --- |
| Ruang disk minimal 40 GB | Ya |
| `ssh.exe` dan `ssh-keygen.exe` bawaan Windows | Ya |
| `qemu-system-x86_64.exe --version` bisa dijalankan | Ya, dengan pesan aslinya |
| Situs unduhan Ubuntu dan Docker terjangkau | Ya |
| RAM di bawah 16 GB | Tidak, hanya peringatan |

- [x] Tes: tiap kegagalan menghasilkan pesan berisi apa yang terjadi dan apa yang harus dilakukan, tanpa menyarankan menghubungi IT.
- [x] Commit: `Periksa laptop sebelum penyiapan`

### Task 4.2: Unduhan yang bisa dilanjutkan

**File:** buat `src/Services/ComponentDownload.cs`

```csharp
public Task<string> Get(Uri url, string sha256, string cacheDir, IProgress<(long Done, long Total)> progress, CancellationToken ct);
```

- Pakai `HttpClient` dengan header `Range` dan proxy Windows. Nama file sementara berakhiran `.sebagian`.
- Alamat, versi, dan hash image Ubuntu ditulis di satu tempat dalam kode.

- [x] Tes dengan server lokal: lanjut setelah terputus; server tanpa dukungan `Range` mengulang dari awal; hash salah menghapus file dan memberi pesan; file di cache dengan hash benar tidak diunduh lagi.
- [x] Commit: `Unduh komponen dengan pemeriksaan hash`

### Task 4.3: Identitas dan ISO penyiapan

**File:** buat `src/Services/VmIdentity.cs`, `src/Services/SeedIso.cs`

```csharp
public Task<string> VmIdentity.Create(string keyPath);     // kunci publik; tidak pernah menimpa kunci yang ada
public static void SeedIso.Write(string path, SeedOptions o);
public record SeedOptions(string InstanceId, string User, string PublicKey, string Proxy, IReadOnlyList<string> CaCertificates);
```

- ISO berlabel `CIDATA` berisi `user-data` dan `meta-data`, dibuat dengan `CDBuilder`.
- `user-data` membuat akun `dev` tanpa password dengan `sudo` dan grup `docker`, mematikan login password SSH, dan menaruh skrip pemasangan Docker dan Compose dari repositori resmi. Skripnya dijalankan di Task 4.5. `inotify-tools` tidak perlu, karena pemantau memakai perl bawaan Ubuntu.
- File kunci pribadi hanya bisa dibaca akun Windows itu.

- [x] Tes: ISO dibaca kembali dan isinya sesuai; dua kali membuat identitas di folder berbeda menghasilkan kunci berbeda; proxy dan sertifikat dengan karakter khusus tidak merusak YAML.
- [x] Commit: `Buat identitas dan ISO penyiapan VM`

### Task 4.4: Argumen QEMU untuk VM baru

**File:** ubah `src/Models/Config.cs`, `src/Services/QemuService.cs`, `src/Services/TunnelService.cs`

- Tambahkan `public bool Extras { get; set; }` ke `AppConfig`: VM ini punya Portainer dan desktop Ubuntu. Setelan lama tanpa isian ini dibaca sebagai `true`, sedangkan penyiapan baru menulis `false`.
- Port SSH dipilih dari yang kosong, mulai 2222. Port 9443 dan 3390 hanya diteruskan jika `Extras` aktif.
- ISO penyiapan dipasang hanya sampai penyiapan selesai.

- [x] Tes: argumen untuk setelan lama **sama persis** dengan sekarang; bagian `basic` pada `-TestVm` tetap lulus.
- [x] Commit: `Dukung VM hasil penyiapan otomatis`

### Task 4.5: Rangkaian penyiapan

**File:** buat `src/Services/SetupService.cs`

```csharp
public enum SetupStep { Check, Download, Disk, Identity, Boot, Install, Verify, Command }
public Task Run(IProgress<(SetupStep Step, string Text)> progress, CancellationToken ct);
public static bool SetupService.Needed(AppConfig config); // true jika disk VM belum ada, atau penyiapannya belum selesai
```

- Tiap langkah memeriksa hasilnya sendiri, sehingga penyiapan yang terputus dilanjutkan dari langkah terakhir.
- Selama belum selesai ada penanda `vm\penyiapan.belum-selesai` di `QemuDir`. Penanda dihapus setelah semua langkah berhasil, dan ISO dihapus paling lambat saat VM dinyalakan berikutnya karena masih dipegang QEMU.
- Langkah Disk menyalin QEMU ke `QemuDir`, lalu menyalin image dan memperbesarnya menjadi 40 GB dengan `qemu-img resize`. QEMU tidak dijalankan dari folder aplikasi, supaya pembaruan aplikasi tidak terhalang VM yang menyala.
- VM memakai paling banyak 4 CPU (hasil uji 0A) dan separuh RAM laptop, paling banyak 12 GB.
- Langkah Boot memakai batas waktu 20 menit, bukan 5 menit seperti Start biasa, dan menampilkan log Ubuntu.
- Langkah Install memasang Docker lewat SSH, bukan `runcmd` cloud-init, supaya kemajuannya terlihat dan pemasangan yang terputus bisa dilanjutkan.
- Proxy Windows dan sertifikat perusahaan yang dipercaya laptop diteruskan ke VM.
- Langkah Verify menjalankan `docker info` dan container `hello-world`.
- Langkah Command mengaktifkan perintah `docker` di PATH pengguna.
- **Disk VM yang sudah ada tidak pernah ditimpa.**

- [x] Tes: menghentikan aplikasi di tiap langkah lalu mengulang tetap berhasil; `Needed` bernilai `false` pada pemasangan Anda sekarang.
- [x] Uji penuh dengan folder terpisah, dari unduhan sampai `docker compose up -d`.
- [x] Commit: `Siapkan VM secara otomatis`

**Hasil uji penuh, 26 Desember 2026,** di VM uji terpisah pada laptop ini (port 2299, 4 CPU, RAM 12 GB):

| Yang diuji | Hasil |
| --- | --- |
| Dihentikan di tengah unduhan, lalu dilanjutkan | lulus (putaran pertama) |
| VM mati paksa saat booting pertama dan saat memasang Docker | dilanjutkan sampai selesai |
| Dibatalkan saat pemasangan dilanjutkan | dilanjutkan sampai selesai |
| Lama penyiapan, termasuk semua gangguan itu | 535 sampai 729 detik dalam tiga putaran |
| Yang terpasang | Docker 29.10.2 dan Compose 5.8.1, tanpa image atau container |
| `docker compose up -d`, lalu VM dimatikan dan dinyalakan tanpa ISO | halaman menjawab, container berjalan lagi sendiri |

- Dua putaran pertama melaporkan satu kegagalan pada `docker compose up -d`. Penyebabnya tes itu sendiri: pesan kemajuan Compose tercetak setelah jawaban yang dicari. Tesnya diperbaiki dan seluruh uji diulang.
- Tanpa gangguan belum diukur. Proxy dan sertifikat perusahaan baru diuji lewat tes unit, karena laptop ini tidak memakainya.
- Kernel VM kadang panic saat booting (`IO-APIC + timer doesn't work`). VM Control mencoba lagi sampai tiga kali.

### Task 4.6: Halaman Siapkan

**File:** buat `src/ViewModels/SetupViewModel.cs`, `src/Views/SetupPage.xaml`; ubah `src/ViewModels/MainViewModel.cs`, `src/Views/MainWindow.xaml`

- Hanya tampil jika `SetupService.Needed`. Isinya penjelasan singkat, satu tombol **Siapkan**, dan kemajuan tiap langkah.
- Tidak ada pertanyaan tentang QEMU, OS, SSH, atau jaringan.
- Halaman terakhir: "Docker siap dipakai. Buka terminal baru di folder proyek, lalu jalankan docker compose up -d."

- [x] Tes: urutan tampilan untuk berhasil, gagal, dibatalkan, dan dilanjutkan.
- [x] Commit: `Tambah halaman Siapkan`

### Task 4.7: Installer

**File:** ubah `src/VmControl.csproj`, `src/Program.cs`, `build.ps1`; buat `.config/dotnet-tools.json`

- `VelopackApp.Build().Run()` menjadi baris pertama `Main`. Alat `vpk` dipasang sebagai alat lokal proyek, tanpa admin.
- **`packId` harus `VMControlApp`, bukan `VMControl`.** Velopack memasang ke `%LOCALAPPDATA%\<packId>`, sedangkan `%LOCALAPPDATA%\VMControl` sudah berisi setelan pengguna. Nama yang sama bisa membuat setelan ikut terhapus saat aplikasi dicopot.
- `.\build.ps1 -Pack` menghasilkan `Setup.exe` berisi VM Control, QEMU portable, dan lisensinya. Cantumkan versi dan alamat sumber QEMU, karena lisensinya GPL.
- Pembuatan paket gagal jika isinya memuat `*.qcow2`, `id_ed25519*`, `known_hosts`, atau `config.json`.
- Saat dicopot: lepaskan `docker` dari PATH dan hapus shortcut Startup. VM dan proyek dibiarkan.

- [x] Uji: pasang, jalankan, copot, lalu pasang lagi. Setelan, VM, dan proyek harus tetap ada.
- [ ] Uji hasil unduhan browser di laptop baru (0D).
- [x] Commit: `Buat installer tanpa admin`

Hasil 27 Desember 2026, di laptop ini dengan nama, folder, dan setelan terpisah:

- `Setup.exe` berukuran 128 MB. Memasang tanpa admin sekitar 18 detik, dan bisa dicopot saat aplikasinya terbuka.
- QEMU dipangkas dari 1,2 GB menjadi 114 file. `installer/qemu.sha256` dibuat dari `qemu-w64-setup-20261218.exe`, yang hash-nya cocok dengan situs resminya. `SDL3.dll` tidak terlihat di daftar impor tetapi wajib ada, jadi `-Pack` mencoba menjalankan QEMU di dalam paket.
- Penyiapan dari disk kosong sampai `docker compose up -d` memakai QEMU hasil pangkasan itu berhasil dalam 12 menit, termasuk dua kali mati paksa dan satu kali batal. Image Ubuntu diambil dari cache.
- Pencopotan hanya melepas `docker` dan shortcut Startup yang memakai aplikasi itu. Salinan VM Control lain di laptop yang sama tidak terganggu.
- Installer belum bertanda tangan digital, jadi Windows bisa menampilkan peringatan saat pertama kali dibuka.

### Task 4.8: Pembaruan aplikasi

**File:** buat `src/Services/AppRelease.cs`; ubah `src/ViewModels/SettingsViewModel.cs`, `src/Views/SettingsPage.xaml`

- Repo atau halaman rilis **publik**: aplikasi memeriksa versi baru lewat `GithubSource` tanpa token, dan memasangnya setelah pengguna setuju.
- Repo **privat**: cukup tombol **Buka halaman rilis**, lalu jalankan `Setup.exe` baru. Token GitHub tidak ditanam di aplikasi, karena bisa diambil siapa pun yang memilikinya.
- Pembaruan tidak dipasang selama ada perintah terminal atau pekerjaan yang berjalan. VM tetap menyala.

- [x] Uji: perbarui dari versi uji lama ke versi baru saat VM menyala.
- [x] Commit: `Tambah pembaruan aplikasi`
- [x] Isi `ReleasesUrl` setelah repo GitHub ada.

Yang dibuat 27 Desember 2026 adalah cara repo privat, dan itu juga berjalan di repo publik yang kemudian dipilih. Pembaruan dari 2.0.0 ke 2.0.1 diuji dengan aplikasi terbuka: installer menampilkan dialog **Update** berbahasa Inggris, menutup aplikasi lama, dan memasang versi baru dalam 18 detik. Setelannya tetap, dan VM yang menyala tidak terganggu.

Installer tidak memeriksa apakah ada pekerjaan yang berjalan, jadi petunjuk di Setelan meminta pengguna menunggu dulu.

---

## 9. Tahap 5: final

### Task 5.1: Aplikasi benar-benar kosong

- `AppConfig` baru: tanpa proyek, `DockerTunnel` mati, tanpa pengecualian Laravel, `Extras` mati.
- Proyek yang ditambahkan lewat tombol **Tambah** memakai aturan yang sama dengan pengenalan otomatis.
- Tombol Portainer dan desktop Ubuntu tersembunyi jika `Extras` mati.

- [x] Tes: setelan baru sesuai daftar ini; setelan lama terbaca tanpa perubahan.
- [x] Commit: `Mulai tanpa setelan khusus`

Yang ditambahkan saat dikerjakan, 27 Desember 2026:

- Tombol **Tambah** menolak folder yang terlalu luas, misalnya `C:\Users`, sama seperti pengenalan otomatis.
- Nama akun dan path folder pembangun tidak lagi tertanam di program. Pembuatan installer gagal jika path itu ditemukan.

### Task 5.2: Halaman Panduan

**File:** buat `src/Views/GuidePage.xaml`; ubah `src/Views/MainWindow.xaml`

Isi, dengan bahasa untuk orang yang baru menerima laptop:

1. Apa yang berbeda di laptop ini, dan mengapa Docker Desktop serta WSL tidak dipakai.
2. Mulai bekerja: buka terminal, `docker compose up -d`, buka browser.
3. Bekerja dengan GitHub: setelah `pull`, kapan memakai `--build`, serta migrasi database.
4. Contoh `.gitattributes` dengan tombol **Salin**: `*.sh text eol=lf`.
5. Yang tetap berbeda: kecepatan, `host.docker.internal`, UDP, dan folder dependensi.
6. Masalah umum: port terpakai, VM gagal menyala, disk penuh, dan cara membuat laporan diagnosa.

- [ ] Minta satu orang yang belum mengenal aplikasi ini membacanya, lalu perbaiki bagian yang ia tanyakan.
- [x] Setelah laporan diagnosa dibuat, sebutkan caranya di **Masalah umum**.
- [x] Commit: `Tambah halaman Panduan`

### Task 5.3: Pesan kesalahan

- [x] Kumpulkan semua pesan `throw`, `fail`, dan `Notify`. Tiap pesan harus menyebut apa yang terjadi dan apa yang harus dilakukan.
- [x] Hilangkan istilah QEMU, SSH, dan tunnel dari pesan harian. Rinciannya tetap ada di log.
- [x] Commit: `Perjelas pesan kesalahan`

Yang ditambahkan saat dikerjakan, 27 Desember 2026:

- Rincian teknis, misalnya pesan asli dari SSH, tertulis di **Lanjutan** > **VM** > **Aktivitas** dengan awalan "Rincian:".
- Satu-satunya pengecualian istilah adalah "OpenSSH Client", karena itu nama fiturnya di Setelan Windows.
- Pesan asli dari Docker dan program di VM tetap ditampilkan apa adanya.
- File pengaturan yang rusak dijelaskan, dan tidak pernah ditimpa.
- Perintah yang dikirim tepat setelah koneksi VM putus tidak lagi memakai koneksi yang sudah mati (commit terpisah).
- `Tests.exe pesan` menolak pesan baru yang memakai istilah itu atau tidak menyebut tindakan.

### Task 5.4: Laporan diagnosa

- Satu tombol membuat zip berisi versi, hasil pemeriksaan laptop, status VM, dan log aplikasi serta booting.
- Tidak pernah berisi kode proyek, `.env`, kunci, atau hasil `docker login`. Nama variabel rahasia disamarkan dengan `DockerInfo.MaskText`.
- Pengguna melihat daftar isinya sebelum menyimpan. Aplikasi tidak mengirimnya ke mana pun.

- [x] Tes: zip dari data uji yang memuat rahasia tidak mengandung rahasia itu.
- [x] Commit: `Tambah laporan diagnosa`

Tombolnya **Buat laporan diagnosa** di halaman Panduan, karena halaman itu bisa dibuka juga sebelum Docker disiapkan. Keluaran perintah tidak ikut sama sekali, karena bisa memuat kode dan isi `.env`. Nilai dari `.env` tiap proyek dicari di semua file laporan dan disamarkan. Nama akun Windows diganti `%USERPROFILE%`.

### Task 5.5: Siap sejak laptop dinyalakan

- Setelan **Nyalakan VM saat masuk Windows**, supaya perintah pertama tidak menunggu booting. Bawaan ditentukan dari waktu booting pada uji 0A.
- Jumlah CPU dan RAM bawaan memakai hasil uji 0A.

- [x] Tes: VM menyala di latar, dan perintah `docker` yang diketik saat booting menunggu, bukan gagal.
- [x] Commit: `Nyalakan Docker saat masuk Windows`

Pilihannya bernama **Nyalakan Docker saat masuk Windows**. Bawaannya menyala untuk pemasangan baru, dan bisa dimatikan di akhir penyiapan. Untuk setelan lama bawaannya mati. Di VM uji terpisah, 27 Desember 2026, perintah yang diketik saat booting menunggu 54 detik lalu berjalan.

### Task 5.6: Pengujian akhir

Di laptop baru, dengan akun yang diterima developer:

- [ ] Dari menjalankan installer sampai "Docker siap dipakai", tanpa pertanyaan teknis dan tanpa permintaan admin.
- [ ] Tiga proyek dari GitHub dengan bahasa berbeda berjalan dengan `docker compose up -d` dan terbuka di `localhost`. Salah satunya memakai database.
- [ ] Perubahan kode di IDE terlihat di browser.
- [ ] File buatan `docker compose exec` muncul di Windows.
- [ ] `git pull` dan pindah branch membuat isi VM sama dengan Windows, termasuk file yang dihapus.
- [ ] File yang diubah di dua sisi tidak hilang.
- [ ] Perintah yang gagal mengembalikan kode keluar yang benar.
- [ ] Penyiapan yang diputus di tengah jalan bisa dilanjutkan.
- [ ] Kunci SSH dua laptop berbeda.
- [ ] Laptop dimatikan paksa saat container berjalan: VM menyala lagi dan datanya masih ada.
- [ ] Seorang developer baru berhasil hanya dengan membaca Panduan.

Yang sudah dibuktikan tes di laptop pengembangan, 27 Desember 2026. Daftar di atas baru dicentang setelah diulang di laptop baru.

| Butir | Bukti | Bagian tes |
| --- | --- | --- |
| Penyiapan dari nol | 814 detik, termasuk dua kali dimatikan paksa dan satu kali dibatalkan | `siap` |
| Perubahan file terlihat di container | Lulus | `cli` |
| File buatan `exec` muncul di Windows | Lulus | `cli` |
| `git pull` dan pindah branch | Lulus dengan Git sungguhan, termasuk file yang dihapus | `sync` |
| File yang diubah di dua sisi | Lulus, versi VM dicadangkan | `sync` |
| Kode keluar | Lulus, juga untuk perintah yang gagal | `cli` |
| Penyiapan yang terputus | Lulus di setiap tahap | `siap` dan tes tanpa VM |
| Kunci SSH berbeda | Lulus untuk dua folder terpisah | tes tanpa VM |
| Dimatikan paksa | VM uji dimatikan paksa, lalu menyala lagi dengan data utuh | `siap` |

Belum ada buktinya: installer tanpa permintaan admin di laptop baru, tiga proyek GitHub dengan bahasa berbeda, dan developer yang hanya membaca Panduan.

### Task 5.8: Pengingat versi besar

Dikerjakan sebelum 5.7, supaya pengguna 3.0.0 sudah bisa diingatkan. Rinciannya di [rencana-pembaruan.md](rencana-pembaruan.md).

- [x] Pilih tempat `versi.json`: satu repo publik.
- [x] Kerjakan Task 1 sampai 4 di rencana itu.
- [ ] Pasang versi uji 2.9.0 dengan nama lain setelah 3.0.0 terbit, lalu pastikan pengingatnya muncul.

### Task 5.10: Pilihan data saat dicopot

Diminta 27 Desember 2026.

- Setelah aplikasi dicopot muncul pertanyaan: **Simpan data** (bawaan, juga jika jendelanya ditutup) atau **Hapus semua data**. Hapus ditanyakan sekali lagi.
- Yang dihapus hanya file buatan VM Control: setelan, disk VM, kunci, QEMU, cache, dan folder pemulihan. Folder proyek, file lain di folder yang sama, dan isi tautan tidak disentuh.
- Pertanyaan tidak muncul jika VM Control lain di laptop itu memakai data yang sama.
- Jika data disimpan, Docker dimatikan dengan rapi.

- [x] Tes: simpan, ragu di pertanyaan kedua, hapus, file terkunci, tautan folder, dan file milik pengguna.
- [x] Uji sungguhan dengan installer bernama lain dan data tiruan: pasang, copot, lalu tekan tiap pilihan.
- [x] Commit: `Tawarkan simpan atau hapus data saat dicopot`

Belum diuji: mencopot saat VM sungguhan menyala.

### Task 5.7: Rilis 3.0.0

- [x] Ubah versi menjadi 3.0.0, karena cara memakai aplikasinya berubah dari 2.0.0.
- [x] Tulis catatan rilis: isi, batasan, dan cara memperbarui dari versi lama. Lihat [rilis/3.0.0.md](rilis/3.0.0.md).
- [x] Jalankan `-Test`, `-TestVm`, dan `-TestUi`, lalu buat paketnya. Semua bagian lulus 27 Desember 2026.
- [x] Periksa isi paket sekali lagi, terutama tidak ada kunci atau disk VM Anda: 116 file, tidak ada temuan.
- [x] Terbitkan lewat alur **Rilis** di GitHub (`vmc-3.0.0`). Installer yang diunduh dari sana cocok dengan SHA-256-nya, isinya 123 file tanpa temuan, dan programnya terbuka dengan setelan kosong.
- [ ] Pasang dari sana di satu laptop sebagai pemeriksaan terakhir.

---

## 10. Setelah final

Tidak diperlukan untuk mencapai tujuan. Pilih hanya jika tim benar-benar membutuhkannya:

- Ekstensi Docker di IDE, lewat named pipe `docker_engine`
- Menidurkan VM supaya tidak perlu booting
- Backup database per proyek
- Ekspor dan impor VM
- Alamat `nama-proyek.localhost`

## 11. Yang bisa mengubah rencana ini

| Kejadian | Akibatnya |
| --- | --- |
| Laptop baru memblokir program dari folder pengguna | Berhenti dan tinjau ulang seluruh pendekatan |
| Sinkronisasi dua arah tidak cukup aman | Batasi menjadi tombol **Ambil dari VM** yang dijalankan manual |
| Repo GitHub publik, dipilih 27 Desember 2026 | Pembaruan aplikasi dilakukan manual |

Dua kemungkinan lain sudah terjawab: uji terminal 0A lulus, dan SSH.NET dipakai hanya untuk perintah latar.

Rincian tahap 2 sampai 5 ditulis sebelum tahap sebelumnya selesai. Baca ulang bagian tahapnya sebelum mulai, lalu sesuaikan dengan hasil yang sudah ada.
