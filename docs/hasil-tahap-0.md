# Hasil Tahap 0

Langkah ujinya ada di [rencana-tahap-0-dan-1.md](rencana-tahap-0-dan-1.md).

## 0A: Terminal, waktu, dan jumlah CPU

Status: selesai.

Proyek ujinya disebut BUKU di dokumen ini; itu nama contoh.

Diukur 25 Desember 2026 di Intel Core Ultra 7 255H, VM 2 CPU dan RAM 6 GB, dengan container BUKU dan Portainer tetap berjalan.

### Step 1: perintah SSH

Perintah semula gagal dengan `Host key verification failed` jika nama folder akun Windows berisi spasi, karena `UserKnownHostsFile` dipecah per spasi. Path `~/AppData/Local/VMControl/known_hosts` bekerja, dan rencananya sudah diperbaiki.

### Step 2: terminal

Diisi `lulus` atau `gagal`.

| Uji | Windows Terminal | VS Code | Git Bash |
| --- | --- | --- | --- |
| Shell interaktif: panah, Tab, Ctrl+C, `exit 7` | lulus | lulus | lulus |
| Ctrl+C pada `ping`, container ikut hilang | lulus | lulus | lulus |
| Tampilan normal setelah `docker compose version` | lulus | lulus | lulus |
| `"halo"` lewat pipa | lulus | lulus | lulus |
| Ukuran jendela ikut berubah | lulus | lulus | lulus |

### Step 3: waktu

| Yang diukur | Hasil | Nilai tengah |
| --- | --- | --- |
| `ssh @s true` | 1,45 / 1,47 / 1,46 detik | **1,46 detik** |
| Salinan pertama BUKU (918 file, 17 MB) | 24,3 / 23,8 / 18,6 detik | **23,8 detik** |
| Sinkronisasi ulang tanpa perubahan | 1,37 / 1,36 / 1,29 detik | **1,36 detik** |
| VM dari mati sampai SSH siap (2 CPU) | 58,7 / 54,6 / 54,5 / 56,3 / 56,6 detik | **56,3 detik** |

- Tujuh `ssh @s true` berikutnya berkisar 1,37 sampai 1,76 detik.
- Salinan memakai kode `ProjectSync` aplikasi ke folder VM baru yang dihapus sesudahnya. File yang sama dibaca berulang, jadi cache Windows bisa membantu salinan kedua dan ketiga.
- BUKU adalah satu-satunya proyek terdaftar dan tergolong kecil. Waktu untuk proyek besar belum diketahui.

**Arti untuk tahap berikutnya:** jika `docker.exe` membandingkan file dulu lalu membuka SSH baru, tambahannya sekitar 3 detik per perintah. Uji 0E (satu koneksi SSH.NET) karena itu layak dikerjakan segera setelah 0A.

### Step 4: jumlah CPU

Tiap pilihan: VM dimatikan rapi dan dinyalakan lima kali, lalu BUKU dibangun sekali dengan `docker compose build --no-cache`. Container BUKU dan Portainer dihentikan selama uji.

| CPU | Booting sampai SSH siap | Nilai tengah | Build | Kernel panic |
| --- | --- | --- | --- | --- |
| 2 | 58,7 / 54,6 / 54,5 / 56,3 / 56,6 detik | 56,3 detik | 1.490 detik | 0 dari 5 |
| 4 | 54,5 / 43,2 / 49,6 / 42,6 / 51,1 detik | 49,6 detik | 1.279 detik | 0 dari 5 |
| 8 | 49,7 / 46,4 / 42,5 / 48,4 / 42,7 detik | 46,4 detik | 1.193 detik | 0 dari 5 |

- Dibanding 2 CPU, build 14% lebih cepat dengan 4 CPU dan 20% dengan 8 CPU. Sebagian besar waktunya dipakai memasang paket dan menyusun ekstensi PHP.
- Build hanya diukur sekali per pilihan, unduhan paketnya bergantung pada internet, dan selama itu laptop juga menjalankan tes lain. Selisih beberapa persen tidak berarti.
- Lima kali booting tanpa panic belum membuktikan panic tidak akan terjadi.

**Bawaan tahap 4: 4 CPU.** Sudah dipakai di Task 4.5. Sebagian besar manfaatnya sudah didapat, dan laptop tetap punya sisa CPU untuk IDE. Setelan VM yang sekarang dikembalikan ke 2 CPU.

### Step 5: keputusan

Semua baris Step 2 lulus di ketiga terminal, jadi Task 1.8 tetap memakai `ssh.exe` tanpa pseudo-terminal (ConPTY), dan tahap 1 boleh dimulai. Step 4 menentukan bawaan tahap 4, bukan syarat tahap 1.

## 0B: Hak akses file

Status: selesai, 25 Desember 2026. Diuji dengan image `alpine` pada folder yang dipasang ke `/app`.

| Operasi | Tanpa pengaturan | `chmod -R a+rwX` | `chmod` dan default ACL |
| --- | --- | --- | --- |
| Container root membuat, mengubah, menghapus | berhasil | berhasil | berhasil |
| Container `--user 1234` membuat, mengubah, menghapus | **gagal** | berhasil | berhasil |
| `dev` menimpa file buatan container | berhasil | berhasil | berhasil |
| `dev` menulis dan menghapus di dalam folder buatan container | **gagal** (folder milik root) | **gagal** | berhasil |
| Container `--user 1234` mengubah file yang baru dikirim `tar` | **gagal** | **gagal** | **gagal** |

`sudo -n tar` selalu bisa menimpa, tetapi tidak memperbaiki baris terakhir. Penyebabnya `tar` membawa izin asli file (`rw-rw-r--`), yang mengalahkan default ACL.

**Yang dipakai di tahap 3**, dan sudah diuji berhasil untuk container root maupun `--user 1234`, tanpa `sudo`:

1. Akar proyek: `chmod a+rwX` dan `setfacl -d -m o::rwX` sebelum salinan pertama. Subfolder mewarisinya.
2. Pengiriman: file dikirim dengan izin `a+rwX`, dan `tar` di VM dijalankan dengan `umask 000`.

Untuk proyek lama, keduanya harus diterapkan ke seluruh isi folder. File milik root yang sudah ada memerlukan `sudo`. Program yang sengaja membuat file dengan izin ketat tetap bisa menghasilkan file yang tidak bisa ditulis pengguna lain; ini tidak diuji.

## 0E: SSH.NET

Status: selesai, 25 Desember 2026, SSH.NET 2026.0.1. **Tidak lulus penuh:** perintahnya jauh lebih cepat, tetapi tunnel port-nya kadang memutus respons.

| Yang diukur | `ssh.exe` | SSH.NET |
| --- | --- | --- |
| 20 perintah `true` (nilai tengah) | 1.179 ms | **31 ms**, setelah login sekali 778 ms |
| 24 permintaan HTTP bersamaan (200 KB), 15 putaran | **360 dari 360** | 346 dari 360 |
| Waktu tiap putaran | 1,4 sampai 2,6 detik | 0,5 sampai 4,5 detik |

- Semua kegagalan berbunyi `The response ended prematurely`. Pada dua uji pendek sebelumnya hasilnya 118 dan 115 dari 120, sedangkan `ssh.exe` tidak pernah gagal. Tiga putaran pertama, sesuai langkah rencana, kebetulan lulus semua.
- Koneksi yang ditutup langsung terdeteksi, dan tersambung lagi dalam 1,1 detik.
- Jaringan yang diam **tidak** terdeteksi dalam 30 detik walaupun `KeepAliveInterval` 5 detik. Perintah dengan `CommandTimeout` 5 detik baru gagal setelah 15 detik.

Pemutusan ditiru di perantara lokal di Windows, bukan dengan mematikan jaringan VM.

**Keputusan:** SSH.NET hanya dipakai untuk perintah latar, dengan perintah kecil berbatas waktu untuk memeriksa koneksi. Port tetap lewat `ssh.exe`. Sudah dibuat di Task 2.1.

## 0C: Kunci SSH saat booting pertama

Status: **lulus dengan cara pertama (ISO)**, setelah satu perbaikan. 25 Desember 2026.

Diuji dengan image cloud resmi Ubuntu 24.04 (`https://cloud-images.ubuntu.com/releases/noble/release/ubuntu-24.04-server-cloudimg-amd64.img`, 608 MB, SHA256 cocok), disk baru 10 GB, 2 CPU, RAM 2 GB, dan port 2299.

| Yang diuji | Hasil |
| --- | --- |
| Booting pertama dengan ISO: login memakai kunci baru | berhasil setelah 98 detik |
| `cloud-init status` dan sumbernya | `done`, `nocloud` |
| Akun `dev` | password terkunci, `sudo` tanpa password berjalan |
| Login password SSH | mati |
| Booting kedua tanpa ISO | berhasil setelah 66 detik |

**Perbaikan yang wajib dibawa ke Task 4.3** (sudah dibuat, beserta tesnya)**:** ISO buatan `CDBuilder` 1.0.93 dengan `UseJoliet = true` tidak dikenali cloud-init. Sisa label Joliet diisi byte `20 20`, yang dalam UTF-16 adalah `†`, sehingga Linux membaca labelnya `CIDATA††††`. Kunci tidak terpasang dan tidak ada pesan kesalahan.

- Perbaikannya: setelah ISO dibuat, tulis ulang 32 byte di posisi 17 × 2048 + 40 dengan `CIDATA` yang diisi spasi UTF-16BE.
- Mematikan Joliet tidak membantu, karena nama filenya berubah menjadi `user_data` dan `meta_data`.
- Buat tes yang membaca kembali label itu, supaya perubahan di paketnya ketahuan.

Cara kedua (server HTTP lokal) tidak diuji karena tidak diperlukan.

## 0D: Laptop baru

Dilewati atas permintaan pengguna. Belum diketahui apakah laptop lain mengizinkan program dari folder pengguna, jadi uji ini tetap perlu sebelum aplikasi dibagikan ke tim.

## Uji manual Tahap 1 (Task 9 Step 3), 25 Desember 2026

Memakai proyek BUKU dan `docker.exe` yang terpasang di PATH pengguna.

| Uji | Hasil | Cara |
| --- | --- | --- |
| `docker compose up -d` dari VM mati | Lulus | Pengguna, terminal IntelliJ |
| `exec` interaktif: panah, Tab, Ctrl+C | Lulus | Pengguna di IntelliJ; program uji ConPTY dengan PowerShell dan bash milik Git |
| Terminal penuh dan ukuran jendela di Git Bash (mintty) | Lulus | Jendela mintty uji, tanpa menekan tombol |
| `docker compose up`, lalu Ctrl+C | Lulus | Panel Terminal PowerShell, semua container keluar dengan kode 0 |
| `git switch` ke branch lain lalu kembali | Lulus | File terkirim, lalu terhapus di container |
| `docker compose down` tanpa peringatan | Lulus | 0 peringatan baru dalam 45 detik |
| `docker` ditemukan di jendela baru | Lulus | Dibuka lewat Explorer |

Belum diuji: VS Code (tidak terpasang di laptop ini), serta mengetik langsung di jendela Windows Terminal dan Git Bash. `sh` di image Debian adalah `dash`, yang tidak mendukung panah dan Tab; pakai `bash`.
