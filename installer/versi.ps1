# Memeriksa nama rilis dan mengembalikan nomor versinya: vmc-3.0.0 menjadi 3.0.0. Dipakai oleh .github\workflows\rilis.yml.
param([Parameter(Mandatory)][string]$Nama, [string]$Tags = '')
$ErrorActionPreference = 'Stop'

function Read-Version([string]$name) {
    # Tanpa nol di depan: 3.01.0 dan 3.1.0 adalah versi yang sama bagi Windows.
    if ($name -cmatch '\Avmc-((0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4})\.(0|[1-9]\d{0,4}))\z') { [version]$Matches[1] }
}

$new = Read-Version $Nama
if (-not $new) { [Console]::Error.WriteLine("Nama rilis harus berbentuk vmc-x.x.x, misalnya vmc-3.0.0. Yang diterima: $Nama"); exit 1 }
$last = $Tags -split '\s+' | Where-Object { $_ -and $_ -cne $Nama } | ForEach-Object { Read-Version $_ } | Sort-Object | Select-Object -Last 1
if ($last -and $new -le $last) { [Console]::Error.WriteLine("Versi $new tidak lebih baru dari vmc-$last. Naikkan nomornya."); exit 1 }
"$new"
