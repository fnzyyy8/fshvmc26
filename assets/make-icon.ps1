# Menggambar logo VM Control ke assets\app.ico (semua ukuran) dan assets\logo.png.
#   .\assets\make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
function New-Logo([int]$n) {
    $b = New-Object Drawing.Bitmap $n, $n, ([Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [Drawing.Graphics]::FromImage($b); $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    # Ukuran kecil: tepi lebih tipis dan kubus lebih besar supaya tetap terbaca.
    $small = $n -le 24
    $m = if ($small) { 0 } else { $n * 0.03 }; $w = $n - 2 * $m; $d = $w * 0.44
    $tile = New-Object Drawing.Drawing2D.GraphicsPath
    $tile.AddArc($m, $m, $d, $d, 180, 90); $tile.AddArc($m + $w - $d, $m, $d, $d, 270, 90)
    $tile.AddArc($m + $w - $d, $m + $w - $d, $d, $d, 0, 90); $tile.AddArc($m, $m + $w - $d, $d, $d, 90, 90); $tile.CloseFigure()
    $r = New-Object Drawing.RectangleF 0, 0, $n, $n
    $bg = New-Object Drawing.Drawing2D.LinearGradientBrush $r, ([Drawing.Color]::FromArgb(17, 140, 124)), ([Drawing.Color]::FromArgb(7, 78, 72)), 90
    $g.FillPath($bg, $tile)
    $k = $n * $(if ($small) { 0.40 } else { 0.335 }); $x = $k * 0.88; $c = $n / 2
    $gap = [Math]::Max($n * 0.022, 0.55)
    $face = { param($col, $dx, $dy, $pts)
        $p = [Drawing.PointF[]]@($pts | ForEach-Object { New-Object Drawing.PointF ($c + $_[0] + $dx), ($c + $_[1] + $dy) })
        $br = New-Object Drawing.SolidBrush $col; $g.FillPolygon($br, $p); $br.Dispose() }
    & $face ([Drawing.Color]::FromArgb(94, 234, 170)) 0 (-$gap) @(@(0, -$k), @($x, (-$k / 2)), @(0, 0), @(-$x, (-$k / 2)))
    # Dua lengan V: sisi depan kubus yang dipotong menyerong.
    & $face ([Drawing.Color]::White) 0 ($gap * 1.5) @(@(-$x, (-$k / 2)), @((-$x * 0.4), (-$k * 0.2)), @(0, ($k * 0.36)), @(0, $k))
    & $face ([Drawing.Color]::FromArgb(178, 221, 213)) 0 ($gap * 1.5) @(@($x, (-$k / 2)), @(($x * 0.4), (-$k * 0.2)), @(0, ($k * 0.36)), @(0, $k))
    $g.Dispose(); $b
}
function Get-Png($b) { $s = New-Object IO.MemoryStream; $b.Save($s, [Drawing.Imaging.ImageFormat]::Png); , $s.ToArray() }
function Get-Dib($b) {
    # Ukuran di bawah 256 disimpan sebagai bitmap: PNG tidak dibaca semua program.
    $n = $b.Width; $s = New-Object IO.MemoryStream; $o = New-Object IO.BinaryWriter $s
    $o.Write([int]40); $o.Write([int]$n); $o.Write([int](2 * $n)); $o.Write([int16]1); $o.Write([int16]32); 1..6 | ForEach-Object { $o.Write([int]0) }
    for ($y = $n - 1; $y -ge 0; $y--) { for ($i = 0; $i -lt $n; $i++) { $o.Write($b.GetPixel($i, $y).ToArgb()) } }
    $o.Write((New-Object byte[] ([int][Math]::Ceiling($n / 32) * 4 * $n))); , $s.ToArray()
}
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$data = foreach ($n in $sizes) { $b = New-Logo $n; $bytes = if ($n -eq 256) { Get-Png $b } else { Get-Dib $b }; [pscustomobject]@{ N = $n; B = $bytes } }
$s = New-Object IO.MemoryStream; $o = New-Object IO.BinaryWriter $s
$o.Write([int16]0); $o.Write([int16]1); $o.Write([int16]$sizes.Count); $at = 6 + 16 * $sizes.Count
foreach ($e in $data) {
    $o.Write([byte]($e.N % 256)); $o.Write([byte]($e.N % 256)); $o.Write([int16]0); $o.Write([int16]1); $o.Write([int16]32); $o.Write([int]$e.B.Length); $o.Write([int]$at); $at += $e.B.Length
}
foreach ($e in $data) { $o.Write([byte[]]$e.B) }
[IO.File]::WriteAllBytes("$PSScriptRoot\app.ico", $s.ToArray())
[IO.File]::WriteAllBytes("$PSScriptRoot\logo.png", (Get-Png (New-Logo 512)))
