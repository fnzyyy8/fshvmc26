# Rencana: pengingat versi besar

> **Untuk agen:** kerjakan task demi task dengan superpowers:executing-plans. Setiap langkah memakai kotak centang.

**Tujuan:** VM Control di setiap laptop tahu ada versi baru di GitHub, dan mengingatkan pengguna hanya jika selisihnya besar.

**Status:** Task 1 sampai 4 dibuat 27 Desember 2026. Sisa: uji dengan rilis sungguhan, setelah rilis pertama terbit.

**Cara kerja:** alur rilis di GitHub menulis file kecil `versi.json` di setiap rilis. Aplikasi membacanya sekali sehari, membandingkan nomor versinya, lalu menampilkan pengingat jika angka pertamanya naik.

**Alat:** `HttpClient` dan `System.Text.Json` bawaan .NET. Tidak ada paket baru.

## Kapan pengguna diingatkan

| Terpasang | Terbaru | Yang terjadi |
| --- | --- | --- |
| 3.0.0 | 3.0.1 atau 3.4.0 | Tidak ada pengingat. Setelan menulis "Versi 3.4.0 tersedia" |
| 3.4.0 | 4.0.0 | Pengingat |
| 3.0.0 | 5.1.0 | Pengingat |
| 4.0.0 | 4.0.0 atau lebih lama | Tidak ada apa-apa |

Pengingatnya:

- **Baris di jendela utama:** "VM Control 4.0.0 sudah tersedia. Versi Anda 3.4.0." dengan tombol **Buka halaman rilis** dan **Nanti**.
- **Pemberitahuan Windows:** satu kali untuk tiap versi besar, mengikuti setelan **Beri tahu kalau ada masalah**.
- **Nanti** menyembunyikan barisnya selama 7 hari.
- Tidak ada pesan di terminal, supaya keluaran `docker` tidak berubah.
- Tidak ada yang dipasang otomatis. Pengguna tetap menjalankan installernya sendiri.

## Tempat `versi.json`

Diputuskan pengguna, 27 Desember 2026: **satu repo publik** untuk kode dan rilis. Aplikasi membaca `versi.json` tanpa login, jadi tidak ada token yang disimpan di aplikasi maupun di GitHub.

Akibatnya, kode, dokumen, seluruh riwayat Git, dan installer bisa dibaca siapa pun. Riwayatnya sudah diperiksa pada tanggal itu: tidak ada kunci, token, email pribadi, atau path laptop. Nama proyek pengguna di tes dan dokumen sudah diganti dengan nama contoh BUKU, termasuk di riwayat Git. Yang terlihat adalah nama pembuat commit.

## Batasan

- Hanya angka pertama yang menentukan "besar". Jadi angka itu dinaikkan hanya jika pengguna memang perlu menyesuaikan diri.
- Versi yang sudah terpasang tanpa fitur ini tidak bisa diingatkan. Karena itu fitur ini sebaiknya masuk sebelum rilis 3.0.0.
- Aplikasi tidak mengirim nama akun, proyek, atau pengenal laptop. GitHub tetap melihat alamat IP, seperti saat membuka situsnya.
- Tanpa internet, lewat proxy yang meminta login, atau jika GitHub diblokir: tidak ada pesan kesalahan, hanya catatan di Aktivitas.
- Alamat halaman rilis berasal dari aplikasi, bukan dari `versi.json`, supaya file itu tidak bisa mengarahkan pengguna ke situs lain.
- Semua teks tersedia dalam bahasa Indonesia dan Inggris.

## Kejadian yang mudah terlewat

Masing-masing punya tes di Task 2 atau 3:

1. Jaringan kantor membalas dengan halaman login, bukan JSON: dianggap gagal membaca.
2. Laptop menyala berhari-hari atau baru bangun tidur: pengecekan berikutnya memakai waktu sebenarnya, bukan hitungan sejak aplikasi dibuka.
3. Jam Windows sempat maju lalu mundur: pengingat tidak tertahan berbulan-bulan.
4. Versi 5.0.0 terbit saat pengguna menunda 4.0.0: pengingat muncul lagi.
5. Pengguna sudah memperbarui: pengingat lama hilang saat aplikasi dibuka.

## Task 1: GitHub menerbitkan `versi.json`

**File:** ubah `installer/catatan.ps1`, `.github/workflows/rilis.yml`, `tests/PackageTests.cs`

Isi filenya: `{"versi":"4.0.0"}`. Alamat tetapnya: `<halaman rilis>/latest/download/versi.json`. Alamat ini tidak memakai API GitHub, jadi tidak terkena batas jumlah permintaan per alamat IP.

- [x] Tes: `catatan.ps1 -Versi 4.0.0` menghasilkan `versi.json` yang berisi tepat `4.0.0`.
- [x] Unggah file itu bersama installer.
- [x] Commit: `Terbitkan nomor versi bersama rilis`

## Task 2: membaca dan membandingkan versi

**File:** buat `src/Services/ReleaseCheck.cs`, `tests/ReleaseCheckTests.cs`

- `static Version Parse(string json)` mengembalikan `null` untuk isi yang tidak berbentuk `x.x.x`.
- `static bool IsBig(Version mine, Version latest)` bernilai `latest.Major > mine.Major`.
- `Task<Version> Latest(CancellationToken ct)` hanya memakai https, memakai proxy Windows, menunggu paling lama 15 detik, dan membaca paling banyak 4 KB.

- [x] Tes: seluruh tabel di atas, ditambah halaman HTML, isi kosong, isi lebih dari 4 KB, balasan 404, dan server yang diam.
- [x] Commit: `Baca versi terbaru dari halaman rilis`

## Task 3: jadwal dan pengingat

**File:** buat `src/ViewModels/UpdateNotice.cs`; ubah `src/ViewModels/MainViewModel.cs`, `src/Views/MainWindow.xaml`, `src/Texts/`

- Pengecekan pertama 1 menit setelah aplikasi dibuka, lalu setiap 24 jam. Setelah gagal, dicoba lagi 1 jam kemudian.
- Keadaannya disimpan di `pembaruan.json` di sebelah `config.json`: `Notified` (versi yang sudah diberitahukan) dan `Later` (versi dan waktu tombol **Nanti** ditekan). `config.json` tidak berubah.
- Waktu **Nanti** yang berada di masa depan diabaikan.

- [x] Tes dengan jam dan server tiruan: kelima kejadian di atas, dan pemberitahuan hanya sekali per versi.
- [x] Tes: tanpa `ReleasesUrl`, tidak ada permintaan yang dikirim.
- [x] Tes gambar: baris pengingat dalam dua bahasa, terang dan gelap, tanpa teks terpotong.
- [x] Commit: `Ingatkan saat ada versi besar`, menjadi satu commit untuk Task 1 sampai 4

## Task 4: Setelan dan dokumen

**File:** ubah `src/ViewModels/SettingsViewModel.cs`, `src/Views/SettingsPage.xaml`, `README.md`, `docs/peta-jalan.md`

- [x] Bagian **Pembaruan** menulis versi terbaru dan kapan terakhir diperiksa, dengan tombol **Periksa sekarang**.
- [ ] Uji sungguhan: pasang versi uji 2.9.0 dengan nama lain, terbitkan 3.0.0, lalu pastikan pengingatnya muncul.
- [x] Commit: `Tampilkan versi terbaru di Setelan`

## Belum termasuk

Rencana ini untuk aplikasi VM Control sendiri. Pembaruan Docker, Ubuntu, dan QEMU di dalamnya tidak diperiksa.
