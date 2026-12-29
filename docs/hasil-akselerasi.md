# Hasil uji akselerasi Windows (WHPX)

28 Desember 2026, Intel Core Ultra 7 255H, QEMU 11.2.0, memakai baterai. JARS dijalankan dari salinan disk VM, tanpa internet. VM asli tetap memakai emulasi.

| Uji | Emulasi | WHPX |
| --- | --- | --- |
| Halaman login JARS, dari dalam VM | 0,76 sampai 0,85 detik | 0,05 sampai 0,07 detik |
| `php artisan --version` | 4,0 sampai 4,4 detik | 0,34 sampai 0,39 detik |
| Menyala sampai SSH siap, disk JARS | 63 detik (sekali) | 20 sampai 29 detik (4 kali) |
| Menyala sampai `jars-db` sehat | 89 detik (sekali) | 27 sampai 35 detik (3 kali) |

Perbandingan halaman dan `artisan` tidak sepenuhnya setara: VM emulasi (RAM 6 GB) juga menjalankan Vite dan Reverb, sedangkan salinan (RAM 4 GB) hanya server web, antrean, dan database.

Yang lulus: 64 tabel database utuh, beban CPU 40 detik tanpa kesalahan kernel, empat kali mati rapi, dan disk yang sama menyala lagi dengan emulasi. Saat QEMU dibekukan 60 detik, jam VM tetap cocok.

Yang belum diuji: pemakaian berhari-hari, laptop yang benar-benar tidur, build image, Vite, dan laptop tanpa WHPX.
