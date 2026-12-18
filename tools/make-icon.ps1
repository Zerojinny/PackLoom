# Draws the PackLoom icon (mock-up C: P monogram on a blue tile) into src\packloom.ico.
# Run: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
# Shapes are in a 64x64 design grid, the same numbers as the mock-up's SVG.
Add-Type -AssemblyName System.Drawing
$out = Join-Path $PSScriptRoot '..\src\packloom.ico'

function New-Round([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $p
}

function New-Frame([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.ScaleTransform($size / 64.0, $size / 64.0)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0x24, 0x59, 0xD6))), (New-Round 4 4 56 56 13))
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath     # P: stem and bowl, the counter cut out (alternate fill)
    $p.StartFigure(); $p.AddLine(20, 13, 35, 13); $p.AddArc(24, 13, 22, 22, -90, 180)
    $p.AddLine(35, 35, 29, 35); $p.AddLine(29, 35, 29, 44); $p.AddLine(29, 44, 20, 44); $p.CloseFigure()
    $p.StartFigure(); $p.AddLine(29, 21, 29, 27); $p.AddLine(29, 27, 34.5, 27); $p.AddArc(31.5, 21, 6, 6, 90, -180); $p.CloseFigure()
    $g.FillPath([System.Drawing.Brushes]::White, $p)
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(0x9C, 0xC2, 0xFF))), (New-Round 14 47 36 5 2.5))
    $g.Dispose(); $bmp
}

# 256 is stored as PNG; the small sizes as 32-bit DIBs (bottom-up BGRA plus an empty AND mask), which every Windows reads.
$sizes = 16, 24, 32, 48, 256
$images = foreach ($s in $sizes) {
    $bmp = New-Frame $s
    $ms = New-Object System.IO.MemoryStream
    if ($s -eq 256) { $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png) }
    else {
        $w = New-Object System.IO.BinaryWriter $ms
        $w.Write([int]40); $w.Write([int]$s); $w.Write([int]($s * 2)); $w.Write([int16]1); $w.Write([int16]32)
        $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0); $w.Write([int]0)
        for ($y = $s - 1; $y -ge 0; $y--) { for ($x = 0; $x -lt $s; $x++) {
            $c = $bmp.GetPixel($x, $y); $w.Write([byte]$c.B); $w.Write([byte]$c.G); $w.Write([byte]$c.R); $w.Write([byte]$c.A) } }
        $w.Write((New-Object byte[] ([int][Math]::Ceiling($s / 32.0) * 4 * $s)))
        $w.Flush()
    }
    $bmp.Dispose()
    , $ms.ToArray()
}

$f = New-Object System.IO.BinaryWriter ([System.IO.File]::Create($out))
$f.Write([int16]0); $f.Write([int16]1); $f.Write([int16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i] % 256    # 0 means 256
    $f.Write([byte]$s); $f.Write([byte]$s); $f.Write([byte]0); $f.Write([byte]0)
    $f.Write([int16]1); $f.Write([int16]32); $f.Write([int]$images[$i].Length); $f.Write([int]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $f.Write($img) }
$f.Close()
"wrote $out"
