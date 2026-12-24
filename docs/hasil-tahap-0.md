# Hasil Tahap 0

Langkah ujinya ada di [rencana-tahap-0-dan-1.md](rencana-tahap-0-dan-1.md).

## 0A: Terminal, waktu, dan jumlah CPU

Status: selesai.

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

**Saran bawaan tahap 4: 4 CPU.** Sebagian besar manfaatnya sudah didapat, dan laptop tetap punya sisa CPU untuk IDE. Setelan VM yang sekarang dikembalikan ke 2 CPU.

### Step 5: keputusan

Semua baris Step 2 lulus di ketiga terminal, jadi Task 1.8 tetap memakai `ssh.exe` tanpa pseudo-terminal (ConPTY), dan tahap 1 boleh dimulai. Step 4 menentukan bawaan tahap 4, bukan syarat tahap 1.
