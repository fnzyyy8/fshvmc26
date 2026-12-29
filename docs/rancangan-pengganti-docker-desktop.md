# Rancangan: VM Control sebagai pengganti Docker Desktop

Tanggal: 25 Desember 2026
Status: disetujui 25 Desember 2026. Per 26 Desember 2026, Tahap 1 sampai 3 sudah dibuat dan Tahap 4 sebagian. Kemajuan terbaru ada di peta jalan.
Urutan kerja sampai final: [peta-jalan.md](peta-jalan.md). Langkah rinci awal: [tahap 0 dan 1](rencana-tahap-0-dan-1.md).

Tanda **[usulan]** berarti keputusan itu diambil penulis rancangan dan belum dibahas. Yang tahapnya sudah selesai dibuat sesuai usulan itu, kecuali ditulis lain. Silakan dikoreksi.

## 1. Tujuan

Tim akan menerima laptop kantor dengan akun Windows biasa. Docker Desktop dan WSL tidak bisa diandalkan di sana, sedangkan pengembangan aplikasi harus tetap berjalan.

**Ukuran keberhasilan:**

> Developer membuka terminal di folder proyek, mengetik `docker compose up -d`, lalu aplikasinya tampil di browser, seperti di laptop pribadi. Ia tidak pernah memilih OS atau mengatur QEMU dan SSH.

### Yang harus tercapai

1. Laptop kosong menjadi "Docker siap dipakai" lewat satu tombol.
2. `docker` dan `docker compose` bekerja dari terminal Windows mana pun, termasuk terminal IDE.
3. Folder proyek dikenali sendiri, apa pun bahasanya.
4. Port terbuka sendiri dan bisa dibuka lewat `localhost`.
5. File yang dibuat container muncul di folder proyek Windows.
6. Aplikasi datang kosong: tanpa proyek, bahasa, atau setelan khusus.
7. Semuanya berjalan tanpa hak admin dan tanpa bantuan IT.

### Yang tidak dikerjakan

- Mengambil repo. Itu dilakukan lewat IDE masing-masing.
- Membuat `Dockerfile` atau `compose.yaml`. Programmer membuatnya sendiri.
- Template proyek dan pemasangan bahasa di Windows.
- Menembus kebijakan keamanan laptop. Jika sebuah program diblokir, aplikasi menjelaskannya dan berhenti.

### Yang dianggap gagal walaupun fiturnya jalan

- File pekerjaan developer hilang atau tertimpa diam-diam.
- Developer harus memahami VM untuk menyelesaikan pekerjaan sehari-hari.
- Perintah terlihat berhasil padahal kode yang dipakai masih versi lama.

## 2. Keadaan sebelum dikerjakan

Keadaan pada 25 Desember 2026, sebelum Tahap 1. Keadaan terbaru ada di [README](../README.md).

| Kebutuhan | Yang sudah ada | Yang kurang |
| --- | --- | --- |
| VM | `QemuService` menyalakan dan mematikan VM | QEMU, disk, dan kunci SSH harus sudah ada di PC |
| Perintah Docker | `DockerService` lewat SSH | Hanya dari tombol aplikasi atau terminal VM |
| Proyek | Daftar di `config.json` | Didaftarkan manual |
| Port | `TunnelService`, satu proses SSH tiap port | Port diisi manual; 8000, 5173, dan 8080 selalu dibuka |
| File | `ProjectSync`, Windows ke VM | Tidak ada arah balik |
| Bawaan | Pengecualian `/vendor`, `/storage`, `/public/build` | Masih khusus Laravel |

## 3. Pilihan pendekatan

### A. Perintah `docker` buatan sendiri yang berjalan di VM (disarankan)

`docker.exe` kecil di Windows meminta VM Control menyiapkan proyek, lalu menjalankan perintah aslinya di VM melalui SSH, di salinan folder proyek.

- Kelebihan: memakai fondasi yang ada, `./:/app` benar karena foldernya memang ada di VM, dan hot reload bekerja karena file ditulis di disk VM.
- Kekurangan: butuh sinkronisasi dua arah. Ekstensi IDE yang memakai API Docker secara langsung belum terlayani.

### B. Docker CLI asli di Windows ditambah perantara API

CLI resmi berjalan di Windows. Perantara menerjemahkan path Windows di setiap permintaan API.

- Kelebihan: paling mirip Docker Desktop, termasuk untuk ekstensi IDE.
- Kekurangan: perantaranya rumit dan harus mengikuti perubahan API Docker. Sinkronisasi dua arah tetap diperlukan.

### C. Folder Windows dipasang langsung di VM

- Kelebihan: tidak ada salinan file.
- Kekurangan: berbagi folder Windows umumnya butuh admin. Jalur lain lambat di VM emulasi, dan perubahan file sering tidak terdeteksi sehingga hot reload mati.

**Rekomendasi: A.** B bisa ditambahkan kemudian tanpa membuang A.

## 4. Pengalaman pengguna

### Hari pertama

1. Unduh `Setup.exe` dari halaman rilis GitHub, lalu jalankan. Aplikasi terpasang ke folder milik pengguna tanpa admin.
2. Halaman pertama berisi penjelasan singkat dan satu tombol: **Siapkan**.
3. Aplikasi memeriksa laptop, mengambil komponen, membuat VM, dan menguji Docker.
4. Muncul: **"Docker siap dipakai. Buka terminal baru di folder proyek, lalu jalankan docker compose up -d."**

### Setiap hari

```text
PS C:\kerja\toko> docker compose up -d
[VM Control] Menyalakan VM...
[VM Control] Menyalin 312 file...
 ✔ Container toko-db-1   Started
 ✔ Container toko-app-1  Started
[VM Control] app  http://localhost:8000
[VM Control] db   localhost:5432
```

- Baris `[VM Control]` ditulis ke stderr, sehingga keluaran yang dibaca skrip tidak rusak.
- Baris itu hanya muncul jika ada yang perlu diberitahukan.
- Halaman Proyek tetap menampilkan log, pemakaian, dan tombol kendali seperti sekarang.

### Bekerja dalam tim

Kode berpindah antarlaptop hanya lewat GitHub: `pull`, branch, pull request, dan merge seperti biasa, dari IDE masing-masing. VM Control tidak menjalankan perintah Git dan tidak menghubungkan laptop satu dengan yang lain.

- Git berjalan di Windows. VM hanya menyimpan salinan kerja, jadi tidak ada commit dari VM.
- Setelah `git pull` atau pindah branch, isi VM harus sama dengan Windows, termasuk file yang **dihapus**.
- Tiap laptop punya VM, database, dan kunci sendiri. Isi database tidak ikut berpindah lewat GitHub; pakai migrasi dan seeder seperti biasa.

## 5. Rancangan komponen

### 5.1 Perintah `docker`

Program konsol terpisah bernama `docker.exe`, karena VM Control sendiri adalah aplikasi berjendela. Letaknya `%LOCALAPPDATA%\VMControl\bin`, dan folder itu ditambahkan ke PATH milik pengguna.

Alur:

1. Hubungi VM Control lewat named pipe yang hanya bisa dibuka oleh akun yang sama. Jika aplikasinya belum berjalan, buka dalam mode tray.
2. Kirim argumen dan folder saat ini.
3. VM Control menyalakan VM bila perlu, mengenali proyek, dan menyelesaikan sinkronisasi. Progresnya dikirim ke terminal.
4. `docker.exe` menjalankan `ssh.exe` di terminal yang sama, sehingga warna, input, dan `docker exec -it` bekerja normal.
5. Setelah selesai, VM Control mengambil file baru dari VM dan memperbarui port. Barulah `docker.exe` keluar dengan **kode keluar yang sama** seperti perintah aslinya.

Aturan:

- Perintah tanpa folder, seperti `docker ps`, tidak mendaftarkan proyek dan tidak melakukan sinkronisasi.
- `compose` dan `build`, serta perintah yang memakai path lokal seperti `run -v` dan `cp`, membutuhkan proyek.
- Path Windows di dalam proyek diterjemahkan ke path VM. Path di luar proyek ditolak dengan pesan yang menyebut path tersebut.
- Jika sinkronisasi gagal, perintah **tidak dijalankan**, supaya kode lama tidak terpakai tanpa disadari.
- Ctrl+C harus menghentikan proses di VM, bukan hanya koneksinya.
- Variabel lingkungan Windows yang dirujuk file compose, serta yang diawali `COMPOSE_`, ikut dikirim. Yang lain tidak. **[usulan]**
- Beberapa terminal boleh berjalan bersamaan. Penguncian dilakukan per proyek dan hanya selama sinkronisasi, bukan lewat `IsBusy` yang mengunci seluruh aplikasi.
- Jika sudah ada `docker` lain di PATH, beri tahu pengguna karena PATH sistem didahulukan oleh Windows.

### 5.2 Pengenalan proyek otomatis

Urutan menentukan akar proyek:

1. Proyek terdaftar yang memuat folder saat ini.
2. Folder induk terdekat yang memiliki `.git`.
3. Folder induk terdekat yang memiliki file Compose atau `Dockerfile`.
4. Selain itu, tampilkan pesan bahwa foldernya belum bisa dikenali.

Pengaman:

- Tolak akar drive, folder profil pengguna, Desktop, Documents, Downloads, dan folder sistem sebagai akar proyek.
- Minta konfirmasi di terminal jika salinan pertama lebih dari 1 GB atau 50.000 file. Jika terminalnya tidak interaktif, berhenti dengan pesan. **[usulan]**
- Nama folder VM dibuat unik jika dua proyek bernama sama.

Perintah boleh dijalankan dari subfolder. Karena itu, pencocokan container ke proyek harus memakai awalan path, bukan kesamaan persis seperti sekarang.

### 5.3 Sinkronisasi dua arah

Ini bagian paling berisiko. Prinsipnya: **lebih baik menyisakan dua versi daripada kehilangan satu.**

VM Control menyimpan catatan keadaan terakhir yang sudah sama (ukuran, waktu, dan hash bila perlu), lalu membandingkan tiga pihak:

| Windows | VM | Tindakan |
| --- | --- | --- |
| Berubah | Tetap | Kirim ke VM |
| Tetap | Berubah | Ambil ke Windows |
| Berubah | Berubah, isi sama | Perbarui catatan saja |
| Berubah | Berubah, isi berbeda | Versi Windows dipakai, versi VM disimpan di folder konflik, pengguna diberi tahu |
| Dihapus | Tetap | Hapus di VM |
| Tetap | Dihapus | Pindahkan versi Windows ke folder pemulihan |
| Dihapus | Berubah | Ambil versi VM ke Windows |
| Berubah | Dihapus | Kirim versi Windows ke VM |

Pengaman:

- Folder konflik dan pemulihan berada di `%LOCALAPPDATA%\VMControl` dan disimpan 14 hari. **[usulan]**
- Tanpa catatan yang sah, misalnya setelah snapshot dikembalikan atau folder VM hilang, tidak ada penghapusan otomatis. File hanya digabungkan.
- Penghapusan **dari VM ke Windows** yang melebihi 100 file atau separuh proyek harus dikonfirmasi. **[usulan]** Arah sebaliknya tidak perlu, karena pindah branch memang bisa menghapus banyak file dan salinan di VM belum diubah.
- Selama Git sedang bekerja (`index.lock` ada), sinkronisasi menunggu, supaya isi dua branch tidak tercampur.
- Skrip Linux yang berakhiran baris Windows (CRLF) dilaporkan, karena sering gagal dijalankan container. Solusinya aturan `.gitattributes` di repo, misalnya `*.sh text eol=lf`.
- File hasil ambil ditulis ke file sementara lalu diganti sekaligus, dan tidak boleh memicu pengiriman balik.
- Nama yang tidak sah di Windows, atau hanya berbeda huruf besar dan kecil, dilewati dan dilaporkan.

Yang tidak disalin:

- `.git`.
- **Folder** yang diabaikan `.gitignore`, misalnya `node_modules`, `vendor`, atau `.venv`. Folder ini hidup di VM. Aturan ini membuat aplikasi tidak perlu mengenal bahasa tertentu.
- **File** yang diabaikan, seperti `.env`, tetap disalin karena dibutuhkan aplikasi.
- Jika tidak ada `.gitignore`, hanya `node_modules`, `.venv`, dan `__pycache__` yang dilewati. **[usulan]**
- File di VM yang tidak boleh dibaca akun VM, misalnya data database, dilewati.

Untuk autocomplete IDE, sediakan tombol **Ambil folder dependensi** yang menyalin folder seperti `vendor` satu kali ke Windows. Folder itu bisa berisi program khusus Linux, jadi hanya untuk dibaca IDE.

**Hak akses file:** Docker Desktop membuat file proyek bisa ditulis oleh hampir semua container. Di Ubuntu tidak demikian, sehingga container non-root bisa gagal menulis. Folder proyek di VM karena itu dibuat bisa ditulis semua pengguna di dalam VM, termasuk file baru. Sinkronisasi juga harus bisa memperbarui file yang dibuat container sebagai root.

**Deteksi perubahan:** Windows memakai `FileSystemWatcher` yang sudah ada. VM memakai pemantau file yang mengirim perubahan lewat SSH. Perbandingan penuh menjadi cadangan saat antrean penuh atau koneksi terputus.

### 5.4 Port otomatis

- Port dibaca dari container yang berjalan, bukan dari isian pengguna. Perubahan dipantau lewat `docker events`.
- Port dibuka di `127.0.0.1` dan `::1`, sehingga `localhost` selalu bekerja. Jika IPv6 mati, cukup `127.0.0.1`.
- Port tidak pernah dibuka ke jaringan kantor.
- Daftar tetap 8000, 5173, dan 8080 dihapus.
- Jika port sudah dipakai, sebutkan nama programnya. Jangan diam-diam memakai port lain.
- Tautan `http://` hanya ditampilkan jika port menjawab HTTP atau HTTPS. Selain itu tampil sebagai `localhost:5432`.
- UDP tidak didukung.

### 5.5 Penyiapan satu tombol

Langkah, masing-masing bisa diulang atau dilanjutkan jika terputus:

1. **Periksa laptop:** RAM, ruang disk, OpenSSH bawaan Windows, izin menjalankan program dari folder pengguna, dan koneksi internet.
2. **Tentukan sumber daya.** Laptop tim sama dengan laptop saat ini: 16 inti, 32 GB RAM. Bawaannya **4 CPU dan 12 GB RAM**, paling banyak separuh RAM laptop. Usulan semula 8 CPU, tetapi [pengukuran Tahap 0](hasil-tahap-0.md) menunjukkan sebagian besar manfaatnya sudah didapat dengan 4.
3. **Ambil komponen** dari cache, lalu internet.
4. **Buat identitas baru:** kunci SSH dibuat di laptop itu. Kunci publiknya dimasukkan ke VM saat booting pertama.
5. **Pilih port internal** yang kosong untuk SSH, bukan selalu 2222.
6. **Nyalakan dan uji:** login SSH, `docker info`, lalu jalankan container uji kecil.
7. **Pasang perintah `docker`** ke PATH pengguna.

VM berisi Ubuntu, Docker, dan Compose saja. Sinkronisasi memakai perl bawaan Ubuntu. Tidak ada proyek, password, atau kunci. Portainer dan desktop Ubuntu tidak disertakan, dan tombolnya hanya muncul jika layanannya ada.

Proxy Windows dan sertifikat perusahaan yang sudah dipercaya akun tersebut diterapkan ke VM, supaya `docker pull` tetap jalan. Proxy yang meminta login belum didukung.

### 5.6 Sumber komponen

Tidak ada folder bersama. Setiap laptop memasang sendiri dari dua sumber:

| Komponen | Sumber |
| --- | --- |
| VM Control dan QEMU portable, dalam satu `Setup.exe` | Halaman rilis GitHub, diunduh lewat browser |
| Image Ubuntu | Situs resmi Ubuntu, diunduh aplikasi |
| Docker dan Compose | Repositori resmi, dipasang otomatis lewat SSH setelah booting pertama |

- Installer diunduh lewat browser supaya repo privat tetap bisa dipakai tanpa menyimpan token GitHub di aplikasi.
- Alamat, versi, dan hash image Ubuntu tertanam di aplikasi. File yang hash-nya tidak cocok ditolak. Karena itu tidak diperlukan manifest atau kunci penandatangan.
- Unduhan bisa dilanjutkan dan disimpan di cache laptop.
- Jika rilisnya publik, aplikasi memeriksa versi baru sendiri. Jika privat, Setelan menyediakan tombol **Buka halaman rilis**.
- Rilis tidak boleh berisi disk VM, `config.json`, atau kunci SSH milik siapa pun.
- Image Ubuntu baru hanya untuk VM baru. VM yang sudah berisi data tidak diganti otomatis.
- Penyiapan pertama membutuhkan internet.

### 5.7 Panduan di dalam aplikasi

Satu halaman **Panduan**, bisa dibaca sebelum VM siap:

1. Mengapa Docker Desktop dan WSL tidak dipakai di laptop ini.
2. Cara kerja harian: buka terminal, jalankan Compose, buka browser.
3. Bekerja dengan GitHub: apa yang terjadi setelah `pull` atau pindah branch, kapan perlu `--build`, dan contoh `.gitattributes`.
4. Yang berbeda dari laptop pribadi (bagian 6).
5. Masalah umum dan jalan keluarnya.

Pesan error memakai pola yang sama: apa yang terjadi, lalu apa yang harus dilakukan.

### 5.8 Keamanan

- Port Docker 2375 tidak aktif untuk pemasangan baru, karena siapa pun di laptop itu dapat memakainya tanpa password. Setelan pengguna lama tidak diubah.
- Named pipe hanya bisa dibuka akun yang sama.
- Hasil `docker login` tersimpan di dalam VM. Panduan harus menyebutkannya, dan ekspor VM harus memperingatkan bahwa data login ikut terbawa.

## 6. Perbedaan yang tetap ada

Hal berikut disampaikan terus terang di panduan:

- Build dan aplikasi berat lebih lambat jika laptop tidak menyediakan akselerasi Windows (WHPX), karena CPU VM lalu diemulasikan.
- Perintah pertama setelah laptop menyala harus menunggu VM booting.
- Folder dependensi berada di VM, kecuali diambil secara manual.
- `host.docker.internal` ditambahkan VM Control untuk container dari `docker compose`, tidak untuk `docker run`.
- Ekstensi IDE yang langsung memakai API Docker belum didukung. Perintah dari terminal IDE tetap bekerja.
- Port UDP tidak bisa dibuka dari Windows.

## 7. Pengguna yang sudah ada

- `config.json`, VM, dan proyek lama tetap dipakai. Penyiapan tidak pernah menimpa disk VM yang ada.
- Pengecualian proyek lama dipertahankan. Aturan `.gitignore` hanya untuk proyek baru.
- Sinkronisasi dua arah pada proyek lama dimulai tanpa catatan, jadi tidak ada penghapusan pada proses pertama.
- VM lama tidak perlu dipasangi apa pun: pemantau file memakai perl yang sudah ada di Ubuntu. Jika tidak bisa berjalan, dipakai perbandingan penuh.

## 8. Uji coba kecil sebelum membangun

Semua sudah diuji kecuali baris pertama, yang menunggu laptop baru. Hasilnya ada di [hasil-tahap-0.md](hasil-tahap-0.md).

| Yang diuji | Mengapa penting | Jika gagal |
| --- | --- | --- |
| Mengunduh dan menjalankan QEMU serta program tanpa tanda tangan di laptop baru pertama | Laptop saat ini mengizinkannya, tetapi file hasil unduhan browser bisa diperlakukan berbeda | Rancangan harus ditinjau ulang; pemblokiran tidak diakali |
| `docker.exe` ke `ssh.exe` dengan warna, input, Ctrl+C, dan kode keluar | Inti pengalaman pengguna | Gunakan pseudo-terminal Windows |
| Sinkronisasi balik dengan file milik root dan container non-root | Sumber error yang sulit dipahami | Batasi arah balik ke perintah tertentu |
| Memasukkan kunci SSH saat booting pertama tanpa admin | Syarat image tanpa kunci bersama | Coba cara penyerahan data cloud-init lainnya |
| Waktu booting dan salinan pertama | Menentukan kenyamanan harian | Nyalakan VM saat login Windows |
| Kecepatan build dengan 2, 4, dan 8 CPU | Laptop punya 16 inti, VM sekarang hanya memakai 2 | Pakai jumlah CPU tercepat yang stabil |

## 9. Tahapan

Tiap tahap berguna sendiri dan mendapat rencana kerja terpisah.

| Tahap | Isi | Selesai jika |
| --- | --- | --- |
| 0 | Uji coba bagian 8 | Semua baris punya hasil tertulis |
| 1 | Perintah `docker`, pengenalan proyek, aturan `.gitignore`, penghapusan file mengikuti Git, penguncian per proyek | `docker compose up -d` berjalan dari terminal IDE pada PC sekarang |
| 2 | Port otomatis dan `localhost` | Aplikasi terbuka tanpa mengisi port |
| 3 | Sinkronisasi dua arah | Semua baris tabel 5.3 lulus tes |
| 4 | Penyiapan satu tombol dan paket rilis GitHub | Laptop kosong siap tanpa bantuan |
| 5 | Panduan dan pembersihan bawaan Laravel | Orang baru berhasil hanya dengan membaca panduan |

Jika laptop kantor datang lebih cepat, tahap 4 bisa didahulukan. Dukungan ekstensi IDE (pendekatan B) dipertimbangkan setelah tahap 5.

## 10. Pengujian akhir

Dilakukan dengan akun Windows standar pada PC tanpa QEMU, WSL, dan Docker:

1. Dari menjalankan aplikasi sampai "Docker siap dipakai", tanpa pertanyaan teknis dan tanpa permintaan admin.
2. Tiga proyek dengan bahasa berbeda, salah satunya memakai database, berjalan dengan `docker compose up -d` dan terbuka lewat `localhost`.
3. Mengubah kode di IDE terlihat di browser.
4. File yang dibuat `docker compose exec` muncul di Windows.
5. File yang diubah di kedua sisi tidak hilang.
6. `docker compose run` yang gagal mengembalikan kode keluar yang sama.
7. Setelah `git pull` atau pindah branch, isi folder di VM sama dengan Windows, termasuk file yang dihapus.
8. Penyiapan yang diputus di tengah jalan bisa dilanjutkan.
9. Kunci SSH dua laptop berbeda.

## 11. Keputusan

1. **Perubahan kode:** lewat GitHub seperti biasa. Untuk file yang berubah di Windows dan VM sekaligus, versi Windows yang dipakai dan versi VM disimpan sebagai cadangan.
2. **Folder bersama:** tidak ada. Setiap laptop memasang dan menjalankan VM Control sendiri.
3. **Spesifikasi laptop:** sama dengan laptop saat ini (Intel Core Ultra 7 255H, 16 inti, 32 GB RAM).
