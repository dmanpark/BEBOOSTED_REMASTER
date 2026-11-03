# Regenerates src/BeBoosted.Desktop/Assets/BeBoosted.ico from the app's design tokens:
# a workbench-cream tile, a lime highlighter swipe, and a graphite "B" in the bundled
# Instrument Sans Bold. Each size is drawn on its own canvas (not downscaled) so the
# small taskbar sizes stay crisp. Windows-only (System.Drawing). Run from anywhere:
#   pwsh packaging/make-icon.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repo = Split-Path -Parent $PSScriptRoot
$fontPath = Join-Path $repo 'src/BeBoosted.Desktop/Assets/Fonts/InstrumentSans/InstrumentSans-Bold.ttf'
$outPath = Join-Path $repo 'src/BeBoosted.Desktop/Assets/BeBoosted.ico'

$cream = [System.Drawing.ColorTranslator]::FromHtml('#F2EEDB')
$graphite = [System.Drawing.ColorTranslator]::FromHtml('#20231F')
$lime = [System.Drawing.ColorTranslator]::FromHtml('#C8F24A')

$fonts = New-Object System.Drawing.Text.PrivateFontCollection
$fonts.AddFontFile($fontPath)
$family = $fonts.Families[0]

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
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $size / 256.0
    # Tile, with a hairline graphite edge so it reads on light and dark taskbars alike.
    $inset = [Math]::Max(0.5, 6 * $s)
    $tile = New-RoundedRect $inset $inset ($size - 2 * $inset) ($size - 2 * $inset) (52 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush($cream)), $tile)
    $edge = New-Object System.Drawing.Pen($graphite, [Math]::Max(1.0, 6 * $s))
    $g.DrawPath($edge, $tile)

    # Highlighter swipe across the lower bowl of the B, tilted like a hand stroke.
    $state = $g.Save()
    $g.TranslateTransform(128 * $s, 158 * $s)
    $g.RotateTransform(-8)
    $swipe = New-RoundedRect (-86 * $s) (-26 * $s) (172 * $s) (56 * $s) (14 * $s)
    $g.FillPath((New-Object System.Drawing.SolidBrush($lime)), $swipe)
    $g.Restore($state)

    # The letter, centred on its ink bounds rather than its line box.
    $glyph = New-Object System.Drawing.Drawing2D.GraphicsPath
    $glyph.AddString('B', $family, [int][System.Drawing.FontStyle]::Bold, 190 * $s,
        (New-Object System.Drawing.PointF(0, 0)), [System.Drawing.StringFormat]::GenericTypographic)
    $b = $glyph.GetBounds()
    $m = New-Object System.Drawing.Drawing2D.Matrix
    $m.Translate(($size - $b.Width) / 2 - $b.X, ($size - $b.Height) / 2 - $b.Y)
    $glyph.Transform($m)
    $g.FillPath((New-Object System.Drawing.SolidBrush($graphite)), $glyph)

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
