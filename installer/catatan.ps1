# Menyiapkan file rilis: installer bernama vmc-x.x.x-setup.exe, hash-nya, dan catatan rilis.
param([Parameter(Mandatory)][string]$Versi, [Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Ke)
$ErrorActionPreference = 'Stop'

$file = "vmc-$Versi-setup.exe"
$null = New-Item -ItemType Directory -Force $Ke
$target = Join-Path (Resolve-Path -LiteralPath $Ke) $file
Copy-Item -LiteralPath $Setup -Destination $target -Force
$hash = (Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$target.sha256", "$hash  $file`n")
# Dibaca aplikasi di semua laptop untuk mengingatkan versi besar.
[IO.File]::WriteAllText((Join-Path (Split-Path $target) 'versi.json'), "{`"versi`":`"$Versi`"}`n")
$text = @"
## Memasang atau memperbarui

1. Unduh **$file** di bawah, lalu jalankan. Tidak perlu hak admin.
2. Untuk memperbarui, tunggu pekerjaan yang berjalan selesai, jalankan installernya, lalu tekan **Update**. Setelan, proyek, dan VM tetap ada.

Installer ini belum bertanda tangan digital, jadi Windows bisa menampilkan peringatan saat pertama kali dibuka.

SHA-256: ``$hash``

"@
# Yang baru di versi ini, jika ditulis.
$new = "$PSScriptRoot\..\docs\rilis\$Versi.md"
if (Test-Path -LiteralPath $new) { $text = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $new)) + $text }
[IO.File]::WriteAllText((Join-Path (Split-Path $target) 'catatan.md'), $text.Replace("`r`n", "`n"))
