$ErrorActionPreference = "Stop"

$ProjectRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$SrcDir = Join-Path $ProjectRoot "src"
$AssetsDir = Join-Path $ProjectRoot "assets"
$IconPath = Join-Path $AssetsDir "app.ico"
$OutputExe = Join-Path $ProjectRoot "ScreenOff.exe"

if (-not (Test-Path $AssetsDir)) {
    New-Item -ItemType Directory -Path $AssetsDir | Out-Null
}

Add-Type -AssemblyName System.Drawing

function New-IconBitmapBytes {
    param([int]$Size)

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        $s = [float]$Size

        # Rounded dark slate monitor frame
        $padX = $s * 0.08
        $padY = $s * 0.12
        $monW = $s * 0.84
        $monH = $s * 0.62
        $radius = [Math]::Max(2.0, $s * 0.10)

        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $d = $radius * 2.0
        $path.AddArc($padX, $padY, $d, $d, 180, 90)
        $path.AddArc($padX + $monW - $d, $padY, $d, $d, 270, 90)
        $path.AddArc($padX + $monW - $d, $padY + $monH - $d, $d, $d, 0, 90)
        $path.AddArc($padX, $padY + $monH - $d, $d, $d, 90, 90)
        $path.CloseFigure()

        $bgBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
            [System.Drawing.PointF]::new($padX, $padY),
            [System.Drawing.PointF]::new($padX + $monW, $padY + $monH),
            [System.Drawing.Color]::FromArgb(255, 24, 34, 56),
            [System.Drawing.Color]::FromArgb(255, 11, 16, 28)
        )
        $g.FillPath($bgBrush, $path)

        $borderWidth = [Math]::Max(1.2, $s * 0.06)
        $borderPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 96, 165, 250), $borderWidth)
        $g.DrawPath($borderPen, $path)

        # Stand neck & base
        $standColor = [System.Drawing.Color]::FromArgb(255, 100, 116, 139)
        $standBrush = New-Object System.Drawing.SolidBrush($standColor)
        $neckW = $s * 0.14
        $neckH = $s * 0.10
        $neckX = ($s - $neckW) / 2.0
        $neckY = $padY + $monH + ($borderWidth * 0.25)
        $g.FillRectangle($standBrush, $neckX, $neckY, $neckW, $neckH)

        $baseW = $s * 0.42
        $baseH = [Math]::Max(1.5, $s * 0.07)
        $baseX = ($s - $baseW) / 2.0
        $baseY = $neckY + $neckH - ($baseH * 0.2)
        $g.FillRectangle($standBrush, $baseX, $baseY, $baseW, $baseH)

        # Crescent moon inside screen
        $moonSize = $s * 0.34
        $moonX = $s * 0.31
        $moonY = $padY + ($monH - $moonSize) / 2.0

        $moonRegion = New-Object System.Drawing.Region
        $outerMoon = New-Object System.Drawing.Drawing2D.GraphicsPath
        $outerMoon.AddEllipse($moonX, $moonY, $moonSize, $moonSize)
        $moonRegion.MakeEmpty()
        $moonRegion.Union($outerMoon)

        $cutMoon = New-Object System.Drawing.Drawing2D.GraphicsPath
        $cutMoon.AddEllipse($moonX + $moonSize * 0.34, $moonY - $moonSize * 0.10, $moonSize * 0.92, $moonSize * 0.92)
        $moonRegion.Exclude($cutMoon)

        $moonBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 250, 204, 21))
        $g.FillRegion($moonBrush, $moonRegion)

        # Subtle star dot
        if ($Size -ge 24) {
            $starSize = [Math]::Max(2.0, $s * 0.08)
            $starX = $s * 0.65
            $starY = $padY + $monH * 0.26
            $starBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(230, 224, 242, 254))
            $g.FillEllipse($starBrush, $starX, $starY, $starSize, $starSize)
            $starBrush.Dispose()
        }

        $moonBrush.Dispose()
        $cutMoon.Dispose()
        $outerMoon.Dispose()
        $moonRegion.Dispose()
        $standBrush.Dispose()
        $borderPen.Dispose()
        $bgBrush.Dispose()
        $path.Dispose()

        $ms = New-Object System.IO.MemoryStream
        try {
            $bwImg = New-Object System.IO.BinaryWriter($ms)
            # BITMAPINFOHEADER (40 bytes)
            $bwImg.Write([uint32]40)                 # biSize
            $bwImg.Write([int32]$Size)               # biWidth
            $bwImg.Write([int32]($Size * 2))         # biHeight (XOR + AND mask)
            $bwImg.Write([uint16]1)                  # biPlanes
            $bwImg.Write([uint16]32)                 # biBitCount
            $bwImg.Write([uint32]0)                  # biCompression (BI_RGB)
            $bwImg.Write([uint32]($Size * $Size * 4))# biSizeImage
            $bwImg.Write([int32]0)                   # biXPelsPerMeter
            $bwImg.Write([int32]0)                   # biYPelsPerMeter
            $bwImg.Write([uint32]0)                  # biClrUsed
            $bwImg.Write([uint32]0)                  # biClrImportant

            # XOR mask: 32bpp BGRA pixels, bottom-up
            $xorBytes = New-Object byte[] ($Size * $Size * 4)
            $rect = New-Object System.Drawing.Rectangle(0, 0, $Size, $Size)
            $bmpData = $bmp.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
            try {
                $rowBytes = $Size * 4
                for ($y = 0; $y -lt $Size; $y++) {
                    $srcPtr = [IntPtr]::Add($bmpData.Scan0, ($Size - 1 - $y) * $bmpData.Stride)
                    [System.Runtime.InteropServices.Marshal]::Copy($srcPtr, $xorBytes, $y * $rowBytes, $rowBytes)
                }
            }
            finally {
                $bmp.UnlockBits($bmpData)
            }
            $bwImg.Write($xorBytes)

            # AND mask: 1bpp padded to 4-byte boundary per row, bottom-up (0 = opaque/use alpha)
            $andStride = [int]([Math]::Ceiling($Size / 32.0) * 4)
            $andBytes = New-Object byte[] ($andStride * $Size)
            $bwImg.Write($andBytes)
            $bwImg.Flush()
            return $ms.ToArray()
        }
        finally {
            $ms.Dispose()
        }
    }
    finally {
        $g.Dispose()
        $bmp.Dispose()
    }
}

Write-Host "Generating icon: $IconPath"
$sizes = @(16, 32, 48, 64)
$images = @()
foreach ($sz in $sizes) {
    $bytes = New-IconBitmapBytes -Size $sz
    $images += [PSCustomObject]@{
        Size = $sz
        Bytes = $bytes
    }
}

$fs = [System.IO.File]::Open($IconPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
$bw = New-Object System.IO.BinaryWriter($fs)
try {
    # ICONDIR header (6 bytes)
    $bw.Write([uint16]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]$images.Count)

    $offset = 6 + (16 * $images.Count)
    foreach ($img in $images) {
        $dimByte = if ($img.Size -ge 256) { [byte]0 } else { [byte]$img.Size }
        $bw.Write($dimByte)                 # bWidth
        $bw.Write($dimByte)                 # bHeight
        $bw.Write([byte]0)                  # bColorCount
        $bw.Write([byte]0)                  # bReserved
        $bw.Write([uint16]1)                # wPlanes
        $bw.Write([uint16]32)               # wBitCount
        $bw.Write([uint32]$img.Bytes.Length)# dwBytesInRes
        $bw.Write([uint32]$offset)          # dwImageOffset
        $offset += $img.Bytes.Length
    }

    $bw.Flush()
    foreach ($img in $images) {
        $fs.Write($img.Bytes, 0, $img.Bytes.Length)
    }
}
finally {
    $bw.Dispose()
    $fs.Dispose()
}

$csc = Get-ChildItem "C:\Windows\Microsoft.NET\Framework64\v4.*\csc.exe" | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName
if (-not $csc) {
    throw "csc.exe not found under C:\Windows\Microsoft.NET\Framework64\v4.*"
}

$sourceFiles = Get-ChildItem $SrcDir -Filter "*.cs" | Sort-Object Name | Select-Object -ExpandProperty FullName
if (-not $sourceFiles -or $sourceFiles.Count -eq 0) {
    throw "No C# source files found in $SrcDir"
}

Write-Host "Compiling with $csc ..."
$cscArgs = @(
    "-nologo",
    "-target:winexe",
    "-optimize+",
    "-platform:x64",
    "-utf8output",
    "-win32icon:$IconPath",
    "-out:$OutputExe",
    "-r:System.dll",
    "-r:System.Core.dll",
    "-r:System.Drawing.dll",
    "-r:System.Windows.Forms.dll",
    "-r:System.Runtime.Serialization.dll"
) + $sourceFiles

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$exeInfo = Get-Item $OutputExe
Write-Host ("Build succeeded: {0} ({1:N0} bytes)" -f $exeInfo.FullName, $exeInfo.Length)
