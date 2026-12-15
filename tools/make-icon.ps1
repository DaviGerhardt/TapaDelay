# TapaDelay - gera o icone (icon.png pro painel e TapaDelay.ico pro .exe)
param([string]$outDir = (Join-Path $PSScriptRoot '..\build'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

function New-TapaIcon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0

    # quadrado arredondado com degrade azul-lavanda
    $r = 58 * $s
    $rect = New-Object System.Drawing.RectangleF (8 * $s), (8 * $s), (240 * $s), (240 * $s)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
    $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
    $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
    $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $c1 = [System.Drawing.Color]::FromArgb(255, 0xA3, 0xB2, 0xFF)
    $c2 = [System.Drawing.Color]::FromArgb(255, 0x6E, 0x7D, 0xEE)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $c1, $c2, 60
    $g.FillPath($brush, $path)

    # seta circular de "voltar no tempo"
    $ink = [System.Drawing.Color]::FromArgb(255, 0x14, 0x16, 0x1A)
    $pen = New-Object System.Drawing.Pen $ink, (19 * $s)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $arc = New-Object System.Drawing.RectangleF (58 * $s), (58 * $s), (140 * $s), (140 * $s)
    $g.DrawArc($pen, $arc, -60, 300)
    # ponta da seta (no inicio do arco, em -60 graus)
    $cx = 128 * $s; $cy = 128 * $s; $rad = 70 * $s
    $a = -60 * [Math]::PI / 180
    $px = $cx + $rad * [Math]::Cos($a); $py = $cy + $rad * [Math]::Sin($a)
    $tri = @(
        (New-Object System.Drawing.PointF ($px + 30 * $s), ($py - 4 * $s)),
        (New-Object System.Drawing.PointF ($px - 18 * $s), ($py - 26 * $s)),
        (New-Object System.Drawing.PointF ($px - 6 * $s), ($py + 28 * $s))
    )
    $g.FillPolygon((New-Object System.Drawing.SolidBrush $ink), $tri)

    # ponteiros (relogio)
    $pen2 = New-Object System.Drawing.Pen $ink, (17 * $s)
    $pen2.StartCap = 'Round'; $pen2.EndCap = 'Round'
    $g.DrawLine($pen2, $cx, $cy, $cx, ($cy - 38 * $s))
    $g.DrawLine($pen2, $cx, $cy, ($cx + 28 * $s), ($cy + 18 * $s))
    $g.Dispose()
    return $bmp
}

$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = @()
foreach ($sz in $sizes) {
    $b = New-TapaIcon $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($sz -eq 128) { $b.Save((Join-Path $outDir 'icon.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    $pngs += , $ms.ToArray()
}

# ICO com imagens PNG dentro (Windows Vista+)
$ico = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $ico
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $len = $pngs[$i].Length
    $w.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $w.Write([byte]($(if ($sz -ge 256) { 0 } else { $sz })))
    $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $outDir 'TapaDelay.ico'), $ico.ToArray())
Write-Host "Icone gerado em $outDir"
