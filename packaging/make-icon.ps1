# Regenerates src/BeBoosted.Desktop/Assets/BeBoosted.ico from the beboosted logo
# (packaging/brand/beboosted-logo.png): the 7x15 pixel-grid "B" — olive top, one lime
# cell, graphite bottom — on the logo's cream, in a rounded tile. The wordmark is left
# out; it is unreadable at taskbar sizes. Each size is drawn on its own canvas with
# whole-pixel cells, so 16px stays crisp; from 6px cells upward the logo's thin gaps
# between cells are kept. The same grid is drawn in-app by the LogoMark* geometries in
# src/BeBoosted.Desktop/Styles/Icons.axaml — change both together. Windows-only
# (System.Drawing). Run from anywhere:
#   pwsh packaging/make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repo = Split-Path -Parent $PSScriptRoot
$outPath = Join-Path $repo 'src/BeBoosted.Desktop/Assets/BeBoosted.ico'

# O = olive, L = lime, G = graphite, . = empty — read cell by cell from the logo.
$grid = @(
    'OOOOOO.',
    'OO...OO',
    'OO....O',
    'OO....O',
    'OO....O',
    'GL....G',
    'GG...GG',
    'GGGGGG.',
    'GGGGGG.',
    'GG...GG',
    'GG....G',
    'GG....G',
    'GG....G',
    'GG...GG',
    'GGGGGG.'
)
$palette = @{
    'O' = [System.Drawing.ColorTranslator]::FromHtml('#5A6E2E')
    'L' = [System.Drawing.ColorTranslator]::FromHtml('#96A84E')
    'G' = [System.Drawing.ColorTranslator]::FromHtml('#2A2A28')
}
$cream = [System.Drawing.ColorTranslator]::FromHtml('#F8F6F1')
$edge = [System.Drawing.Color]::FromArgb(60, 0x2A, 0x2A, 0x28)

function New-RoundedRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)

    # Tile: antialiased rounded cream square with a faint edge for light taskbars.
    $g.SmoothingMode = 'AntiAlias'
    $radius = [Math]::Max(2, $size * 0.18)
    $tile = New-RoundedRect 0.5 0.5 ($size - 1) ($size - 1) $radius
    $g.FillPath((New-Object System.Drawing.SolidBrush($cream)), $tile)
    $g.DrawPath((New-Object System.Drawing.Pen($edge, 1)), $tile)

    # Mark: whole-pixel cells (rounded down, so never cramped), centred, at most 85% of the tile's height.
    $g.SmoothingMode = 'None'
    $g.PixelOffsetMode = 'Half'
    $cell = [Math]::Max(1, [Math]::Floor($size * 0.85 / 15))
    $gap = if ($cell -ge 6) { [Math]::Max(1, [Math]::Round($cell * 0.1)) } else { 0 }
    $markW = 7 * $cell
    $markH = 15 * $cell
    $left = [Math]::Floor(($size - $markW) / 2)
    $top = [Math]::Floor(($size - $markH) / 2)
    for ($r = 0; $r -lt 15; $r++) {
        for ($c = 0; $c -lt 7; $c++) {
            $key = [string]$grid[$r][$c]
            if ($key -eq '.') { continue }
            $brush = New-Object System.Drawing.SolidBrush($palette[$key])
            $g.FillRectangle($brush, $left + $c * $cell, $top + $r * $cell, $cell - $gap, $cell - $gap)
        }
    }

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return , $ms.ToArray()
}

# ICO container with PNG-compressed entries (supported by Windows Vista and later).
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($size in $sizes) { , (New-IconPng $size) }

$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32)
    $w.Write([UInt32]$images[$i].Length); $w.Write([UInt32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Flush()
[System.IO.File]::WriteAllBytes($outPath, $out.ToArray())
Write-Host "Wrote $outPath ($($out.Length) bytes, sizes $($sizes -join ', '))"
