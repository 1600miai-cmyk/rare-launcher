# Draws design/RareLauncher.ico: the same black tile as Rare Sniffer and Rare Cutter, with a small grid of apps.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundedPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-IconPng([int]$size) {
    $bitmap = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    # Proportions of the 512 px Rare Sniffer icon: tile 20..492, content 85..428.
    $u = $size / 512.0
    $tile = New-RoundedPath (20 * $u) (20 * $u) (472 * $u) (472 * $u) (112 * $u)
    $g.FillPath([Drawing.Brushes]::Black, $tile)
    $edge = New-Object Drawing.Pen ([Drawing.Color]::FromArgb(255, 42, 42, 42)), ([single][Math]::Max(3 * $u, 0.5))
    $g.DrawPath($edge, $tile)
    # Whole pixels keep the four squares sharp at small sizes.
    $gap = [Math]::Max(1, [Math]::Round(24 * $u))
    $start = [Math]::Round(98 * $u)
    $side = [Math]::Floor(($size - 2 * $start - $gap) / 2)
    $shades = 255, 190, 120, 70
    for ($i = 0; $i -lt 4; $i++) {
        $x = $start + ($i % 2) * ($side + $gap)
        $y = $start + [Math]::Floor($i / 2) * ($side + $gap)
        $brush = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, $shades[$i], $shades[$i], $shades[$i]))
        $g.FillPath($brush, (New-RoundedPath $x $y $side $side ([Math]::Max(22 * $u, 0.5))))
    }
    $g.Dispose()
    $stream = New-Object IO.MemoryStream
    $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
    return , $stream.ToArray()
}

$images = foreach ($size in $sizes) { , (New-IconPng $size) }
[IO.File]::WriteAllBytes("$root\design\RareLauncher.png", $images[-1])
$writer = New-Object IO.BinaryWriter ([IO.File]::Create("$root\design\RareLauncher.ico"))
$writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $writer.Write([byte]($sizes[$i] % 256)); $writer.Write([byte]($sizes[$i] % 256))
    $writer.Write([uint16]0); $writer.Write([uint16]1); $writer.Write([uint16]32)
    $writer.Write([uint32]$images[$i].Length); $writer.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($image in $images) { $writer.Write([byte[]]$image) }
$writer.Close()
