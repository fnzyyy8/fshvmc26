# Membangun VM Control dengan .NET 10 SDK.
#   .\build.ps1          membangun dist\VMControl.exe
#   .\build.ps1 -Test    menjalankan tes tanpa VM
#   .\build.ps1 -TestVm  ditambah tes ke VM yang sedang menyala (memakai folder sementara)
param([switch]$Test, [switch]$TestVm)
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

if ($Test -or $TestVm) {
    & $dotnet build "$PSScriptRoot\tests\Tests.csproj" -c Release -v quiet
    if ($LASTEXITCODE) { exit 1 }
    $exe = "$PSScriptRoot\artifacts\bin\Tests\release\Tests.exe"
    $parts = @(''); if ($TestVm) { $parts += 'basic', 'sync', 'compose', 'cancel', 'conn', 'log' }
    $run = foreach ($p in $parts) {
        $log = "$PSScriptRoot\artifacts\test-$(if ($p) { $p } else { 'unit' }).log"
        $o = @{ FilePath = $exe; NoNewWindow = $true; PassThru = $true; RedirectStandardOutput = $log; RedirectStandardError = "$log.err" }
        if ($p) { $o.ArgumentList = $p }
        $x = Start-Process @o; $null = $x.Handle
        [pscustomobject]@{ P = $x; Log = $log }
    }
    $bad = 0
    foreach ($r in $run) { $r.P.WaitForExit(); Get-Content -Encoding UTF8 $r.Log, "$($r.Log).err"; if ($r.P.ExitCode) { $bad = 1 } }
    exit $bad
}

& $dotnet publish "$PSScriptRoot\src\VmControl.csproj" -c Release -v quiet -o "$PSScriptRoot\dist"
if ($LASTEXITCODE) { exit 1 }
Write-Output "Selesai: $PSScriptRoot\dist\VMControl.exe"
