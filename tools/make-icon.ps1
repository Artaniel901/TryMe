# Draws the app icon (a small desktop with a menu bar and a dock) and writes TryMe\TryMe.ico.
Add-Type -AssemblyName System.Drawing

function New-Frame([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $s = $size / 256.0

    function RoundRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
        $p = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = 2 * $r
        $p.AddArc($x, $y, $d, $d, 180, 90)
        $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
        $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
        $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
        $p.CloseFigure()
        return $p
    }

    # Screen
    $screen = RoundRect (20 * $s) (36 * $s) (216 * $s) (184 * $s) (30 * $s)
    $rect = New-Object System.Drawing.RectangleF (20 * $s), (36 * $s), (216 * $s), (184 * $s)
    $top = [System.Drawing.Color]::FromArgb(255, 58, 134, 244)
    $bottom = [System.Drawing.Color]::FromArgb(255, 20, 72, 190)
    $fill = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $top, $bottom, 90
    $g.FillPath($fill, $screen)

    # Menu bar
    $g.SetClip($screen)
    $bar = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(120, 255, 255, 255))
    $g.FillRectangle($bar, (20 * $s), (36 * $s), (216 * $s), (30 * $s))
    $g.ResetClip()

    # Dock plate and three icons
    $plate = RoundRect (58 * $s) (160 * $s) (140 * $s) (44 * $s) (14 * $s)
    $plateBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(215, 255, 255, 255))
    $g.FillPath($plateBrush, $plate)
    $colors = @(
        [System.Drawing.Color]::FromArgb(255, 255, 149, 0),
        [System.Drawing.Color]::FromArgb(255, 52, 199, 89),
        [System.Drawing.Color]::FromArgb(255, 255, 69, 58)
    )
    for ($i = 0; $i -lt 3; $i++) {
        $dot = RoundRect ((70 + $i * 42) * $s) (168 * $s) (30 * $s) (28 * $s) (8 * $s)
        $brush = New-Object System.Drawing.SolidBrush $colors[$i]
        $g.FillPath($brush, $dot)
        $brush.Dispose()
    }
    $g.Dispose()
    $stream = New-Object System.IO.MemoryStream
    $bmp.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$stream.ToArray()
}

$sizes = 256, 48, 32, 16
$frames = foreach ($size in $sizes) { ,(New-Frame $size) }
$out = Join-Path $PSScriptRoot '..\TryMe\TryMe.ico'
$file = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$frames[$i].Length); $w.Write([uint32]$offset)
    $offset += $frames[$i].Length
}
foreach ($frame in $frames) { $w.Write([byte[]]$frame) }
$w.Dispose()
$file.Dispose()
Write-Output "Wrote $((Resolve-Path $out).Path)"
