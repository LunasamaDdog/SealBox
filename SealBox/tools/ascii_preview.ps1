# Classify a PNG into a coarse text map so the layout can be reviewed without viewing the image.
# usage: powershell -File tools\ascii_preview.ps1 <png> [cols]
param(
    [Parameter(Mandatory = $true)][string]$Path,
    [int]$Cols = 110
)
Add-Type -AssemblyName System.Drawing

$bmp = [System.Drawing.Bitmap]::FromFile((Resolve-Path $Path).Path)
$rows = [int]([math]::Round($Cols * $bmp.Height / $bmp.Width / 2.1))
$cw = $bmp.Width / $Cols
$ch = $bmp.Height / $rows
$sb = New-Object System.Text.StringBuilder

for ($r = 0; $r -lt $rows; $r++) {
    for ($c = 0; $c -lt $Cols; $c++) {
        $x0 = [int]($c * $cw); $x1 = [int](($c + 1) * $cw)
        $y0 = [int]($r * $ch); $y1 = [int](($r + 1) * $ch)
        if ($x1 -le $x0) { $x1 = $x0 + 1 }
        if ($y1 -le $y0) { $y1 = $y0 + 1 }

        $bright = 0
        $blue = 0
        $total = 0
        for ($y = $y0; $y -lt $y1; $y++) {
            for ($x = $x0; $x -lt $x1; $x++) {
                $p = $bmp.GetPixel($x, $y)
                $lum = 0.299 * $p.R + 0.587 * $p.G + 0.114 * $p.B
                if (($p.B - $p.R) -gt 70 -and $p.B -gt 170 -and $lum -gt 70) { $blue++ }
                if ($lum -gt 150) { $bright++ }
                $total++
            }
        }
        $blueRatio = if ($total -gt 0) { $blue / $total } else { 0 }
        $brightRatio = if ($total -gt 0) { $bright / $total } else { 0 }
        $avgLum = 0.0
        if ($total -gt 0) {
            $sum = 0.0
            for ($y = $y0; $y -lt $y1; $y++) {
                for ($x = $x0; $x -lt $x1; $x++) {
                    $p = $bmp.GetPixel($x, $y)
                    $sum += 0.299 * $p.R + 0.587 * $p.G + 0.114 * $p.B
                }
            }
            $avgLum = $sum / $total
        }

        $ch2 = ' '
        if ($blueRatio -gt 0.35) { $ch2 = '#' }
        elseif ($brightRatio -gt 0.28) { $ch2 = '@' }
        elseif ($brightRatio -gt 0.10) { $ch2 = '+' }
        elseif ($avgLum -gt 27) { $ch2 = '.' }
        elseif ($avgLum -gt 20) { $ch2 = ',' }
        [void]$sb.Append($ch2)
    }
    [void]$sb.AppendLine()
}
$bmp.Dispose()
Write-Host $sb.ToString()
