# Membangun VM Control dengan .NET 10 SDK.
#   .\build.ps1          membangun dist\VMControl.exe
#   .\build.ps1 -Test    menjalankan tes tanpa VM
#   .\build.ps1 -TestVm  ditambah tes ke VM yang sedang menyala (memakai folder sementara)
#   .\build.ps1 -TestUi  membuka aplikasi sungguhan dan menekan tombolnya (sekitar 4 menit)
#   .\build.ps1 -TestLinks  tombol yang membuka browser dan Remote Desktop
#   .\build.ps1 -TestPower  Stop, Start, dan Restart VM sungguhan. Semua proyek ikut berhenti sekitar 12 menit!
#   .\build.ps1 -Pack    membuat installer di artifacts\paket\rilis. Butuh folder QEMU, lihat README.md.
#   .\build.ps1 -Format  merapikan kode C# sesuai .editorconfig
param([switch]$Test, [switch]$TestVm, [switch]$TestUi, [switch]$TestLinks, [switch]$TestPower, [switch]$Format,
    [switch]$Pack, [string]$Qemu = "$env:LOCALAPPDATA\qemu-ubuntu\qemu", [string]$PackId = 'VMControlApp', [string]$PackTitle = 'VM Control', [string]$PackVersion, [string]$PackReleases)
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

$project = [xml](Get-Content "$PSScriptRoot\src\VmControl.csproj")
$version = if ($PackVersion) { $PackVersion } else { $project.SelectSingleNode('//Version').InnerText }

# docker.exe disertakan di dalam VMControl.exe, jadi harus dibangun lebih dulu.
& $dotnet publish "$PSScriptRoot\cli\DockerCli.csproj" -c Release -v quiet "-p:Version=$version" -o "$PSScriptRoot\artifacts\cli"
if ($LASTEXITCODE) { exit 1 }

if ($Test -or $TestVm -or $TestUi -or $TestLinks -or $TestPower) {
    & $dotnet build "$PSScriptRoot\tests\Tests.csproj" -c Release -v quiet
    if ($LASTEXITCODE) { exit 1 }
    $exe = "$PSScriptRoot\artifacts\bin\Tests\release\Tests.exe"
    $parts = @(''); if ($TestVm) { $parts += 'compose', 'cancel', 'log', 'sync', 'basic', 'conn', 'cli', 'port', 'jaga', 'vmc' }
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

if ($Pack) {
    # PackId bukan VMControl: Velopack memasang ke %LOCALAPPDATA%\<PackId> dan menghapus folder itu saat dicopot,
    # sedangkan %LOCALAPPDATA%\VMControl berisi setelan pengguna.
    if ($PackId -eq 'VMControl') { throw 'PackId tidak boleh VMControl: setelan pengguna bisa ikut terhapus.' }
    $out = "$PSScriptRoot\artifacts\paket"
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    $releases = if ($PackReleases) { $PackReleases } else { $project.SelectSingleNode('//ReleasesUrl').InnerText }
    if (-not $releases) { Write-Warning 'ReleasesUrl di src\VmControl.csproj masih kosong, jadi tombol halaman rilis tidak tampil.' }
    & $dotnet publish "$PSScriptRoot\src\VmControl.csproj" -c Release -r win-x64 --self-contained -v quiet "-p:Version=$version" "-p:ReleasesUrl=$releases" -o "$out\app"
    if ($LASTEXITCODE) { exit 1 }
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$PSScriptRoot\installer\siapkan.ps1" -App "$out\app" -Qemu $Qemu -Daftar "$PSScriptRoot\installer\qemu.sha256" -Ke "$out\isi"
    if ($LASTEXITCODE) { exit 1 }
    # DLL yang kurang tidak selalu terlihat dari daftar impornya, jadi dicoba sungguhan.
    $try = Start-Process "$out\isi\qemu\qemu-system-x86_64.exe" -ArgumentList '--version' -WindowStyle Hidden -PassThru
    $null = $try.Handle
    if (-not $try.WaitForExit(30000)) { $try.Kill(); throw 'QEMU di dalam paket tidak bisa berjalan. Periksa installer\qemu.sha256.' }
    if ($try.ExitCode) { throw "QEMU di dalam paket tidak bisa berjalan (kode $($try.ExitCode)). Periksa installer\qemu.sha256." }
    Push-Location $PSScriptRoot
    try {
        & $dotnet tool restore
        if ($LASTEXITCODE) { exit 1 }
        $env:DOTNET_ROLL_FORWARD = 'Major' # vpk dibuat untuk .NET yang lebih lama
        & $dotnet tool run vpk -- pack --packId $PackId --packTitle $PackTitle --packVersion $version --runtime win-x64 --packDir "$out\isi" --mainExe VMControl.exe --icon "$PSScriptRoot\assets\app.ico" --outputDir "$out\rilis" --noPortable
        if ($LASTEXITCODE) { exit 1 }
    }
    finally { Pop-Location; $env:DOTNET_ROLL_FORWARD = $null }
    Get-ChildItem "$out\rilis" | ForEach-Object { '{0}  {1:N0} MB' -f $_.FullName, ($_.Length / 1MB) }
    exit 0
}

& $dotnet publish "$PSScriptRoot\src\VmControl.csproj" -c Release -r win-x64 --self-contained -v quiet -o "$PSScriptRoot\dist"
if ($LASTEXITCODE) { exit 1 }
Write-Output "Selesai: $PSScriptRoot\dist\VMControl.exe"
