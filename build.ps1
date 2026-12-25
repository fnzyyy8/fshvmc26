# Membangun VM Control dengan .NET 10 SDK.
#   .\build.ps1          membangun dist\VMControl.exe
#   .\build.ps1 -Test    menjalankan tes tanpa VM
#   .\build.ps1 -TestVm  ditambah tes ke VM yang sedang menyala (memakai folder sementara)
#   .\build.ps1 -TestUi  membuka aplikasi sungguhan dan menekan tombolnya (sekitar 4 menit)
#   .\build.ps1 -TestLinks  tombol yang membuka browser dan Remote Desktop
#   .\build.ps1 -TestPower  Stop, Start, dan Restart VM sungguhan. Semua proyek ikut berhenti sekitar 12 menit!
#   .\build.ps1 -Format  merapikan kode C# sesuai .editorconfig
param([switch]$Test, [switch]$TestVm, [switch]$TestUi, [switch]$TestLinks, [switch]$TestPower, [switch]$Format)
$ErrorActionPreference = 'Stop'

# SDK di folder akun (tanpa admin) didahulukan, lalu yang ada di PATH.
$root = "$env:LOCALAPPDATA\Microsoft\dotnet"
$dotnet = "$root\dotnet.exe"
if (Test-Path $dotnet) { $env:DOTNET_ROOT = $root }
else {
    $found = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $found) { throw '.NET 10 SDK belum terpasang. Lihat README.md, bagian Mengubah aplikasi.' }
    $dotnet = $found.Source
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'; $env:DOTNET_NOLOGO = '1'

if ($Format) {
    & $dotnet format "$PSScriptRoot\VmControl.slnx" --severity warn
    exit $LASTEXITCODE
}

# docker.exe disertakan di dalam VMControl.exe, jadi harus dibangun lebih dulu.
& $dotnet publish "$PSScriptRoot\cli\DockerCli.csproj" -c Release -v quiet -o "$PSScriptRoot\artifacts\cli"
if ($LASTEXITCODE) { exit 1 }

if ($Test -or $TestVm -or $TestUi -or $TestLinks -or $TestPower) {
    & $dotnet build "$PSScriptRoot\tests\Tests.csproj" -c Release -v quiet
    if ($LASTEXITCODE) { exit 1 }
    $exe = "$PSScriptRoot\artifacts\bin\Tests\release\Tests.exe"
    $parts = @(''); if ($TestVm) { $parts += 'compose', 'cancel', 'log', 'sync', 'basic', 'conn', 'cli' }
    $active = @()
    $run = foreach ($p in $parts) {
        # VM hanya punya 2 CPU emulasi. Lebih dari tiga bagian sekaligus membuat perintah SSH habis waktu.
        while (($active = @($active | Where-Object { -not $_.HasExited })).Count -ge 3) { Start-Sleep -Milliseconds 300 }
        $log = "$PSScriptRoot\artifacts\test-$(if ($p) { $p } else { 'unit' }).log"
        $o = @{ FilePath = $exe; NoNewWindow = $true; PassThru = $true; RedirectStandardOutput = $log; RedirectStandardError = "$log.err" }
        if ($p) { $o.ArgumentList = $p }
        $x = Start-Process @o; $null = $x.Handle; $active += $x
        [pscustomobject]@{ P = $x; Log = $log }
    }
    $bad = 0
    foreach ($r in $run) { $r.P.WaitForExit(); Get-Content -Encoding UTF8 $r.Log, "$($r.Log).err"; if ($r.P.ExitCode) { $bad = 1 } }
    # Setelah tes lain, bukan bersamaan, supaya VM tidak kelebihan beban.
    $ui = @(); if ($TestUi) { $ui += 'gambar', 'snapshot', 'ui' }; if ($TestLinks) { $ui += 'links' }; if ($TestPower) { $ui += 'power' }
    foreach ($p in $ui) { & $exe $p "$PSScriptRoot\artifacts\ui"; if ($LASTEXITCODE) { $bad = 1 } }
    exit $bad
}

& $dotnet publish "$PSScriptRoot\src\VmControl.csproj" -c Release -r win-x64 --self-contained -v quiet -o "$PSScriptRoot\dist"
if ($LASTEXITCODE) { exit 1 }
Write-Output "Selesai: $PSScriptRoot\dist\VMControl.exe"
