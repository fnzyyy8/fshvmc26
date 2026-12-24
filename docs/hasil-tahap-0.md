# Hasil Tahap 0

Langkah ujinya ada di [rencana-tahap-0-dan-1.md](rencana-tahap-0-dan-1.md).

## 0A: Terminal, waktu, dan jumlah CPU

Status: sebagian. Step 1, 2, dan 5 selesai. Step 3 terisi, kecuali waktu booting yang masih perkiraan. Step 4 belum dikerjakan.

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
| VM dari mati sampai SSH siap | belum diukur tiga kali | **sekitar 50 detik** (perkiraan) |

- Tujuh `ssh @s true` berikutnya berkisar 1,37 sampai 1,76 detik.
- Salinan memakai kode `ProjectSync` aplikasi ke folder VM baru yang dihapus sesudahnya. File yang sama dibaca berulang, jadi cache Windows bisa membantu salinan kedua dan ketiga.
- BUKU adalah satu-satunya proyek terdaftar dan tergolong kecil. Waktu untuk proyek besar belum diketahui.
- Perkiraan booting berasal dari dua sumber, tanpa mematikan VM. Log aplikasi mencatat 52 detik pada satu Start (24 Desember, 23:31:52 sampai 23:32:44). Boot yang sekarang: 5 detik sampai kernel mulai, lalu 42 detik sampai `sshd` siap. Di delapan boot terakhir yang tercatat, `sshd` siap 32 sampai 43 detik setelah kernel mulai, kecuali satu yang 89 detik.

**Arti untuk tahap berikutnya:** jika `docker.exe` membandingkan file dulu lalu membuka SSH baru, tambahannya sekitar 3 detik per perintah. Uji 0E (satu koneksi SSH.NET) karena itu layak dikerjakan segera setelah 0A.

### Step 4: jumlah CPU

Belum diukur. Perlu mematikan dan menyalakan VM berkali-kali.

### Step 5: keputusan

Semua baris Step 2 lulus di ketiga terminal, jadi Task 1.8 tetap memakai `ssh.exe` tanpa pseudo-terminal (ConPTY), dan tahap 1 boleh dimulai. Step 4 menentukan bawaan tahap 4, bukan syarat tahap 1.
