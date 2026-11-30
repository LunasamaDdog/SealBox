# Generates src\app.ico (multi-size PNG icon). ASCII only - no third-party libs.
Add-Type -AssemblyName System.Drawing

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$icoPath = Join-Path $root 'src\app.ico'

function New-RoundRect([System.Drawing.RectangleF]$r, [single]$radius) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $radius
    $p.AddArc($r.X, $r.Y, $d, $d, 180, 90)
    $p.AddArc(($r.Right - $d), $r.Y, $d, $d, 270, 90)
    $p.AddArc(($r.Right - $d), ($r.Bottom - $d), $d, $d, 0, 90)
    $p.AddArc($r.X, ($r.Bottom - $d), $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-MasterBitmap([int]$px) {
    $bmp = New-Object System.Drawing.Bitmap($px, $px)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $px / 256.0

    $pad = 10 * $s
    $rect = New-Object System.Drawing.RectangleF($pad, $pad, ($px - 2 * $pad), ($px - 2 * $pad))
    $plate = New-RoundRect $rect (56 * $s)
    $c1 = [System.Drawing.Color]::FromArgb(255, 92, 141, 255)
    $c2 = [System.Drawing.Color]::FromArgb(255, 37, 71, 165)
    $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($rect, $c1, $c2, 90.0)
    $g.FillPath($brush, $plate)

    $bodyW = 98 * $s
    $bodyH = 76 * $s
    $bodyX = ($px - $bodyW) / 2
    $bodyY = 116 * $s
    $bodyRect = New-Object System.Drawing.RectangleF($bodyX, $bodyY, $bodyW, $bodyH)
    $bodyPath = New-RoundRect $bodyRect (15 * $s)
    $white = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
    $g.FillPath($white, $bodyPath)

    $penW = 17 * $s
    $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
    $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $shackleW = 62 * $s
    $shackleH = 58 * $s
    $shackleX = ($px - $shackleW) / 2
    $shackleY = 74 * $s
    $g.DrawArc($pen, $shackleX, $shackleY, $shackleW, $shackleH, 180, 180)
    $legsY = $shackleY + $shackleH / 2
    $g.DrawLine($pen, ($shackleX + 2), $legsY, ($shackleX + 2), (124 * $s))
    $g.DrawLine($pen, ($shackleX + $shackleW - 2), $legsY, ($shackleX + $shackleW - 2), (124 * $s))

    $hole = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 45, 86, 195))
    $holeD = 22 * $s
    $holeX = ($px - $holeD) / 2
    $holeY = 134 * $s
    $g.FillEllipse($hole, $holeX, $holeY, $holeD, $holeD)
    $stemW = 9 * $s
    $stemH = 24 * $s
    $g.FillRectangle($hole, (($px - $stemW) / 2), ($holeY + $holeD / 2), $stemW, $stemH)

    $pen.Dispose(); $white.Dispose(); $hole.Dispose(); $brush.Dispose()
    $bodyPath.Dispose(); $plate.Dispose(); $g.Dispose()
    return $bmp
}

$master = New-MasterBitmap 256
$sizes = @(16, 24, 32, 48, 64, 128, 256)
$entries = New-Object System.Collections.ArrayList

foreach ($size in $sizes) {
    if ($size -eq 256) {
        $small = $master
    } else {
        $small = New-Object System.Drawing.Bitmap($size, $size)
        $g = [System.Drawing.Graphics]::FromImage($small)
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.DrawImage($master, 0, 0, $size, $size)
        $g.Dispose()
    }
    $ms = New-Object System.IO.MemoryStream
    $small.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    [void]$entries.Add(@{ Size = $size; Bytes = $ms.ToArray() })
    if ($size -ne 256) { $small.Dispose() }
    $ms.Dispose()
}
$master.Dispose()

$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($ms)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$entries.Count)
$offset = 6 + 16 * $entries.Count
foreach ($entry in $entries) {
    $dim = $entry.Size
    if ($dim -ge 256) { $dim = 0 }
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$entry.Bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $entry.Bytes.Length
}
foreach ($entry in $entries) { $bw.Write($entry.Bytes) }
$bw.Flush()
[System.IO.File]::WriteAllBytes($icoPath, $ms.ToArray())
$bw.Dispose(); $ms.Dispose()

Write-Host ("icon written: {0} ({1} bytes)" -f $icoPath, ([System.IO.FileInfo]$icoPath).Length)
