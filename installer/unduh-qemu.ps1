# Mengunduh installer resmi QEMU dan mengeluarkan isinya tanpa memasangnya. Butuh 7-Zip.
# Saat mengganti versi, perbarui juga qemu.sha256 dan LISENSI-QEMU.txt.
param([Parameter(Mandatory)][string]$Unduhan, [Parameter(Mandatory)][string]$Ke, [string]$SevenZip = "$env:ProgramFiles\7-Zip\7z.exe")
$ErrorActionPreference = 'Stop'

$name = 'qemu-w64-setup-20261218.exe'
$url = "https://qemu.weilnetz.de/w64/2026/$name"
$sha512 = 'ce9e978ccf715a9cb987c7097ce7e99eb60567af771672eb215895943e89e3e0fa86dafa21394cd4dcfcb9b3f796515c43daa3dd1bef8983917bcc0466a6d2c8'

function Test-Setup([string]$path) { (Test-Path -LiteralPath $path) -and (Get-FileHash -LiteralPath $path -Algorithm SHA512).Hash -eq $sha512 }

if (-not (Test-Path -LiteralPath $SevenZip)) { throw "7-Zip tidak ditemukan: $SevenZip" }
$null = New-Item -ItemType Directory -Force $Unduhan
$setup = Join-Path $Unduhan $name
if (-not (Test-Setup $setup)) {
    & "$env:SystemRoot\System32\curl.exe" --fail --location --silent --show-error --retry 5 --retry-all-errors --connect-timeout 30 --output $setup $url
    if ($LASTEXITCODE) { throw "QEMU tidak bisa diunduh dari $url" }
    if (-not (Test-Setup $setup)) {
        Remove-Item -LiteralPath $setup
        throw "Isi $name berbeda dari yang diharapkan, jadi tidak dipakai."
    }
}
& $SevenZip x $setup "-o$Ke" -y -bso0 -bsp0
if ($LASTEXITCODE) { throw "Isi $name tidak bisa dikeluarkan." }
Write-Output "QEMU siap di $Ke"
