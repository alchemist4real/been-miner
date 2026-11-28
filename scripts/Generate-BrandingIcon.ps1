<#
.SYNOPSIS
    Generates a crisp, multi-resolution white minimalistic HD icon (been-miner.ico)
    and 256x256 logo PNG using built-in .NET System.Drawing.
#>
$ErrorActionPreference = "Stop"
$Root = Split-Path -Parent $PSScriptRoot
$AssetsDir = Join-Path $Root "assets"
New-Item -ItemType Directory -Force -Path $AssetsDir | Out-Null

Add-Type -AssemblyName System.Drawing

function New-RoundedRectPath {
    param([float]$x, [float]$y, [float]$w, [float]$h, [float]$r)
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Render-BeenIconBitmap {
    param([int]$Size)
    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $pad = [float]($Size * 0.06)
    $box = [float]($Size - ($pad * 2))
    $radius = [float]($Size * 0.22)

    # White minimalistic squircle with subtle cool border
    $bgPath = New-RoundedRectPath $pad $pad $box $box $radius
    $bgBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
    $g.FillPath($bgBrush, $bgPath)

    $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 203, 213, 225), [float][math]::Max(1.0, $Size * 0.025))
    $g.DrawPath($borderPen, $bgPath)

    # Minimalist geometric hexagon + inner node mark in deep slate (#0F172A) & sky accent (#0284C7)
    $cx = [float]($Size / 2.0)
    $cy = [float]($Size / 2.0)
    $rOuter = [float]($Size * 0.28)
    $rInner = [float]($Size * 0.11)

    $hexPts = New-Object 'System.Drawing.PointF[]' 6
    for ($i = 0; $i -lt 6; $i++) {
        $ang = ($i * 60 - 90) * [math]::PI / 180.0
        $hexPts[$i] = New-Object System.Drawing.PointF([float]($cx + $rOuter * [math]::Cos($ang)), [float]($cy + $rOuter * [math]::Sin($ang)))
    }

    $hexPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 15, 23, 42), [float][math]::Max(1.5, $Size * 0.065))
    $hexPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawPolygon($hexPen, $hexPts)

    # Vertical minimalist stem inside hexagon
    $stemPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 15, 23, 42), [float][math]::Max(1.2, $Size * 0.055))
    $stemPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $stemPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $g.DrawLine($stemPen, $cx, [float]($cy - $rOuter * 0.65), $cx, [float]($cy + $rOuter * 0.65))

    # Sky-blue core dot
    $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 2, 132, 199))
    $g.FillEllipse($dotBrush, $cx - $rInner, $cy - $rInner, $rInner * 2, $rInner * 2)

    $g.Dispose()
    return $bmp
}

# Save 256x256 PNG logo
$pngPath = Join-Path $AssetsDir "been-miner-logo.png"
$logoBmp = Render-BeenIconBitmap 256
$logoBmp.Save($pngPath, [System.Drawing.Imaging.ImageFormat]::Png)
$logoBmp.Dispose()

# Build multi-resolution PNG-encoded ICO (16, 32, 48, 64, 256)
$sizes = @(16, 32, 48, 64, 256)
$icoPath = Join-Path $AssetsDir "been-miner.ico"
$pngStreams = @()
foreach ($s in $sizes) {
    $b = Render-BeenIconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $b.Dispose()
    $pngStreams += ,$ms.ToArray()
    $ms.Dispose()
}

$fs = [System.IO.File]::Open($icoPath, [System.IO.FileMode]::Create)
$bw = New-Object System.IO.BinaryWriter($fs)
# ICONDIR header: reserved=0, type=1 (icon), count=sizes.Count
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]
    $data = $pngStreams[$i]
    $wByte = if ($sz -ge 256) { [byte]0 } else { [byte]$sz }
    $bw.Write($wByte)            # Width
    $bw.Write($wByte)            # Height
    $bw.Write([byte]0)           # ColorCount
    $bw.Write([byte]0)           # Reserved
    $bw.Write([uint16]1)         # Planes
    $bw.Write([uint16]32)        # BitCount
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($data in $pngStreams) {
    $bw.Write($data)
}
$bw.Close()
$fs.Close()

Write-Host "[BRANDING] Generated HD icon: $icoPath and logo: $pngPath" -ForegroundColor Green
