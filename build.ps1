# Membangun VM Control dengan compiler bawaan Windows. Tidak perlu instalasi atau hak admin.
#   .\build.ps1          membangun aplikasi
#   .\build.ps1 -Test    menjalankan tes unit (tanpa VM)
#   .\build.ps1 -TestVm  ditambah tes ke VM yang sedang menyala (memakai folder sementara)
param([switch]$Test, [switch]$TestVm)
$ErrorActionPreference = 'Stop'
$fw  = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$out = Join-Path $PSScriptRoot 'dist'
New-Item -ItemType Directory -Force $out | Out-Null
$common = '/nologo', '/codepage:65001', '/platform:x64', '/optimize+', '/warn:4', "/lib:$fw\WPF",
          '/r:System.dll', '/r:System.Core.dll', '/r:System.Web.Extensions.dll'
$core = 'Config.cs', 'Vm.cs', 'Sync.cs', 'TarWriter.cs', 'Docker.cs' | ForEach-Object { "$PSScriptRoot\src\$_" }

if ($Test -or $TestVm) {
    & "$fw\csc.exe" $common /r:System.Management.dll /target:exe "/out:$out\tests.exe" $core "$PSScriptRoot\tests\Tests.cs"
    if ($LASTEXITCODE) { exit 1 }
    $parts = @(""); if ($TestVm) { $parts += "basic", "sync", "compose", "cancel", "conn", "log" }
    $run = foreach ($p in $parts) {
        $log = "$out\test-$(if ($p) { $p } else { 'unit' }).log"
        $o = @{ FilePath = "$out\tests.exe"; NoNewWindow = $true; PassThru = $true; RedirectStandardOutput = $log; RedirectStandardError = "$log.err" }
        if ($p) { $o.ArgumentList = $p }
        $x = Start-Process @o; $null = $x.Handle
        [pscustomobject]@{ P = $x; Log = $log }
    }
    $bad = 0
    foreach ($r in $run) { $r.P.WaitForExit(); Get-Content -Encoding UTF8 $r.Log, "$($r.Log).err"; if ($r.P.ExitCode) { $bad = 1 } }
    exit $bad
}

& "$fw\csc.exe" $common /target:winexe "/out:$out\VMControl.exe" "/win32manifest:$PSScriptRoot\src\app.manifest" "/win32icon:$PSScriptRoot\assets\app.ico" "/res:$PSScriptRoot\assets\app.ico,app.ico" `
    /r:PresentationFramework.dll /r:PresentationCore.dll /r:WindowsBase.dll /r:System.Xaml.dll /r:System.Xml.dll `
    /r:Microsoft.VisualBasic.dll /r:Microsoft.CSharp.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll `
    "/res:$PSScriptRoot\src\MainWindow.xaml,MainWindow.xaml" "/res:$PSScriptRoot\src\ProjectWindow.xaml,ProjectWindow.xaml" `
    "/res:$PSScriptRoot\src\Theme.xaml,Theme.xaml" $core "$PSScriptRoot\src\App.cs" "$PSScriptRoot\src\MainWindow.cs" "$PSScriptRoot\src\ProjectPage.cs"
if ($LASTEXITCODE) { exit 1 }
Write-Output "Selesai: $out\VMControl.exe"
