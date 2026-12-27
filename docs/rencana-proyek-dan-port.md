# Rencana: jumlah proyek, koneksi proyek, dan port otomatis

> **Untuk agen:** kerjakan task demi task dengan superpowers:executing-plans. Setiap langkah memakai kotak centang.

**Tujuan:** status menghitung proyek, bukan container. Menghubungkan proyek cukup dengan memilih foldernya. Dua proyek yang memakai port sama bisa berjalan bersamaan.

**Status:** Task A sampai E selesai di branch lokal `tahap-5-proyek-dan-port`, 27 Desember 2026. Sudah dipasang di laptop pengembang, belum digabung atau diunggah.

**Batasan tetap:** file compose, `.env`, Dockerfile, dan kode proyek tidak pernah diubah. Semuanya berjalan tanpa hak admin.

## 1. Status menghitung proyek

| Keadaan | Sekarang | Nanti |
| --- | --- | --- |
| Toko berjalan dengan 4 container, ditambah Portainer | 5 container berjalan | 1 proyek berjalan |
| Toko dan Gudang berjalan | 9 container berjalan | 2 proyek berjalan |
| Hanya Portainer yang berjalan | 1 container berjalan | Tidak ada proyek yang berjalan |

- Satu proyek dihitung berjalan jika minimal satu container-nya berjalan.
- Proyek compose yang belum terdaftar tetap dihitung satu.
- Container lepas seperti Portainer tidak dihitung. Container itu tetap terlihat di daftar, dan tetap dilaporkan jika bermasalah.
- Nama proyeknya tampil saat kursor diarahkan ke tulisan itu. Jumlah container tetap ada di halaman tiap proyek.

## 2. Port otomatis

### Cara kerjanya bagi pengguna

Toko memakai 8000. Gudang juga meminta 8000, lalu dijalankan:

```text
[VM Control] Port 8000 dipakai Toko. Gudang memakai 8001.
[VM Control] Alamat: localhost:8001
```

- Jika 8001 juga terpakai, dicoba 8002, dan seterusnya.
- Angkanya **diingat untuk tiap proyek**. Gudang tetap di 8001 besok, juga saat Toko sedang mati, supaya bookmark tidak berganti isi.
- Halaman proyek menampilkan `localhost:8001`, dengan keterangan "diminta 8000, dipakai Toko".
- Tombol **Kembalikan ke 8000** muncul jika port aslinya sudah bebas dan tidak dimiliki proyek lain.

### Dua jenis tabrakan

| Yang memakai port | Cara mengalihkan |
| --- | --- |
| Program Windows, misalnya XAMPP di 8000 | VM Control membuka 8001 di Windows dan meneruskannya ke 8000 di VM. Container tidak dibuat ulang |
| Proyek lain di VM | Docker sendiri menolak port yang sama, jadi portnya diganti sebelum container dibuat |

Untuk jenis kedua, VM Control menulis file tambahan **di luar folder proyek** di VM, lalu menyertakannya lewat `COMPOSE_FILE`. File itu hanya berisi `ports: !override`. Cara ini sudah dicoba di VM dengan Docker Compose 2.40.3, 27 Desember 2026: port berganti ke 8001, sedangkan nama proyek, folder, dan port lainnya tetap.

### Yang tidak bisa dibetulkan otomatis

Aplikasi yang menulis portnya sendiri tidak tahu bahwa portnya berpindah:

- **Vite atau hot reload (5173):** halaman tetap mencari 5173.
- **`APP_URL`, login Google, dan CORS** yang menyebut `localhost:8000`.
- **Program database di Windows** yang diatur ke 3307.

Komunikasi antar-container tidak terpengaruh. VM Control memberi tahu port mana yang berpindah, dan tidak mengubah kodenya. Untuk proyek seperti ini ada pilihan **Selalu pakai port asli**: portnya tidak dialihkan, dan tabrakan dijelaskan seperti sekarang.

### Aturan memilih port

1. Pakai port yang diingat untuk proyek itu, jika masih bebas.
2. Jika belum ada, pakai port aslinya.
3. Jika terpakai, naik satu demi satu sampai menemukan yang bebas, paling banyak 100 kali.

Port dianggap terpakai jika dipakai program Windows, container yang berjalan, proyek terdaftar lain walaupun sedang mati, atau VM Control sendiri (SSH, 2375, 3390, 9443). Dua port dalam satu proyek juga tidak boleh sama.

## 3. Menghubungkan proyek

Sekarang ada dua cara: mengetik `docker compose up -d` di folder proyek, atau mengisi formulir **Tambah**. Cara pertama tetap sama. Formulirnya diganti:

1. **Pilih atau seret folder** ke jendela VM Control.
2. **Satu layar ringkasan**, semuanya sudah terisi:

```text
Gudang
Folder   C:\Kerja\Gudang            312 file, 9 MB
Compose  compose.yaml               3 container
Port     8000 → 8001 (dipakai Toko), 3307

[Hubungkan dan jalankan]  [Hubungkan saja]  [Ubah rincian]
```

3. Selesai. Alamatnya langsung tampil dan bisa dibuka.

Ditambah **Cari proyek**: pengguna memilih satu folder induk, lalu VM Control menampilkan semua folder di dalamnya yang punya file compose untuk dicentang. Pencariannya paling dalam 3 tingkat, dan hanya berjalan saat diminta.

Sebelum dijalankan, ringkasan juga menyebut masalah yang sering terjadi, tanpa memperbaikinya sendiri:

- File compose tidak ada, atau isinya salah.
- `.env` belum ada, sedangkan `.env.example` ada.
- Foldernya terlalu luas atau sudah termasuk proyek lain.

## Kejadian yang mudah terlewat

Masing-masing punya tes di task pemiliknya:

1. Dua terminal menjalankan dua proyek bersamaan: keduanya tidak boleh memilih 8001.
2. VM dinyalakan ulang: container kembali dengan port yang sama, sebelum VM Control sempat mengaturnya.
3. File compose diubah, misalnya 8000 menjadi 9000: catatan lama tidak dipakai lagi.
4. `docker compose down`, `ps`, dan `logs` memakai file tambahan yang sama, supaya container tidak dibuat ulang.
5. Pengguna memakai `-f`, `COMPOSE_FILE`, profil, atau port berbentuk rentang, UDP, dan `127.0.0.1:8000:80`.
6. Port tanpa angka tetap (`"80"`) sudah dipilih Docker sendiri, jadi dibiarkan.
7. Program Windows mengambil port saat proyek sudah berjalan.

## Task A: Hitung proyek

**File:** ubah `src/ViewModels/StatusHead.cs`, `src/Views/MainWindow.xaml`, `src/Texts/`, `tests/ShellTests.cs`

- `static List<string> StatusHead.RunningProjects(VmStatus s, IReadOnlyList<ProjectConfig> projects)` mengembalikan nama proyek yang berjalan, tanpa container lepas.

- [x] Tes: seluruh tabel di bagian 1, proyek yang belum terdaftar, dan bentuk tunggal serta jamak dalam bahasa Inggris.
- [x] Commit: `Hitung proyek yang berjalan, bukan container`

## Task B: Alihkan port yang dipakai program Windows

**File:** ubah `src/Services/TunnelService.cs`, `src/ViewModels/AppState.cs`, `src/ViewModels/ProjectsViewModel.cs`, `src/ViewModels/CliHost.cs`; buat `src/Services/PortPlan.cs`

- `static int PortPlan.Pick(int wanted, int? remembered, Func<int, bool> free)` menjalankan aturan memilih port.
- `PortState` mendapat `int Local`: port di Windows. `Port` tetap port di VM.
- `ProjectConfig` mendapat `Dictionary<int, int> PortMap` dan `bool FixedPorts`. Setelan lama tanpa isian ini berarti kosong dan mati.

- [x] Tes `Pick`: bebas, terpakai, diingat, dan 100 port terpakai.
- [x] Tes: port 8000 dipakai program tiruan, alamat di terminal, halaman proyek, dan tombol **Buka** semuanya 8001.
- [x] Commit: `Alihkan port yang dipakai program lain`

## Task C: Alihkan port yang sama antarproyek

**File:** buat `src/Services/ComposePorts.cs`; ubah `src/Services/CliPlan.cs`, `src/ViewModels/CliHost.cs`, `src/Services/DockerService.cs`

- `static List<ComposePort> ComposePorts.Parse(string json)` membaca `docker compose config --format json`.
- `static string ComposePorts.Override(IEnumerable<ComposePort> ports, IReadOnlyDictionary<int, int> map)` menulis file tambahan. Kosong jika tidak ada yang dialihkan.
- Hasil bacanya disimpan dan dipakai lagi selama file compose dan `.env` tidak berubah, karena membacanya bisa memakan beberapa detik.
- Memilih port dan menjalankan perintahnya dilakukan satu proyek dalam satu waktu.
- File tambahan disimpan di `/home/dev/.vmcontrol/port/`, di luar semua folder proyek.

- [x] Tes: semua kejadian yang mudah terlewat di atas.
- [x] Tes di VM: dua proyek yang meminta 8000 berjalan bersamaan, keduanya terbuka, dan portnya tersimpan di container sehingga sama setelah VM dinyalakan ulang. (Diuji dengan menyalakan ulang container, bukan VM.)
- [x] Tes di VM: folder proyek di Windows dan VM tidak berubah satu file pun.
- [x] Commit: `Jalankan proyek dengan port yang sama bersamaan`

## Task D: Hubungkan proyek dalam satu layar

**File:** buat `src/ViewModels/ConnectViewModel.cs`, `src/Views/ConnectWindow.xaml`; ubah `src/ViewModels/ProjectsViewModel.cs`, `src/Views/MainWindow.xaml.cs`

- Memakai `ProjectFinder.Find`, jadi aturannya sama dengan mengetik `docker` di terminal.
- Formulir yang sekarang tetap ada di balik **Ubah rincian**.

- [x] Tes: folder dengan compose, tanpa compose, tanpa `.env`, terlalu luas, dan sudah terdaftar.
- [x] Tes gambar dalam dua bahasa, terang dan gelap.
- [x] Commit: `Hubungkan proyek dalam satu layar`

## Task E: Cari proyek

**File:** buat `src/Services/ProjectScan.cs`; ubah `ConnectViewModel`, `ConnectWindow`

- Folder `node_modules`, `vendor`, `.git`, dan tautan folder dilewati. Yang sudah terdaftar tidak ditampilkan.

- [x] Tes: batas 3 tingkat, folder tanpa izin baca, tautan yang berputar, dan pembatalan.
- [x] Commit: `Cari proyek di satu folder`

## Urutan

A, B, C, D, lalu E. A bisa dipakai sendiri. D membutuhkan B dan C untuk menampilkan port sebelum dijalankan.

Disarankan selesai sebelum rilis 3.0.0, karena mengubah cara pengguna menambah proyek dan membuka alamatnya.

## Belum termasuk

- `docker run -p 8000:80` tanpa compose: tabrakan dijelaskan beserta port yang bebas, tetapi perintahnya tidak diubah.
- Alamat bernama seperti `toko.localhost`, dan menu klik kanan di File Explorer.
