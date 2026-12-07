# The octopus art (the logo from when Grip was called Octo) - renders the tray/app icon with GDI+ (the same engine the tray app uses at runtime).
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File make-logo.ps1
# Output (next to this script): out\octo-<mode>-<size>.png, octo.ico, preview.png, zoom.png
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$root = $PSScriptRoot
$out = Join-Path $root 'out'
New-Item -ItemType Directory -Force $out | Out-Null

$Tints = [ordered]@{ dictation = '#8B5CF6'; scaling = '#F59E0B'; other = '#14B8A6'; paused = '#71717A' }
$Pupil = '#1E1B2E'
$Sizes = 16, 20, 24, 32, 40, 48, 64, 256

function Get-Color([string]$hex) { [System.Drawing.ColorTranslator]::FromHtml($hex) }

# Geometry lives in a 100 x 100 box. Arms are drawn first, then the head on top, then the eyes.
# Each arm: start inside the head, splay out, tip curls up (that is what says "octopus", not "ghost").
$Arms = @(
    @(31, 58,  22, 73,  10, 79,   7, 67),    # outer left  (tip at 7: the 14-wide pen still fits inside 0..100)
    @(42, 64,  40, 79,  34, 90,  25, 89),    # inner left
    @(58, 64,  60, 79,  66, 90,  75, 89),    # inner right
    @(69, 58,  78, 73,  90, 79,  93, 67)     # outer right
)

# $sleep = paused mode: closed eyes, so "paused" is not shown by colour alone.
function Draw-Octo([System.Drawing.Graphics]$g, [float]$x, [float]$y, [float]$size, [string]$hex, [bool]$sleep = $false) {
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $state = $g.Save()
    $g.TranslateTransform($x, $y)
    $g.ScaleTransform($size / 100.0, $size / 100.0)
    $g.TranslateTransform(0, -2)                       # centre the art vertically (head top 8, arm tips ~96)

    $c = Get-Color $hex
    $brush = New-Object System.Drawing.SolidBrush $c
    $armW = if ($size -le 24) { 14 } else { 12 }      # a little thicker when tiny, so arms survive at 16 px
    $pen = New-Object System.Drawing.Pen($c, $armW)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    foreach ($a in $Arms) { $g.DrawBezier($pen, $a[0], $a[1], $a[2], $a[3], $a[4], $a[5], $a[6], $a[7]) }

    $g.FillEllipse($brush, 19, 8, 62, 60)              # head (mantle)

    # eyes: big enough to read, but always a clear gap between them. 20 px: pixel squares, drawn below.
    if ($size -ne 20) {
        if ($sleep) {
            $lid = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $(if ($size -le 24) { 7 } elseif ($size -le 32) { 5 } else { 3.5 }))
            $lid.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $lid.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            foreach ($ex in 39, 61) { $g.DrawArc($lid, $ex - 6, 39, 12, 9, 15, 150) }   # closed eye, a soft "u"
            $lid.Dispose()
        } else {
            $eyeR = if ($size -le 24) { 8.5 } else { 7 }
            foreach ($ex in 39, 61) { $g.FillEllipse([System.Drawing.Brushes]::White, $ex - $eyeR, 44 - $eyeR, 2 * $eyeR, 2 * $eyeR) }
            if ($size -ge 32) {
                $pb = New-Object System.Drawing.SolidBrush (Get-Color $Pupil)
                foreach ($ex in 39, 61) { $g.FillEllipse($pb, $ex - 3.2, 46 - 3.2, 6.4, 6.4) }
                $pb.Dispose()
            }
        }
    }
    $g.Restore($state)
    if ($size -eq 20) {
        # 125 %: the anti-aliased eyes smear unevenly at this scale, so snap them to the pixel grid
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::None
        $ey = if ($sleep) { 8 } else { 7 }; $eh = if ($sleep) { 1 } else { 2 }
        $g.FillRectangle([System.Drawing.Brushes]::White, [int]$x + 7, [int]$y + $ey, 2, $eh)
        $g.FillRectangle([System.Drawing.Brushes]::White, [int]$x + 11, [int]$y + $ey, 2, $eh)
    }
    $pen.Dispose(); $brush.Dispose()
}

# 16 px (Windows 100 % tray) gets its own pixel-grid geometry: the scaled-down vector merges
# the eyes into one bar. Units here are real pixels; eyes are exact 2x2 squares with a 2 px gap.
function Draw-Octo16([System.Drawing.Graphics]$g, [float]$x, [float]$y, [string]$hex, [bool]$sleep = $false) {
    $state = $g.Save()
    $g.TranslateTransform($x, $y)
    $c = Get-Color $hex
    $brush = New-Object System.Drawing.SolidBrush $c
    $pen = New-Object System.Drawing.Pen($c, 2.0)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.DrawBezier($pen, 4.5, 9.0,  3.5, 11.5,  1.8, 12.6,  1.2, 11.0)     # outer left, tip curls up
    $g.DrawBezier($pen, 6.6, 10.0,  6.6, 12.2,  5.8, 13.8,  4.2, 14.2)    # inner left
    $g.DrawBezier($pen, 9.4, 10.0,  9.4, 12.2, 10.2, 13.8, 11.8, 14.2)    # inner right
    $g.DrawBezier($pen, 11.5, 9.0, 12.5, 11.5, 14.2, 12.6, 14.8, 11.0)    # outer right
    $g.FillEllipse($brush, 2.0, 1.2, 12.0, 10.4)                          # head
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::None
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::None
    if ($sleep) {                                                          # closed eyes: bottom row only
        $g.FillRectangle([System.Drawing.Brushes]::White, 5, 7, 2, 1)
        $g.FillRectangle([System.Drawing.Brushes]::White, 9, 7, 2, 1)
    } else {
        $g.FillRectangle([System.Drawing.Brushes]::White, 5, 6, 2, 2)
        $g.FillRectangle([System.Drawing.Brushes]::White, 9, 6, 2, 2)
    }
    $g.Restore($state)
    $pen.Dispose(); $brush.Dispose()
}

function New-Icon([int]$n, [string]$hex, [bool]$sleep = $false) {
    $bmp = New-Object System.Drawing.Bitmap($n, $n, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.Clear([System.Drawing.Color]::Transparent)
    if ($n -eq 16) { Draw-Octo16 $g 0 0 $hex $sleep } else { Draw-Octo $g 0 0 $n $hex $sleep }
    $g.Dispose()
    $bmp
}

# ---- PNGs per mode and size
foreach ($mode in $Tints.Keys) {
    foreach ($n in $Sizes) {
        $b = New-Icon $n $Tints[$mode] ($mode -eq 'paused')
        $b.Save((Join-Path $out "octo-$mode-$n.png"), [System.Drawing.Imaging.ImageFormat]::Png)
        $b.Dispose()
    }
}

# ---- octo.ico (default violet) with PNG-compressed entries (Vista+)
$blobs = New-Object 'System.Collections.Generic.List[byte[]]'
foreach ($n in $Sizes) { $blobs.Add([IO.File]::ReadAllBytes((Join-Path $out "octo-dictation-$n.png"))) }
$ms = New-Object IO.MemoryStream
$bw = New-Object IO.BinaryWriter $ms
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$Sizes.Count)
$offset = 6 + 16 * $Sizes.Count
for ($i = 0; $i -lt $Sizes.Count; $i++) {
    $d = if ($Sizes[$i] -ge 256) { 0 } else { $Sizes[$i] }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$blobs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $blobs[$i].Length
}
foreach ($b in $blobs) { $bw.Write($b) }
$bw.Flush()
[IO.File]::WriteAllBytes((Join-Path $root 'octo.ico'), $ms.ToArray())

# ---- preview.png: dark and light taskbar colours, Windows scale 100/125/150/200 %
$SheetW = 1000; $SheetH = 560
$sheet = New-Object System.Drawing.Bitmap($SheetW, $SheetH)
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
$font = New-Object System.Drawing.Font('Segoe UI', 10)
$halves = @(@{ x = 0; bg = '#1C1C1C'; fg = '#D4D4D8' }, @{ x = 500; bg = '#EEEEEE'; fg = '#3F3F46' })
$rows = @(@{ n = 16; label = '100 % (16 px)' }, @{ n = 20; label = '125 % (20 px)' }, @{ n = 24; label = '150 % (24 px)' }, @{ n = 32; label = '200 % (32 px)' })
foreach ($h in $halves) {
    $bgB = New-Object System.Drawing.SolidBrush (Get-Color $h.bg)
    $fgB = New-Object System.Drawing.SolidBrush (Get-Color $h.fg)
    $g.FillRectangle($bgB, [int]$h.x, 0, 500, [int]$SheetH)
    Draw-Octo $g ($h.x + 150) 16 200 $Tints.dictation
    $col = 0
    foreach ($mode in $Tints.Keys) { $g.DrawString($mode, $font, $fgB, [float]($h.x + 150 + $col * 85), [float]236); $col++ }
    $ry = 270
    foreach ($r in $rows) {
        $g.DrawString($r.label, $font, $fgB, [float]($h.x + 20), [float]($ry + 6))
        $col = 0
        foreach ($mode in $Tints.Keys) {
            $ic = New-Icon $r.n $Tints[$mode] ($mode -eq 'paused')
            $g.DrawImageUnscaled($ic, [int]($h.x + 165 + $col * 85), [int]$ry)
            $ic.Dispose(); $col++
        }
        $ry += 70
    }
    $bgB.Dispose(); $fgB.Dispose()
}
$g.Dispose()
$sheet.Save((Join-Path $out 'preview.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()

# ---- zoom.png: the real 16, 20 and 24 px pixels blown up to ~120 px (nearest neighbour), dark taskbar colour
$zoom = New-Object System.Drawing.Bitmap((4 * 152 + 24), (3 * 144 + 24))
$g = [System.Drawing.Graphics]::FromImage($zoom)
$g.Clear((Get-Color '#1C1C1C'))
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
$g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
$col = 0
foreach ($mode in $Tints.Keys) {
    $row = 0
    foreach ($zs in @(@(16, 8), @(20, 6), @(24, 5))) {
        $ic = New-Icon $zs[0] $Tints[$mode] ($mode -eq 'paused')
        $px = $zs[0] * $zs[1]
        $g.DrawImage($ic, [int](24 + $col * 152 + (128 - $px) / 2), [int](24 + $row * 144 + (128 - $px) / 2), [int]$px, [int]$px)
        $ic.Dispose(); $row++
    }
    $col++
}
$g.Dispose()
$zoom.Save((Join-Path $out 'zoom.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$zoom.Dispose()
"done: $out"
