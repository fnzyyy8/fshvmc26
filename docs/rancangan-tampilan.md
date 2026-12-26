# Rancangan: pengalaman pengguna dan tampilan VM Control

Tanggal: 26 Desember 2026
Status: disetujui 26 Desember 2026, termasuk pilihan bahasa. Pilihan bahasa (T0), kerangka (T1), halaman Proyek (T2), dialog, Ubah proyek, dan Setelan (T3), halaman Siapkan (T4), serta Panduan (T5) sudah dibuat dan diperiksa. Yang tersisa uji dengan satu orang yang belum mengenal aplikasi. Langkah rincinya ada di [rencana-tampilan.md](rencana-tampilan.md).
Dibuat di atas tampilan WPF UI (branch `tampilan-wpf-ui`). Urutan kerja keseluruhan ada di [peta-jalan.md](peta-jalan.md).

Tanda **[usulan]** berarti usulan penulis rancangan. Semuanya ikut disetujui bersama rancangan ini.

## 1. Tujuan

Developer yang baru menerima laptop bisa menjalankan proyeknya tanpa memahami VM, QEMU, atau SSH.

**Pengguna:**

| Siapa | Yang dibutuhkan | Seberapa sering membuka aplikasi |
| --- | --- | --- |
| Developer tim | Tahu proyeknya berjalan, membuka alamatnya, membaca log saat error | Sesekali. Pekerjaan hariannya di terminal dan IDE |
| Pengelola, misalnya Anda | Semua di atas, ditambah terminal VM, layanan Ubuntu, dan kapasitas | Lebih sering |

**Berhasil jika:**

1. Orang baru sampai ke `docker compose up -d` hanya dengan membaca layar.
2. Dalam beberapa detik terlihat apakah Docker siap dan proyek mana yang bermasalah.
3. Tindakan yang bisa menghilangkan data tidak pernah tampak seperti tombol biasa.
4. Semua fungsi yang ada sekarang tetap ada.

**Tidak dikerjakan:** fitur Docker baru, tampilan ponsel, bahasa selain Indonesia dan Inggris, dan warna yang bisa diatur sendiri.

**Dianggap gagal walaupun rapi:** pengguna harus mencari lama untuk Stop atau Terminal, atau masalah tersembunyi karena layarnya dibuat terlalu bersih.

## 2. Pilihan yang dipertimbangkan

| Pilihan | Untung | Rugi |
| --- | --- | --- |
| **A. Susun ulang menu dan tombol, bagian teknis di bawah Lanjutan (dipilih)** | Developer hanya melihat yang ia perlukan, dan satu tampilan untuk semua | Pengelola perlu satu klik lebih banyak |
| B. Rapikan gaya saja, susunan tetap | Paling cepat | Orang baru tetap berhadapan dengan istilah VM dan 12 tombol |
| C. Mode sederhana dan mode ahli | Masing-masing pas | Dua tampilan harus dirawat, dan petunjuk untuk rekan sering tidak cocok dengan layarnya |

Keputusan pengguna, 26 Desember 2026: pilihan A, dengan **Lanjutan tertutup secara bawaan untuk semua orang**.

## 3. Prinsip

1. **Satu tombol utama tiap layar**, dan tombol itu mengikuti keadaan.
2. **Bahasa pengguna.** Layar harian memakai "Docker", bukan "VM". Istilah teknis hanya ada di Lanjutan.
3. **Masalah menyebut jalan keluarnya**, dan jumlahnya diringkas supaya tidak mendorong isi lain.
4. **Yang berisiko dipisahkan**, berwarna merah, dan selalu bertanya dulu.
5. **Tidak hanya warna.** Setiap status juga punya teks.

## 4. Kerangka jendela

```text
┌────────────────────────────────────────────────────────────┐
│ VM Control                                         _  □  X │
│ ● Docker siap                                          [⋯] │
│   5 container berjalan                                     │
├───────────┬────────────────────────────────────────────────┤
│ Proyek    │                                                │
│ Panduan   │              isi halaman                       │
│ Setelan   │                                                │
│           │                                                │
│ Lanjutan ▸│                                                │
├───────────┴────────────────────────────────────────────────┤
│ BUKU: menjalankan...            ▓▓▓░░░  [Rincian] [Batal]  │
└────────────────────────────────────────────────────────────┘
```

### Menu

- **Proyek**, **Panduan**, dan **Setelan** selalu terlihat. **Lanjutan** berada di bawahnya dan berisi **VM**, **Konsol**, dan **Sistem**.
- Lanjutan selalu tertutup saat aplikasi dibuka. **[usulan]** Pilihan buka atau tutup tidak diingat.
- Jika aplikasi sendiri membuka salah satu halamannya, misalnya **Lihat log** layanan yang membuka Konsol, Lanjutan ikut terbuka.

### Status di atas

| Keadaan | Judul | Keterangan | Tombol yang terlihat |
| --- | --- | --- | --- |
| Belum terbaca | Memeriksa... | | |
| VM mati | Docker mati | Proyek tidak bisa dibuka sebelum Docker dinyalakan. | **Nyalakan** |
| Booting | Docker sedang dinyalakan | Biasanya sekitar satu menit. | |
| Normal | Docker siap | 5 container berjalan | |
| Ada container atau alamat bermasalah | Docker siap, ada yang perlu dicek | Nama proyeknya, misalnya "BUKU belum bisa dibuka" | **Lihat** |
| Docker tidak menjawab | Docker bermasalah | Coba nyalakan ulang. | **Nyalakan ulang** |
| Koneksi terputus | Koneksi ke Docker terputus | Mencoba menyambung lagi... | |
| Kernel panic | Docker berhenti mendadak | Nyalakan ulang untuk mencoba lagi. | **Nyalakan ulang** |

- Menu **⋯** berisi **Nyalakan** atau **Matikan**, dan **Nyalakan ulang**. Keduanya tetap bertanya dulu dan menyebut bahwa semua proyek ikut berhenti.
- **Nyalakan** tetap ikut menjalankan proyek yang ditandai jalankan otomatis, seperti tombol Start sekarang.
- Beban CPU pindah ke halaman VM.

### Saat ada proses berjalan

- Sekarang seluruh menu terkunci. **[usulan]** Ke depannya pengguna tetap bisa berpindah halaman dan membaca log. Yang terkunci hanya tombol yang mengubah sesuatu.
- Bilah bawah menampilkan nama proses, **Rincian** untuk membuka keluarannya, dan **Batal** jika bisa dibatalkan.
- Jika gagal, pesannya tetap terlihat sampai ditutup atau proses berikutnya dimulai.

## 5. Halaman Proyek

```text
┌ Cari...      [+ Tambah] ┐  ● BUKU
│ ▾ ● BUKU     4/4  :8000 │    4 dari 4 container berjalan
│     ● buku-app          │
│     ● buku-db           │    [Buka localhost:8000] [Stop] [Restart] [⋯]
│   ○ toko      Berhenti  │
│ ▾ Lainnya    1/1        │    ! 2 port tidak bisa dibuka        [Lihat]
│     ● portainer         │    localhost:3307   localhost:8080
│                         │
│                         │    Log | Info | Pemakaian
└─────────────────────────┘    ...
```

### Tombol utama

| Keadaan proyek | Tombol utama | Tombol lain yang terlihat |
| --- | --- | --- |
| Belum dibuat atau berhenti | **Jalankan** | |
| Berjalan, punya alamat web | **Buka localhost:8000** | Stop, Restart |
| Berjalan, beberapa alamat web | **Buka** dengan pilihan alamat | Stop, Restart |
| Berjalan, tanpa alamat web | tidak ada | Stop, Restart |
| Sebagian berjalan | **Jalankan** | Buka (jika ada), Stop, Restart |
| Docker mati | **Nyalakan Docker dan jalankan** | |

Baris terakhir adalah **[usulan]**: sekarang tombolnya mati, padahal perintah `docker` di terminal sudah menyalakan VM sendiri.

### Menu ⋯ proyek

| Kelompok | Isi |
| --- | --- |
| Harian | Terminal, Build ulang, Sinkronkan sekarang, Ubah proyek |
| File | Ambil folder dependensi, Buka folder cadangan |
| Berisiko (merah, paling bawah) | Ganti file di VM dengan versi Windows, Hapus container, Lepas dari daftar |

- **Timpa VM** berganti nama menjadi **Ganti file di VM dengan versi Windows**, karena nama lamanya tidak menjelaskan apa yang tertimpa.
- Tombol yang belum bisa dipakai tetap tampil redup, dengan alasannya di tooltip.

### Container

**Start** atau **Stop** sesuai keadaannya, lalu **Restart** dan **Shell**. **Hapus** masuk menu ⋯.

### Port

- Alamat web menjadi tombol utama. Port lain, misalnya database, tampil sebagai teks yang bisa disalin.
- Masalah port diringkas menjadi satu baris. **Lihat** membuka daftar port, penyebab, dan saran di tempat yang sama.
- Jika hanya satu port bermasalah, pesannya langsung ditampilkan.

### Keadaan kosong

> **Belum ada proyek.** Buka terminal di folder proyek dan jalankan `docker compose up -d`, atau tekan **Tambah**.

Perintahnya punya tombol **Salin**. Jika perintah `docker` belum aktif di Windows, kalimat pertama diganti tombol **Aktifkan perintah docker**.

## 6. Halaman Siapkan (Task 4.6)

Pilihan bahasa ada di kanan atas halaman ini, supaya bisa diganti sebelum mulai (lihat bagian 15).

Hanya tampil jika `SetupService.Needed`. Selama itu, menu hanya berisi **Siapkan** dan **Panduan**.

**Sebelum mulai:**

```text
   Siapkan Docker di laptop ini

   VM Control akan mengunduh dan memasang semua yang dibutuhkan.
   Tidak perlu admin, dan tidak ada yang perlu Anda pilih.

   • Sekitar 15 menit, tergantung internet
   • Butuh 40 GB ruang disk
   • Laptop tetap bisa dipakai. Jangan ditidurkan.

                       [ Siapkan ]
```

**Selama berjalan:**

```text
   ✓ Memeriksa laptop
   ✓ Mengunduh Ubuntu
   ● Memasang Docker            4 menit
     Mencoba Docker
     Mengaktifkan perintah docker
                                   [Tampilkan rincian] [Batal]
```

| Langkah di layar | `SetupStep` |
| --- | --- |
| Memeriksa laptop | `Check` |
| Mengunduh Ubuntu, dengan persen | `Download` |
| Menyiapkan tempat kerja | `Disk`, `Identity` |
| Menyalakan untuk pertama kali | `Boot` |
| Memasang Docker | `Install` |
| Mencoba Docker | `Verify` |
| Mengaktifkan perintah docker | `Command` |

| Keadaan | Yang ditampilkan |
| --- | --- |
| Gagal | Langkahnya ditandai, pesan dari `SetupService` ditampilkan utuh, dan tombolnya **Coba lagi** |
| Dibatalkan, atau aplikasi pernah ditutup | "Penyiapan belum selesai. Yang sudah selesai tidak diulang." Tombolnya **Lanjutkan** |
| Peringatan, misalnya RAM kecil | Tampil kuning, dan penyiapan tetap berjalan |
| Jendela ditutup dengan X | Berlanjut di system tray, dengan notifikasi saat selesai atau gagal |

**Selesai:**

> **Docker siap dipakai.** Buka terminal **baru** di folder proyek, lalu jalankan `docker compose up -d`. **[Salin]** **[Buka Panduan]** **[Selesai]**

**Selesai** membuka halaman Proyek. Setelah itu halaman Siapkan tidak muncul lagi.

Catatan pembuatan (26 Desember 2026):

- Pesan dan tombol ada di atas daftar langkah, supaya **Coba lagi** tetap terlihat di jendela terkecil saat rincian terbuka.
- **Buka Panduan** membuka bagian **Mulai bekerja**. Halaman Siapkan tetap ada di menu sampai **Selesai** ditekan.
- Jika sudah ada proyek di daftar tetapi disknya tidak ditemukan, halaman ini menyebut folder yang dicari. Begitu foldernya dikembalikan, halamannya tertutup sendiri.
- Setelah **Batal**, VM yang sudah menyala dibiarkan menyala supaya bisa dilanjutkan.

## 7. Halaman Panduan (Task 5.2)

Bisa dibaca kapan saja, termasuk selama penyiapan. Daftar isi di kiri, isi di kanan. Setiap perintah punya tombol **Salin**.

1. **Mulai bekerja:** buka terminal, `docker compose up -d`, buka alamatnya.
2. **Setiap hari:** melihat log, menghentikan proyek, dan masuk ke container.
3. **Bekerja dengan GitHub:** setelah `pull`, kapan memakai `--build`, migrasi, dan contoh `.gitattributes`.
4. **Yang berbeda di laptop ini:** kecepatan, `host.docker.internal`, UDP, folder dependensi, dan alasan Docker Desktop tidak dipakai.
5. **Masalah umum:** port terpakai, Docker gagal menyala, disk penuh, file tidak muncul.

Isinya ada di `GuideViewModel` dan `src/Texts`. Pesan port yang tidak bisa dibuka dan status **Docker bermasalah** menautkan ke **Masalah umum** lewat **Pelajari**.

## 8. Setelan

| Bagian | Isi |
| --- | --- |
| **Umum** | Bahasa (Indonesia atau English), buka saat masuk Windows, beri tahu kalau ada masalah, perintah `docker` di terminal |
| **Kapasitas** | CPU dan RAM, dengan catatan bahwa perubahan berlaku setelah Docker dinyalakan ulang |
| **Snapshot disk** | Tetap seperti sekarang |
| **Lanjutan** (tertutup) | Akses Docker di `127.0.0.1:2375`, dengan peringatan bahwa program apa pun di laptop bisa memakainya |

- Pilihan di Umum langsung tersimpan saat diklik, seperti Setelan Windows. **Simpan** hanya ada di Kapasitas dan Lanjutan.
- RAM diisi dalam GB, bukan MB. Nilai yang disimpan tidak berubah satuannya.

## 9. Lanjutan: VM, Konsol, dan Sistem

Isi dan tombolnya tetap. Yang berubah:

- **VM:** beban CPU ditambahkan ke baris kartu status.
- **Sistem:** tombol layanan baru aktif setelah satu layanan dipilih.
- Kata "VM" tetap dipakai di sini, karena pembacanya memang mengurus VM.

## 10. Dialog

- Tombolnya menyebut tindakannya, misalnya **Hapus container** dan **Batal**, bukan Ya dan Tidak. Bawaannya selalu yang aman.
- Kalimat pertama menyebut yang akan terjadi, dan kalimat kedua menyebut yang hilang serta yang tetap ada.
- **Ubah proyek** hanya menampilkan folder, nama, dan pilihan jalankan otomatis. Sisanya ada di **Pengaturan lain** yang tertutup: folder di VM, file compose, alamat, port, pengecualian, dan pilihan sinkronisasi.

## 11. System tray

**Buka VM Control**, **Nyalakan Docker** atau **Matikan Docker**, dan **Keluar (Docker tetap berjalan)**. Keterangan ikonnya sama dengan judul status di atas.

## 12. Gaya dan kemudahan akses

- Memakai gaya yang sudah ada di `src/Views/Theme.xaml`: aksen hijau, terang atau gelap mengikuti Windows, dan log tetap berlatar gelap.
- Tombol utama berwarna aksen, tombol biasa netral, dan yang berisiko merah.
- Semua bisa dicapai dengan keyboard. Tombol **⋯** dan ikon tanpa teks punya nama untuk pembaca layar.
- Kontras teks minimal 4,5 : 1 di kedua tema.
- Ukuran jendela terkecil tetap 980 × 560. Teks panjang dipotong dengan tooltip, bukan mendorong tombol keluar layar.

## 13. Letak baru semua tombol

| Sekarang | Nanti |
| --- | --- |
| Start, Stop, Restart di atas | Menu ⋯ di atas. **Nyalakan** muncul saat Docker mati |
| Jalankan, Stop, Restart proyek | Tetap terlihat, sesuai keadaan |
| Tombol port di daftar kiri | Tetap |
| Build ulang, Sinkronkan, Terminal, Ubah | Menu ⋯ proyek, Harian |
| Ambil folder dependensi, Buka folder cadangan | Menu ⋯ proyek, File |
| Timpa VM, Hapus container, Lepas dari daftar | Menu ⋯ proyek, Berisiko |
| Start, Stop, Restart, Shell container | Tetap terlihat, sesuai keadaan |
| Hapus container satuan | Menu ⋯ container |
| Salin, Ikuti, dan cari di log | Tetap |
| Terminal VM, Terminal root, Portainer, Desktop Ubuntu | Lanjutan, VM |
| Log sistem, Aktivitas | Lanjutan, VM. Aktivitas juga terbuka lewat **Rincian** di bilah bawah |
| Konsol | Lanjutan, Konsol |
| Tombol layanan, Perbarui paket, Bersihkan cache, Rincian disk | Lanjutan, Sistem |
| Setelan dan snapshot | Setelan |
| Belum ada: pilihan bahasa | Setelan, Umum, dan halaman Siapkan |
| Batalkan | Bilah bawah |

## 14. Cara mengerjakan

Tiap langkah menghasilkan aplikasi yang tetap bisa dipakai, dan punya tes sendiri.

| Langkah | Isi | Hubungan dengan peta jalan |
| --- | --- | --- |
| T0 | Dua bahasa: pindahkan semua teks ke satu tempat, lalu terjemahkan | Baru, dikerjakan pertama supaya halaman baru langsung ditulis dalam dua bahasa |
| T1 | Kerangka: menu, status di atas, bilah bawah, tray | Baru, sebelum 4.6 |
| T2 | Halaman Proyek | Baru, sebelum 4.6 |
| T3 | Dialog, Ubah proyek, dan Setelan | Baru, bisa setelah 4.6 |
| T4 | Halaman Siapkan | Task 4.6 |
| T5 | Halaman Panduan | Task 5.2 |

**Diuji dengan:**

- Tes ViewModel untuk tiap baris tabel keadaan di bagian 4, 5, dan 6.
- Tes yang memastikan setiap perintah di bagian 13 masih bisa dicapai.
- Gambar semua halaman dalam kedua bahasa, di tema terang dan gelap, pada ukuran 1180 × 760 dan 980 × 560.
- Uji tombol di aplikasi sungguhan (`-TestUi`), yang disesuaikan dengan letak barunya.
- Satu orang yang belum mengenal aplikasi mencoba menjalankan satu proyek. Tempat ia berhenti atau bertanya dicatat, lalu diperbaiki.

**Diserahkan ke pembuatnya:** jarak, ikon, dan animasi bawaan WPF UI, selama prinsip di bagian 3 dipenuhi.

## 15. Bahasa

Diminta pengguna 26 Desember 2026: bahasa bisa dipilih, **Indonesia** atau **English**.

**Yang terlihat pengguna:**

- Pilihannya ada di **Setelan > Umum** dan di halaman **Siapkan**. Nama bahasa selalu ditulis dalam bahasanya sendiri.
- **[usulan]** Bawaannya Indonesia, juga untuk pemasangan yang sudah ada. Bahasa Windows tidak diikuti, karena laptop kantor sering memakai Windows berbahasa Inggris.
- **[usulan]** Tampilan berganti langsung, tanpa menutup aplikasi. Halaman yang terbuka tetap sama, dan VM serta container tidak terganggu.
- Selama ada proses berjalan, bahasa baru bisa diganti setelah prosesnya selesai.

| Ikut diterjemahkan | Tidak diterjemahkan |
| --- | --- |
| Menu, tombol, status, tooltip, dan dialog | Keluaran Docker, Ubuntu, dan `ssh` |
| Notifikasi dan menu system tray | Isi log container |
| Pesan error dan Panduan | Baris Aktivitas yang sudah tertulis |
| Pesan `[VM Control]` dari perintah `docker` di terminal | Nama proyek, perintah, dan komentar di kode |

**Aturan pembuatannya:**

- Teks disimpan dengan paket Lepo.i18n (pilihan pengguna, 26 Desember 2026), satu file JSON tiap bahasa. Paket itu tidak mengganti teks di jendela yang sedang terbuka, jadi penghubungnya dibuat sendiri.
- Setiap teks punya satu kunci dengan dua terjemahan. Teks yang memuat nama atau angka memakai tempat isian, bukan potongan kalimat yang disambung.
- Logika tidak boleh membaca kalimat. Sekarang `SetupService` mengenali koneksi putus dari kalimat "Kode keluar 255"; itu diganti dengan kode keluarnya.
- `docker.exe` memakai bahasa yang sama dengan setelan aplikasi, termasuk saat aplikasinya belum terbuka.
- Pilihan disimpan di `config.json`. Jika isiannya tidak ada atau tidak dikenal, dipakai Indonesia.
- Angka dan tanggal mengikuti bahasa yang dipilih. Data yang dikirim ke VM tidak berubah.

**Diuji dengan:** semua kunci ada di kedua bahasa dengan tempat isian yang sama; tidak ada teks yang tertinggal di luar tempatnya; halaman dan dialog tidak terpotong dalam kedua bahasa; berganti bahasa tidak mengubah pilihan proyek, log, atau perintah yang dikirim ke VM.
