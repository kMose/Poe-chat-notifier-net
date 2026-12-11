# Generates src/app.ico: a multi-resolution icon for the exe and window.
# Rebuildable from source, so the repository ships no opaque binary.
param(
    [string]$Out
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$repoRoot = (Get-Item -LiteralPath $PSScriptRoot).Parent.FullName
if (-not $Out) { $Out = Join-Path $repoRoot 'src\app.ico' }

function New-IconBitmap {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap -ArgumentList $Size, $Size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.Clear([System.Drawing.Color]::Transparent)

        $gold = [System.Drawing.Color]::FromArgb(255, 214, 168, 92)
        $dark = [System.Drawing.Color]::FromArgb(255, 60, 45, 25)

        $body = New-Object System.Drawing.Rectangle -ArgumentList 0, ([int]($Size * 0.06)), ($Size - 1), ([int]($Size * 0.82))
        $fill = New-Object System.Drawing.SolidBrush -ArgumentList $gold
        $penWidth = [float][Math]::Max(1.0, $Size / 16.0)
        $pen = New-Object System.Drawing.Pen -ArgumentList $dark, $penWidth
        try {
            $g.FillEllipse($fill, $body)
            $g.DrawEllipse($pen, $body)
        }
        finally {
            $fill.Dispose()
            $pen.Dispose()
        }

        $p1 = New-Object System.Drawing.PointF -ArgumentList ([float]($Size * 0.22)), ([float]($Size * 0.72))
        $p2 = New-Object System.Drawing.PointF -ArgumentList ([float]($Size * 0.10)), ([float]($Size * 0.99))
        $p3 = New-Object System.Drawing.PointF -ArgumentList ([float]($Size * 0.52)), ([float]($Size * 0.78))
        $tailFill = New-Object System.Drawing.SolidBrush -ArgumentList $gold
        try {
            $g.FillPolygon($tailFill, @($p1, $p2, $p3))
        }
        finally {
            $tailFill.Dispose()
        }

        $font = New-Object System.Drawing.Font -ArgumentList 'Segoe UI', ([float]($Size * 0.48)), ([System.Drawing.FontStyle]::Bold), ([System.Drawing.GraphicsUnit]::Pixel)
        $textBrush = New-Object System.Drawing.SolidBrush -ArgumentList $dark
        $sf = New-Object System.Drawing.StringFormat
        try {
            $sf.Alignment = [System.Drawing.StringAlignment]::Center
            $sf.LineAlignment = [System.Drawing.StringAlignment]::Center
            $rect = New-Object System.Drawing.RectangleF -ArgumentList 0, 0, $Size, ([float]($Size * 0.84))
            $g.DrawString('!', $font, $textBrush, $rect, $sf)
        }
        finally {
            $font.Dispose()
            $textBrush.Dispose()
            $sf.Dispose()
        }
    }
    finally {
        $g.Dispose()
    }
    return $bmp
}

function Get-PngBytes {
    param([System.Drawing.Bitmap]$Bitmap)
    $ms = New-Object System.IO.MemoryStream
    try {
        $Bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        return , $ms.ToArray()
    }
    finally {
        $ms.Dispose()
    }
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$images = New-Object System.Collections.ArrayList
foreach ($s in $sizes) {
    $bmp = New-IconBitmap -Size $s
    try {
        [void]$images.Add((Get-PngBytes -Bitmap $bmp))
    }
    finally {
        $bmp.Dispose()
    }
}

$outDir = Split-Path -Parent $Out
if (-not (Test-Path $outDir)) { New-Item -ItemType Directory -Path $outDir | Out-Null }

$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter -ArgumentList $fs
try {
    # ICONDIR
    $bw.Write([int16]0)              # reserved
    $bw.Write([int16]1)              # type = icon
    $bw.Write([int16]$sizes.Count)

    $offset = 6 + (16 * $sizes.Count)
    for ($i = 0; $i -lt $sizes.Count; $i++) {
        $dim = $sizes[$i]
        if ($dim -ge 256) { $dim = 0 }
        $bw.Write([byte]$dim)        # width
        $bw.Write([byte]$dim)        # height
        $bw.Write([byte]0)           # palette count
        $bw.Write([byte]0)           # reserved
        $bw.Write([int16]1)          # planes
        $bw.Write([int16]32)         # bits per pixel
        $bw.Write([int]$images[$i].Length)
        $bw.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($img in $images) { $bw.Write([byte[]]$img) }
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}

Write-Host ("app.ico written: {0:N0} bytes, {1} sizes" -f (Get-Item $Out).Length, $sizes.Count)
