# VM Control

Aplikasi desktop Windows untuk mengendalikan VM Ubuntu (QEMU) dan proyek Docker di dalamnya.
Berjalan sebagai akun Windows biasa. Akses root hanya berlaku di dalam VM.

## Halaman

| Menu | Isi |
| --- | --- |
| Proyek | Daftar proyek dan container-nya. Pilih salah satu untuk melihat Log, Info, dan Pemakaian (CPU, RAM) serta tombol kendalinya |
| Panduan | Cara mulai bekerja, perintah harian, GitHub, yang berbeda di laptop ini, dan masalah umum |
| Setelan | CPU, RAM, disk, bahasa, notifikasi, akses Docker, snapshot disk, dan versi aplikasi |
| Lanjutan, VM | Status VM, beban CPU, terminal, aktivitas, log booting dan log Ubuntu. Tombol Portainer dan desktop Ubuntu hanya ada jika VM-nya memilikinya |
| Lanjutan, Konsol | Jalankan perintah di VM, bisa sebagai root |
| Lanjutan, Sistem | Layanan Ubuntu, pembaruan paket, dan pembersihan cache Docker |

**Lanjutan** tertutup setiap kali aplikasi dibuka.

Keadaan Docker selalu tampil di atas, dengan satu tombol jika ada yang perlu dilakukan: **Nyalakan**, **Lihat**, atau **Nyalakan ulang**. Menu **⋯** di sebelahnya berisi **Matikan** dan **Nyalakan ulang**.

Di halaman Proyek:

- Memilih proyek menampilkan log gabungan semua container-nya. Memilih container menampilkan log container itu saja.
- Tombolnya mengikuti keadaan proyek: **Jalankan** jika berhenti, lalu **Buka**, **Stop**, dan **Restart** setelah berjalan. Jika Docker mati, satu tombol menyalakannya sekaligus menjalankan proyek itu.
- Perintah lain ada di menu **⋯** di sampingnya: Terminal, Build ulang, Sinkronkan sekarang, Ubah proyek, folder dependensi dan cadangan, serta yang berisiko (merah). Tombol redup menyebut alasannya saat ditunjuk.
- Tombol port, misalnya `:8000`, hanya muncul di sebelah proyek yang sedang berjalan, dan hanya untuk port yang menjawab sebagai halaman web. Port lain, misalnya database, tampil di atas tab Log dan bisa disalin.
- Tanda `!` merah berarti ada port yang tidak bisa dibuka, misalnya karena dipakai program lain. Penjelasannya ada di panel kanan. Jika lebih dari satu, tekan **Lihat**.
- Log berhenti mengikuti saat Anda menggulir ke atas, dan mengikuti lagi saat kembali ke bawah.
- Password dan kunci di tab Info disamarkan berdasarkan nama variabelnya. Isi log tidak disamarkan.
- Warna: hijau berjalan, kuning disiapkan atau bermasalah, abu-abu berhenti, merah berhenti karena error.

## Bahasa

Pilih **Indonesia** atau **English** di **Setelan** > **Bahasa**. Bahasa dan pilihan lain di bagian **Umum** langsung dipakai dan disimpan. CPU, RAM, disk, dan akses Docker baru tersimpan setelah menekan **Simpan**. Selama ada pekerjaan yang berjalan, semuanya terkunci.

Pesan `[VM Control]` di terminal memakai bahasa yang sama. Keluaran Docker, log, dan nama container tidak diterjemahkan. Catatan yang sudah tertulis tetap dalam bahasa saat ditulis.

## VM yang dipakai

VM Control memakai VM Ubuntu yang sudah ada di folder QEMU pada `config.json`.

Penyiapan VM baru secara otomatis (unduh Ubuntu, buat disk dan kunci, pasang Docker) ada di halaman **Siapkan**, yang hanya tampil jika disk VM belum ada atau penyiapannya belum selesai. Selama itu, perintah `docker` di terminal ditolak dengan pesan yang menyebut alasannya. Program QEMU-nya dibawa oleh installer, jadi di laptop lain pasang aplikasinya lewat installer. Disk dan kunci yang sudah ada tidak pernah ditimpa.

Rencana dan kemajuannya ada di [docs/peta-jalan.md](docs/peta-jalan.md).

### Akselerasi

VM memakai akselerasi Windows (Windows Hypervisor Platform, WHPX) jika tersedia, tanpa admin. Jika tidak ada, atau VM gagal menyala dengannya, VM berjalan dengan emulasi seperti sebelumnya, hanya lebih lambat. Yang dipakai tertulis di aktivitas saat VM dinyalakan.

Setelah kernel panic atau VM tidak menjawab dengan WHPX, VM Control memakai emulasi dan mencatatnya di `vm\tanpa-akselerasi` di folder QEMU. WHPX dicoba lagi setelah VM Control diperbarui, atau setelah file itu dihapus. Hasil ukurnya ada di [docs/hasil-akselerasi.md](docs/hasil-akselerasi.md).

## Menambah proyek

1. Di halaman Proyek, tekan **Tambah** lalu pilih foldernya, atau seret foldernya ke jendela VM Control. Untuk banyak proyek sekaligus, tekan **Cari proyek** dan pilih folder induknya: folder berisi file compose, paling dalam 3 tingkat, ditampilkan untuk dicentang. Proyek harus punya file Docker Compose. Drive, folder akun, dan folder seperti Documents ditolak, supaya isinya tidak ikut disalin ke VM.
2. Periksa ringkasannya (jumlah file, container, dan port), lalu tekan **Hubungkan dan jalankan**. Port di bagian `ports:` file Compose dibuka otomatis di `localhost`, tanpa diisi manual. Port hanya bisa diakses dari laptop ini, selama VM Control berjalan (boleh tersembunyi di system tray).
3. Dua proyek boleh meminta port yang sama. Yang kedua memakai nomor berikutnya yang kosong, misalnya 8001, dan nomor itu diingat. Port yang dipakai program Windows dialihkan dengan cara yang sama. Tekan **Kembalikan** di halaman proyek jika port aslinya sudah bebas.

File compose dan `.env` Anda tidak diubah: penggantinya ditulis di `~/.vmcontrol/port` di VM. Aplikasi yang menulis portnya sendiri, misalnya Vite, `APP_URL`, atau login Google, tidak tahu nomornya berganti. Untuk proyek itu, centang **Selalu pakai port asli** di **Ubah** > **Pengaturan lain**. `docker run -p` tanpa compose tidak dialihkan.

Perintah yang mengubah data tidak berjalan tanpa diminta. Jika skrip start container menjalankan `php artisan migrate`, `db:seed`, atau `db:wipe`, perintah itu dilewati dan tercatat di log container. Jalankan sendiri saat diperlukan, misalnya `vmc php artisan migrate`. Untuk mengizinkannya lagi, hapus centang **Jangan jalankan migrasi dan seeder Laravel saat container menyala** di **Ubah proyek** > **Pengaturan lain**.

`composer install` dan `npm ci` dari skrip start dilewati jika daftar paketnya tidak berubah. Pemasangan pertama tetap berjalan, lalu diulang hanya jika `composer.json`, `composer.lock`, `package.json`, `package-lock.json`, versi PHP atau Node berubah, atau pemasangan terakhir tidak selesai. Proyek dengan skrip install sendiri, `workspaces`, paket dari folder lokal, atau autoload `classmap` tidak dilewati. Jika isi `vendor` atau `node_modules` rusak, pasang ulang lewat `vmc composer install` atau `vmc npm ci`. Pilihannya ada di tempat yang sama.

Keduanya berlaku setelah container dibuat ulang, untuk layanan yang dibangun dari Dockerfile atau yang perintahnya menyebut `artisan`, `composer`, atau `npm`. Perintah lewat `vmc`, `docker compose exec`, dan `docker compose run` tidak pernah dilewati. File proyek tidak diubah; pelewatnya ada di `~/.vmcontrol/mulai` di VM. Layanan yang Dockerfile-nya menetapkan `PHP_INI_SCAN_DIR` tidak dijaga dari migrasi, dan yang menetapkan `NODE_OPTIONS` tidak dijaga dari `npm ci`, supaya nilainya tidak hilang. Migrasi yang dijalankan aplikasinya sendiri, misalnya Flyway di Spring Boot atau Prisma di Express, tidak dikenali: matikan lewat setelan aplikasinya.

Container bisa memanggil program di Windows lewat `host.docker.internal`, misalnya Xdebug di `host.docker.internal:9003`. Alamat itu ditambahkan ke file pengganti yang sama saat `docker compose` membuat container. Layanan yang sudah menetapkannya sendiri atau memakai `network_mode` dilewati, begitu juga `docker run` tanpa compose. Container lama dibuat ulang satu kali saat `up` berikutnya; volume-nya tetap.

**Alamat aplikasi** dan **Port tambahan** ada di **Ubah proyek** > **Pengaturan lain**, dan boleh kosong. Alamat berguna jika halaman pertamanya bukan `/`, atau jika Anda ingin diberi tahu saat aplikasinya tidak bisa dibuka. Hanya port TCP yang dibuka, paling banyak 40 sekaligus.

## Perintah vmc di terminal Windows

Aktifkan sekali di **Setelan** > **Aktifkan perintah vmc di terminal Windows**, lalu buka terminal baru. Tidak memerlukan admin. Setelah itu VM dipakai seperti komputer kedua dari cmd, PowerShell, VS Code, atau Git Bash. IDE dan terminal tetap di Windows, perintahnya dikerjakan di VM. Pesan di terminal selalu berbahasa Inggris.

**1. Daftarkan folder proyek, sekali**

```powershell
mkdir toko
cd toko
vmc init
vmc ping
```

`vmc init` langsung mendaftarkan foldernya, juga saat VM mati. `vmc ping` memberi tahu apakah folder ini terdaftar dan apakah VM menyala. `vmc --help` menampilkan semua perintah, dan `vmc --version` menampilkan versinya.

Semua perintah `vmc` lain, termasuk `vmc docker` dan `vmc install`, ditolak di folder yang belum terdaftar. Folder juga bisa didaftarkan lewat **Tambah proyek**. Salinan pertama di atas 1 GB atau 50.000 file ditanyakan dulu. Proyek baru didaftarkan dengan sinkronisasi dua arah.

Folder yang pernah terdaftar lalu dilepas dikenali lagi. `vmc init` bertanya apakah folder VM lamanya dipakai lagi, beserta setelan dan database-nya. Jawab `n` untuk mulai dari awal; folder lamanya tidak dihapus.

**2. Pasang alat, sekali untuk semua proyek**

```powershell
vmc install php node
```

Yang dikenal: `php` (dengan Composer), `node` (dengan npm), `java` (dengan Maven), `python` (dengan pip), `go`, `mysql`, `psql`, `redis-cli`, `pnpm`, dan `yarn`. Nama lain dianggap nama paket Ubuntu. Alat yang sudah ada tidak dipasang lagi. Node diambil dari nodejs.org dan dicocokkan dengan hash-nya; yang lain dari Ubuntu. VM hanya punya satu versi tiap alat. Proyek yang butuh versi lain menentukannya di `Dockerfile`. Begitu juga alat untuk proyek dengan file Compose, karena perintahnya berjalan di container.

`vmc langs` menampilkan bahasa pemrograman yang ada di VM dan di container proyek yang sedang berjalan. Tiap program sungguh dijalankan untuk membaca versinya; `broken` berarti programnya ada tetapi gagal berjalan. Perintah ini tidak menyalakan VM atau container, dan tidak memeriksa program di Windows.

**3. Buat proyek, tanpa Docker**

```powershell
vmc composer create-project --no-scripts laravel/laravel .
vmc cp .env.example .env
vmc php artisan key:generate
vmc touch database/database.sqlite
vmc composer require inertiajs/inertia-laravel
vmc npm install vue @inertiajs/vue3
```

`--no-scripts` mencegah Laravel menjalankan migrasi sendiri, jadi `.env`, kunci aplikasi, dan file database dibuat sendiri. Halaman Laravel masih error 500 sampai tabelnya ada. Jika sudah siap membuat tabelnya, jalankan `vmc php artisan migrate`.

Jalankan aplikasinya, masing-masing di satu terminal:

```powershell
vmc php artisan serve
vmc npm run dev
```

Terminal menampilkan alamat yang dibuka di Windows, misalnya `[VM Control] Address: localhost:8000`. Pakai alamat itu: nomornya berbeda dari yang ditulis Laravel jika portnya sudah dipakai program lain.

File buatan perintahnya muncul di Windows, sedangkan `node_modules` dan `vendor` di sebelah `composer.json` tetap di VM, juga di subfolder. Aplikasi yang membuka port dari folder proyek terbuka di `localhost` Windows, dan tombolnya muncul di halaman **Proyek**.

Git tetap dipakai di Windows. Folder `.git` tidak disalin ke VM, jadi `vmc git` ditolak.

**4. Setelah ada file Compose**

```powershell
vmc docker compose up -d
vmc php artisan migrate
```

Setelah `up -d`, layanannya ditampilkan:

```text
[VM Control] Services in toko:
  SERVICE   STATUS    ADDRESS
  app       running   localhost:8000
  vite      running   localhost:5173
  db        running   localhost:3306
```

| Perintah | Dikerjakan di | Jika VM mati | Jika container mati |
| --- | --- | --- | --- |
| `vmc docker ...` | Docker di VM | VM dinyalakan dulu | Seperti Docker biasa |
| `vmc <perintah lain>`, proyek dengan file Compose | Container yang sedang berjalan | Ditolak | Container sementara |
| `vmc <perintah lain>`, proyek tanpa file Compose | VM langsung | VM dinyalakan dulu | - |

- Jika container-nya mati atau belum ada, perintahnya berjalan di container sementara dari image proyek, lalu container itu dihapus. Skrip start dan layanan lain, termasuk database, tidak ikut jalan, dan portnya tidak terbuka di `localhost`. Image yang belum pernah dibuat perlu `vmc docker compose up -d` dulu.
- Di container, perintahnya berjalan di folder yang sama dengan folder terminal, jika folder itu dipasang (`volumes:`). Selain itu, di folder kerja container.
- Layanannya dipilih sendiri: yang berisi kode proyek dan punya programnya. Jika ada beberapa, Anda ditanya sekali. Pakai `vmc -s NAMA perintah` untuk sekali ini, atau `vmc -s NAMA` untuk seterusnya.
- Variabel dari terminal Windows ikut dipakai jika namanya ada di file `.env*` proyek, atau `APP_ENV`, `NODE_ENV`, `CI`, dan `XDEBUG_MODE`. Terminal menampilkan namanya, tanpa nilainya. Yang nilainya sama dengan di `.env` tidak dikirim. Variabel lain dikirim dengan `vmc -e NAMA perintah` atau `vmc -e NAMA=nilai perintah`. `vmc docker` memakai aturan Docker.
- Path absolut Windows di dalam proyek, misalnya `C:\proyek\tests\a.php` atau `--file=C:\proyek\a.xml`, diterjemahkan ke path di container atau VM. Path di luar proyek, dan path proyek yang tidak dipasang ke container, dibiarkan.
- Di Git Bash, path Linux seperti `/etc/hosts` diteruskan apa adanya. Ketik `vmc`, bukan `vmc.exe`.
- Docker dipakai lewat `vmc docker`. Perintah `docker` tanpa `vmc` tidak tersedia, kecuali **Izinkan juga perintah docker tanpa vmc** dicentang, misalnya untuk ekstensi IDE yang memanggil `docker`.
- Agar terbuka di `localhost`, aplikasi di container harus mendengarkan di `0.0.0.0`, bukan `127.0.0.1`, dan portnya ditulis di `ports:`.

Untuk `vmc docker`:

- VM Control terbuka dan VM menyala sendiri jika belum.
- File terbaru dikirim ke VM sebelum perintahnya berjalan. Jika ada file yang gagal dikirim, perintahnya dibatalkan.
- Pesan dari VM Control diawali `[VM Control]`. Sisanya adalah keluaran Docker.
- Setelah `run -d`, alamatnya ditampilkan, misalnya `[VM Control] Address: localhost:8000`.
- Menutup terminal menghentikan perintahnya di VM. Container yang dijalankan dengan `-d` tetap berjalan.
- Path di luar folder proyek, misalnya `-v D:\lain:/x`, ditolak karena tidak ada di VM.

Yang belum bisa:

| Belum ada | Sementara ini |
| --- | --- |
| File buatan container muncul di Windows | Sudah bisa untuk proyek baru. Di proyek lama, nyalakan pilihan dua arah di bawah |
| `docker cp` dari container ke Windows, `save -o`, `export -o` | Ditolak dengan pesan yang jelas, kecuali pilihan yang sama dinyalakan |
| Folder proyek bisa ditulis container non-root | Tergantung image, kecuali pilihan yang sama dinyalakan |

## Sinkronisasi

Proyek baru memakai sinkronisasi dua arah. Bagian ini berlaku untuk proyek lama yang pilihan dua arahnya mati:

- Arahnya hanya dari Windows ke VM. Edit kode di Windows.
- Saat membandingkan semua file, file yang lebih baru di VM tidak ditimpa, kecuali lewat **Ganti file di VM dengan versi Windows** di menu **⋯** proyek.
- File yang Anda simpan di Windows saat aplikasi berjalan langsung menggantikan versi di VM.
- File yang dihapus di Windows ikut dihapus di VM. Tanpa pilihan **Lewati folder yang ada di .gitignore**, itu hanya terjadi jika aplikasi sedang berjalan.
- Dengan pilihan itu, folder yang diabaikan `.gitignore` tidak disalin, sedangkan file seperti `.env` tetap disalin. Pilihan ini menyala untuk semua proyek baru, baik lewat **Tambah** maupun terminal. Proyek lama tidak berubah.
- Isian **Jangan disalin** menerima `nama` (di folder mana pun), `/nama` (hanya di akar proyek), dan `nama@file` (hanya yang bersebelahan dengan file itu, misalnya `vendor@composer.json`).

### Dua arah

Menyala untuk semua proyek baru. Proyek lama tidak berubah; atur lewat **⋯** > **Ubah proyek** > **Pengaturan lain**, pilihan **Ambil juga perubahan dari VM ke folder Windows**.

- File yang dibuat, diubah, atau dihapus container ikut berubah di Windows, dan sudah ada saat perintah dockernya selesai.
- Jika file yang sama berubah di dua sisi, satu versi dipakai dan versi lainnya disimpan di folder cadangan. Buka lewat **⋯** > **Buka folder cadangan**. Isinya dihapus setelah 14 hari.
- Jika banyak file hilang di VM, versi Windows tidak dihapus sebelum Anda menjawab pertanyaannya.
- Tautan (symlink), folder kosong, dan nama yang tidak didukung Windows tidak disamakan.
- Semua pengguna di dalam VM bisa menulis di folder proyek itu, supaya container tanpa root juga bisa.

### Paket untuk IDE

`vendor`, `node_modules`, dan `.venv` disalin otomatis dari VM ke Windows, supaya autocomplete IDE lengkap. Ini berlaku untuk paket di folder proyek, di volume Docker, dan di dalam image (selama container-nya berjalan).

- Arahnya hanya dari VM ke Windows. Pasang paket lewat `vmc composer`, `vmc npm`, dan sejenisnya. Perubahan di folder itu di Windows tidak dikirim ke VM dan bisa tertimpa.
- Dicek setelah perintah `vmc` selesai dan setiap menit. Hanya file yang berubah yang disalin; salinan pertama sekitar 15 detik untuk 10.000 file.
- Paket yang dihapus di VM ikut hilang di Windows. Jika container atau volumenya hilang, salinannya tetap ada.
- Folder itu harus dilewati sinkronisasi kode, lewat `.gitignore` atau **Jangan disalin**. `.venv` yang dibuat di Windows tidak disentuh.
- Tautan folder (dipakai `pnpm`) dibuat sebagai junction. Tautan file, misalnya di `node_modules/.bin`, dilewati.
- Matikan per proyek di **Pengaturan lain**, pilihan **Salin paket dari VM supaya autocomplete IDE lengkap**. Folder lain masih bisa disalin sekali lewat **⋯** > **Ambil folder dependensi**.

## Kapasitas VM

CPU, RAM, dan ukuran disk diatur di **Setelan** > **Kapasitas**, dan berlaku setelah Docker dinyalakan ulang.

- Disk hanya bisa dibesarkan, tidak bisa dikecilkan. Isinya tetap.
- File disk di Windows hanya sebesar yang terpakai, jadi memilih 200 GB tidak langsung memakan 200 GB.
- Mengembalikan snapshot lama ikut mengembalikan ukuran lamanya. Disk dibesarkan lagi saat Docker dinyalakan.

## Perlu diketahui

- Nyalakan VM lewat VM Control, bukan `Ubuntu VM.bat`. Penerus port QEMU yang dipakai skrip itu menolak sebagian koneksi bersamaan, sehingga halaman web bisa gagal dimuat.
- Selama ada proses berjalan, halaman, log, dan terminal tetap bisa dibuka. Yang terkunci hanya tombol yang mengubah sesuatu. **Rincian** di bilah bawah membuka keluarannya, dan **Batal** menghentikannya. Pesan gagal tetap terlihat sampai ditutup atau proses berikutnya dimulai.
- Tombol X hanya menyembunyikan aplikasi ke system tray. Untuk keluar, klik kanan ikonnya. Docker tetap berjalan.
- Akses Docker di `127.0.0.1:2375` tidak memakai password: program apa pun di laptop ini bisa memakainya. Akses ini mati, juga setelah memperbarui dari versi yang dulu menyalakannya. IDE yang memakainya perlu dinyalakan lagi. Atur di **Setelan** > **Lanjutan**.
- Pengaturan dan log ada di `%LOCALAPPDATA%\VMControl`.

## Mengubah aplikasi

Butuh .NET 10 SDK (versinya dikunci di `global.json`). Tanpa admin, SDK dipasang ke `%LOCALAPPDATA%\Microsoft\dotnet` dengan [skrip resmi Microsoft](https://dot.net/v1/dotnet-install.ps1):

```powershell
.\dotnet-install.ps1 -Channel 10.0 -NoPath
```

`build.ps1` menemukan SDK di folder itu sendiri, jadi PATH tidak perlu diubah.

```powershell
.\build.ps1          # membangun dist\VMControl.exe (tutup aplikasinya dulu)
.\build.ps1 -Test    # tes tanpa VM
.\build.ps1 -TestVm  # ditambah tes ke VM yang sedang menyala
.\build.ps1 -TestUi  # membuka aplikasi dan menekan tombolnya, sekitar 4 menit
.\build.ps1 -TestLinks  # tombol yang membuka browser dan Remote Desktop
.\build.ps1 -TestPower  # Matikan, Nyalakan, dan Nyalakan ulang Docker: semua proyek berhenti sekitar 12 menit
.\build.ps1 -Pack    # membuat installer di artifacts\paket\rilis
.\build.ps1 -Format  # merapikan kode sesuai .editorconfig
.\assets\make-icon.ps1  # menggambar ulang logo, lalu jalankan build.ps1
```

| Lokasi | Isi |
| --- | --- |
| `src/Program.cs` | Titik masuk: merangkai semuanya |
| `src/Views/` | Tampilan dengan [WPF UI](https://github.com/lepoco/wpfui): satu file XAML untuk tiap halaman, jendela, dialog, dan ikon tray |
| `src/Texts/` | Semua teks dalam dua bahasa: `id.json` dan `en.json` untuk aplikasi, `cli.*.json` untuk `docker.exe` dan `vmc.exe`. Memakai [Lepo.i18n](https://github.com/lepoco/i18n) |
| `src/ViewModels/` | Isi dan tombol tiap halaman, tanpa kode tampilan |
| `src/Models/` | Data: pengaturan, proyek, container, status VM |
| `src/Services/` | Semua yang berhubungan dengan VM, tanpa kode tampilan |
| `cli/` | `docker.exe`: meneruskan perintah ke VM Control. Disimpan di dalam `VMControl.exe`, dan dipasang juga sebagai `vmc.exe` |
| `installer/` | Isi installer: daftar file QEMU beserta hash-nya, dan keterangan lisensi |
| `.github/workflows/` | Alur GitHub: `tes.yml` untuk build dan tes, `rilis.yml` untuk menerbitkan `vmc-x.x.x` |
| `tests/PackageTests.cs` | Tes pencopotan aplikasi, isi installer, dan skrip rilis |
| `tests/Tests.cs` | Tes service, tanpa VM dan ke VM |
| `tests/LanguageTests.cs` | Kedua bahasa lengkap, dan tidak ada teks yang tertinggal di kode |
| `tests/ViewModelTests.cs` | Tes isi dan tombol halaman, tanpa jendela |
| `tests/CliTests.cs`, `tests/Cli*Tests.cs`, `tests/DockerExeTests.cs` | Tes perintah docker. `CliLiveTests.cs` berjalan ke VM |
| `tests/Sync*Tests.cs`, `tests/TwoWay*Tests.cs`, `tests/RandomSyncTests.cs` | Tes sinkronisasi, termasuk urutan acak |
| `tests/Setup*Tests.cs`, `tests/NewVmTests.cs` | Tes penyiapan VM. `SetupLiveTests.cs` dan `NewVmTests.cs` menyalakan VM uji sendiri |
| `tests/AccessTests.cs` | Nama untuk pembaca layar, kontras tulisan, dan urutan Tab |
| `tests/UiTests.cs` | Membuka aplikasi sungguhan, menekan tombolnya, dan menyimpan gambar ke `artifacts/ui` |
| `tests/UiActionTests.cs` | Tombol yang mengubah sesuatu, terminal, snapshot, dan daya VM |
| `.editorconfig` | Aturan format kode |
| `Directory.Build.props` | Pengaturan bersama semua proyek |
| `artifacts/`, `dist/` | Hasil build, tidak disimpan di Git |

Teks baru untuk pengguna ditulis di `src/Texts/`, di kedua bahasa. `.\build.ps1 -Test` gagal jika salah satunya belum ada.

Warna di XAML ditulis dengan `DynamicResource`, supaya ikut berubah saat tema Windows diganti antara terang dan gelap.

Aplikasinya memakai pola MVVM. Kalau terbiasa dengan Laravel: View = Blade, ViewModel = controller, Service = service class.

`-TestUi` butuh VM yang menyala dan satu proyek yang berjalan. Tombol yang mengubah sesuatu hanya ditekan pada proyek, container, dan layanan sementara, yang dihapus lagi setelahnya. Snapshot diuji pada disk kecil sementara. Beberapa jendela terminal terbuka sebentar lalu tertutup sendiri. Hasil Info dan log proyek Anda ikut tersimpan di gambarnya.

Penyiapan VM diuji terpisah, di terminal yang sama setelah menjalankan `.\build.ps1 -Test`. Uji ini memakai folder, disk, dan port sendiri, jadi VM Anda tidak disentuh:

```powershell
.\artifacts\bin\Tests\release\Tests.exe penyiapan              # tanpa VM
.\artifacts\bin\Tests\release\Tests.exe siap C:\Temp\uji-siap   # mengunduh Ubuntu dan Docker, sekitar 15 menit
```

Folder `siap` harus belum ada, dan boleh dihapus setelah selesai.

### Membuat installer

`.\build.ps1 -Pack` menghasilkan `VMControlApp-win-Setup.exe` dengan [Velopack](https://velopack.io). Isinya VM Control, QEMU, dan lisensinya. Installer memasang ke `%LOCALAPPDATA%\VMControlApp` tanpa admin. Saat dicopot, `docker` dilepas dari PATH dan shortcut Startup dihapus, lalu muncul pilihan **Simpan data** atau **Hapus semua data**. Hapus meminta persetujuan dua kali, dan tidak menyentuh folder proyek di Windows. Pertanyaan itu tidak muncul jika VM Control lain memakai data yang sama.

File QEMU diambil dari `%LOCALAPPDATA%\qemu-ubuntu\qemu`. Pakai `-Qemu <folder>` untuk folder lain, misalnya hasil mengekstrak `qemu-w64-setup-20261218.exe` dari [qemu.weilnetz.de](https://qemu.weilnetz.de/w64/2026/) dengan 7-Zip. `installer/unduh-qemu.ps1` melakukannya otomatis. Hanya file di `installer/qemu.sha256` yang diambil, dan isinya harus sama persis dengan installer resmi itu.

Untuk merilis versi baru:

1. Tulis yang baru di `docs/rilis/<versi>.md`, misalnya `docs/rilis/3.0.0.md`. Isinya tampil di halaman rilis.
2. Gabungkan perubahannya ke `main` dan tunggu **Build dan tes** di tab **Actions** lulus.
3. Buka **Actions** > **Rilis** > **Run workflow**, isi versinya, misalnya `3.0.0`, lalu jalankan. Bisa juga dengan tag: `git tag vmc-3.0.0`, lalu `git push origin vmc-3.0.0`.

GitHub lalu memeriksa nomornya, menjalankan tes, mengunduh QEMU, membuat installer, dan menerbitkan rilis `vmc-3.0.0` berisi `vmc-3.0.0-setup.exe` beserta hash-nya. Nama selain `vmc-x.x.x` dan versi yang tidak lebih baru ditolak. Nomor versi dan alamat halaman rilis diisi otomatis, jadi `src/VmControl.csproj` tidak perlu diubah. Tes yang membutuhkan VM tidak berjalan di GitHub: jalankan `-TestVm` dan `-TestUi` di laptop sebelum merilis.

Installer yang dibuat sendiri dengan `-Pack` memakai `Version` dan `ReleasesUrl` dari `src/VmControl.csproj`. Selama `ReleasesUrl` kosong, tombol **Buka halaman rilis** di Setelan tidak tampil.

Pengguna menekan **Setelan** > **Buka halaman rilis**, mengunduh installernya, menjalankannya, lalu menekan **Update**. Aplikasi memeriksa versi terbaru di GitHub sekali sehari, tanpa login dan tanpa mengirim data laptop. Pengingat hanya muncul jika angka pertama versinya naik, misalnya 3.4.0 ke 4.0.0. Pembaruan kecil cukup tertulis di Setelan.

Untuk mencoba installer di laptop yang sudah memakai VM Control, beri nama lain supaya shortcut dan aplikasinya tidak tertimpa:

```powershell
.\build.ps1 -Pack -PackId VMControlApp.Uji -PackTitle "VM Control Uji"
.\artifacts\paket\rilis\VMControlApp.Uji-win-Setup.exe --silent --installto C:\Temp\uji-pasang
```

Buka aplikasi ujinya dengan `--config <file>`, karena tanpa itu ia memakai setelan Anda yang sebenarnya.

| Ingin mengubah | Buka |
| --- | --- |
| Isi Panduan | `ViewModels/GuideViewModel.cs` untuk susunan dan perintahnya, `Texts/id.json` dan `Texts/en.json` untuk kalimatnya |
| Letak atau tulisan tombol | `Views/<Halaman>Page.xaml` |
| Gaya tombol, kartu, tab, dan tabel di semua halaman | `Views/Theme.xaml` |
| Warna aksen dan tema terang atau gelap | `Views/Look.cs` |
| Pertanyaan Ya atau Tidak dan jendela pilihan | `Views/DialogWindow.cs` |
| Yang terjadi saat tombol ditekan | `ViewModels/<Halaman>ViewModel.cs` |
| Perintah yang dikirim ke VM | `Services/` |
| Penguncian tombol, Batal, Rincian, pesan gagal, log aktivitas | `ViewModels/AppState.cs` |

Contoh menambah tombol di halaman Sistem:

1. Di `SystemViewModel.cs`, tambahkan method `Task CekUptime()` dengan tanda `[RelayCommand]`. Pekerjaan yang lama dibungkus `app.Run(...)` supaya tombol lain terkunci dan bisa dibatalkan.
2. Di `SystemPage.xaml`, tambahkan `<ui:Button Command="{Binding CekUptimeCommand}">Cek uptime</ui:Button>`.

Service utama:

| Service | Tugas |
| --- | --- |
| `SshClient`, `SshConnection` | Menjalankan perintah di VM lewat satu koneksi, termasuk yang bisa dibatalkan |
| `QemuService` | Menyalakan dan mematikan VM, log booting, snapshot |
| `Acceleration` | Memeriksa apakah akselerasi Windows (WHPX) bisa dipakai |
| `DockerService` | Semua perintah docker dan docker compose |
| `SystemService` | Layanan, log, dan paket Ubuntu |
| `StatusService` | Membaca keadaan VM, container, dan alamat aplikasi |
| `TunnelService`, `PortOwner` | Membuka port VM di Windows, dan menjelaskan port yang bentrok |
| `NewProject`, `ComposeLook` | Mengenali proyek dari foldernya, dan meringkas file compose sebelum dihubungkan |
| `PortKeeper`, `ComposePorts`, `PortPlan` | Mengalihkan port yang diminta lebih dari satu proyek, tanpa mengubah file compose |
| `DockerPorts`, `WebProbe` | Membaca port container, dan mengenali yang bisa dibuka di browser |
| `DockerEvents` | Memberi tahu begitu ada container yang menyala atau mati |
| `VmClock` | Mencocokkan jam VM dengan jam Windows setelah laptop tidur |
| `SyncService`, `ProjectSync` | Menyalin file proyek ke VM |
| `SyncPlan`, `SyncRecord`, `GitIgnore` | Menentukan arah tiap file, mencatat keadaan terakhir, dan memilih folder yang dilewati |
| `VmReader`, `VmWatcher`, `RecoveryStore` | Mengambil file dari VM, memantau perubahannya, dan menyimpan cadangan |
| `ProjectFinder`, `DockerCommandLine`, `ComposeEnvironment` | Menerjemahkan folder, argumen, dan variabel perintah docker ke VM |
| `ServicePicker` | Memilih container untuk perintah `vmc` |
| `TerminalInput` | Path dan variabel dari terminal Windows untuk perintah `vmc` |
| `CliInstaller` | Memasang `vmc.exe`, `docker.exe` jika dipilih, dan PATH pengguna |
| `LanguageCheck` | `vmc langs`: memeriksa bahasa pemrograman di VM dan container |
| `ToolInstaller` | `vmc install`: memasang alat di VM |
| `Removal` | Yang dilepas saat aplikasi dicopot |
| `Farewell`, `LeftoverData` | Pilihan simpan atau hapus data setelah dicopot |
| `AppRelease` | Versi aplikasi dan alamat halaman rilis |
| `SetupService` | Menyiapkan VM baru dari awal sampai Docker siap, bisa dilanjutkan jika terputus |
| `LaptopCheck`, `ComponentDownload`, `VmIdentity`, `SeedIso` | Langkah penyiapan: memeriksa laptop, mengunduh Ubuntu, membuat kunci, dan membuat ISO booting pertama |

`ViewModels/CliHost.cs` melayani `docker.exe` dan `vmc.exe` lewat named pipe yang hanya bisa dibuka akun Windows yang sama.

Perintah VM hanya ditulis di `Services/`. ViewModel memanggil service, bukan menyusun perintah sendiri, dan tidak menyentuh jendela secara langsung (lewat `IDialogs`).

`VMControl.exe` sudah berisi .NET, jadi bisa dijalankan di komputer yang tidak memasangnya.
