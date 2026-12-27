# Mengumpulkan isi installer: VM Control, QEMU, dan lisensinya. Dipanggil oleh build.ps1 -Pack.
# QEMU hanya diambil dari daftar, dan isinya harus sama persis dengan installer resminya.
param([Parameter(Mandatory)][string]$App, [Parameter(Mandatory)][string]$Qemu, [Parameter(Mandatory)][string]$Daftar, [Parameter(Mandatory)][string]$Ke)
$ErrorActionPreference = 'Stop'

function Stop-Pack([string]$text) { [Console]::Error.WriteLine($text); exit 1 }

if (Test-Path -LiteralPath $Ke) { Remove-Item -LiteralPath $Ke -Recurse -Force }
$null = New-Item -ItemType Directory -Force $Ke
Copy-Item -Path (Join-Path $App '*') -Destination $Ke -Recurse -Force

foreach ($line in Get-Content -LiteralPath $Daftar) {
    if (-not $line.Trim()) { continue }
    $hash, $name = $line -split '  ', 2
    $from = Join-Path $Qemu $name
    if (-not (Test-Path -LiteralPath $from -PathType Leaf)) { Stop-Pack "File QEMU tidak ada: $from" }
    $to = Join-Path (Join-Path $Ke 'qemu') $name
    $null = New-Item -ItemType Directory -Force (Split-Path $to)
    Copy-Item -LiteralPath $from -Destination $to
    if ((Get-FileHash -LiteralPath $to -Algorithm SHA256).Hash -ne $hash) { Stop-Pack "Isi file QEMU berbeda dari installer resminya: $name" }
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LISENSI-QEMU.txt') -Destination $Ke

# Milik satu orang atau satu VM, jadi tidak boleh ikut dibagikan.
$private = '*.qcow2', 'id_ed25519*', 'known_hosts*', 'config.json*', '.env*'
$found = @(Get-ChildItem -LiteralPath $Ke -Recurse -Force -File | Where-Object { $n = $_.Name; $private | Where-Object { $n -like $_ } })
if ($found) { Stop-Pack ('File pribadi tidak boleh ikut ke installer: ' + (($found | ForEach-Object { $_.Name }) -join ', ')) }

# Path folder akun yang membangun bisa tertanam di program lewat informasi debug.
foreach ($file in Get-ChildItem -LiteralPath $App -Recurse -Force -File) {
    $text = [Text.Encoding]::GetEncoding(28591).GetString([IO.File]::ReadAllBytes($file.FullName))
    foreach ($encoding in [Text.Encoding]::GetEncoding(28591), [Text.Encoding]::Unicode) {
        # Teks UTF-16 bisa mulai di posisi ganjil, jadi yang dicari adalah bytenya.
        $path = [Text.Encoding]::GetEncoding(28591).GetString($encoding.GetBytes($env:USERPROFILE))
        if ($text.IndexOf($path, [StringComparison]::OrdinalIgnoreCase) -ge 0) { Stop-Pack "Path folder akun tertanam di dalam $($file.Name)" }
    }
}
