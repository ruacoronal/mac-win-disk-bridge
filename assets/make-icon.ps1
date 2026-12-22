# Draws the logo (same geometry as logo.svg) and writes src\app.ico, assets\logo.png.
Add-Type -AssemblyName System.Drawing
$kok = Split-Path $PSScriptRoot

function New-Logo([int]$n) {
    $b = New-Object Drawing.Bitmap $n, $n
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($n / 256.0, $n / 256.0)
    # Small sizes: fill the square and thicken the line so the mark stays legible.
    $kucuk = $n -le 32
    $x = if ($kucuk) { 0 } else { 8 }
    $en = 256 - 2 * $x
    $kalin = if ($n -le 20) { 25 } elseif ($kucuk) { 23 } else { 20 }
    $r = 112
    $yol = New-Object Drawing.Drawing2D.GraphicsPath
    $yol.AddArc($x, $x, $r, $r, 180, 90)
    $yol.AddArc($x + $en - $r, $x, $r, $r, 270, 90)
    $yol.AddArc($x + $en - $r, $x + $en - $r, $r, $r, 0, 90)
    $yol.AddArc($x, $x + $en - $r, $r, $r, 90, 90)
    $yol.CloseFigure()
    $zemin = New-Object Drawing.Drawing2D.LinearGradientBrush (New-Object Drawing.Point 0, 0), (New-Object Drawing.Point 0, 256),
        ([Drawing.Color]::FromArgb(18, 128, 138)), ([Drawing.Color]::FromArgb(10, 76, 92))
    $g.FillPath($zemin, $yol)
    function Get-Pen($renk) {
        $k = New-Object Drawing.Pen $renk, $kalin
        $k.StartCap = 'Round'; $k.EndCap = 'Round'; $k.LineJoin = 'Round'
        $k
    }
    $p = @(40, 176, 56, 80, 88, 140, 120, 80, 136, 176, 168, 116, 200, 176, 216, 80)
    if ($kucuk) { $p = @(26, 184, 46, 72, 83, 142, 118, 72, 138, 184, 173, 114, 210, 184, 230, 72) }
    $n8 = for ($i = 0; $i -lt 16; $i += 2) { New-Object Drawing.PointF $p[$i], $p[$i + 1] }
    $beyaz = Get-Pen ([Drawing.Color]::White)
    $g.DrawLines($beyaz, [Drawing.PointF[]]$n8[0..3])
    $g.DrawLines($beyaz, [Drawing.PointF[]]$n8[4..7])
    $g.DrawLine((Get-Pen ([Drawing.Color]::FromArgb(245, 185, 79))), $n8[3], $n8[4])
    $g.Dispose()
    $b
}

$kareler = @()
foreach ($n in 16, 20, 24, 32, 48, 256) {
    $b = New-Logo $n
    $m = New-Object IO.MemoryStream
    if ($n -eq 256) { $b.Save($m, [Drawing.Imaging.ImageFormat]::Png) }
    else {
        $w = New-Object IO.BinaryWriter $m
        $w.Write([int]40); $w.Write([int]$n); $w.Write([int]($n * 2)); $w.Write([int16]1); $w.Write([int16]32)
        foreach ($i in 1..6) { $w.Write([int]0) }
        for ($y = $n - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $n; $x++) { $w.Write([int]$b.GetPixel($x, $y).ToArgb()) } }
        $w.Write((New-Object byte[] ([int]([math]::Ceiling($n / 32.0) * 4 * $n))))
    }
    $kareler += , @($n, $m.ToArray())
}
$c = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $c
$w.Write([int16]0); $w.Write([int16]1); $w.Write([int16]$kareler.Count)
$o = 6 + 16 * $kareler.Count
foreach ($k in $kareler) {
    $w.Write([byte]($k[0] % 256)); $w.Write([byte]($k[0] % 256)); $w.Write([int16]0)
    $w.Write([int16]1); $w.Write([int16]32); $w.Write([int]$k[1].Length); $w.Write([int]$o)
    $o += $k[1].Length
}
foreach ($k in $kareler) { $w.Write([byte[]]$k[1]) }
[IO.File]::WriteAllBytes("$kok\src\app.ico", $c.ToArray())
(New-Logo 512).Save("$PSScriptRoot\logo.png", [Drawing.Imaging.ImageFormat]::Png)

if ($args[0]) {     # contact sheet for checking small sizes
    $t = New-Object Drawing.Bitmap 760, 300
    $g = [Drawing.Graphics]::FromImage($t)
    $g.Clear([Drawing.Color]::FromArgb(235, 238, 242))
    $g.InterpolationMode = 'NearestNeighbor'; $g.PixelOffsetMode = 'Half'
    $g.DrawImage((New-Logo 256), 10, 20, 256, 256)
    $x = 290
    foreach ($n in 16, 24, 32, 48) { $b = New-Logo $n; $g.DrawImage($b, $x, 20, $n, $n); $g.DrawImage($b, $x, 100, 96, 96); $x += 112 }
    $t.Save($args[0])
}
