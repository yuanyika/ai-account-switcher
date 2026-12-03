$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-SwitcherIcon {
    param(
        [string]$OutPath,
        [System.Drawing.Color]$StartColor,
        [System.Drawing.Color]$EndColor
    )

    $sizes = @(16, 32, 48, 64)
    $pngList = New-Object 'System.Collections.Generic.List[byte[]]'

    foreach ($sz in $sizes) {
        $bmp = New-Object System.Drawing.Bitmap($sz, $sz, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.Clear([System.Drawing.Color]::Transparent)

            [int]$pad = [Math]::Max(1, [int][Math]::Round($sz * 0.06))
            [int]$w = $sz - ($pad * 2)
            $rect = New-Object System.Drawing.Rectangle($pad, $pad, $w, $w)
            [int]$rad = [Math]::Max(3, [int][Math]::Round($sz * 0.24))
            [int]$d = $rad * 2

            $path = New-Object System.Drawing.Drawing2D.GraphicsPath
            $path.AddArc($rect.X, $rect.Y, $d, $d, 180, 90)
            $path.AddArc($rect.Right - $d, $rect.Y, $d, $d, 270, 90)
            $path.AddArc($rect.Right - $d, $rect.Bottom - $d, $d, $d, 0, 90)
            $path.AddArc($rect.X, $rect.Bottom - $d, $d, $d, 90, 90)
            $path.CloseFigure()

            $p1 = New-Object System.Drawing.Point($rect.Left, $rect.Top)
            $p2 = New-Object System.Drawing.Point($rect.Right, $rect.Bottom)
            $brush = New-Object System.Drawing.Drawing2D.LinearGradientBrush($p1, $p2, $StartColor, $EndColor)
            $g.FillPath($brush, $path)

            [single]$penW = [Math]::Max(1.5, [single]($sz * 0.085))
            $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::White, $penW)
            $pen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
            $pen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
            $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round

            [single]$y1 = $sz * 0.37
            [single]$y2 = $sz * 0.63
            [single]$xL = $sz * 0.25
            [single]$xR = $sz * 0.75
            [single]$ah = $sz * 0.12

            $g.DrawLine($pen, $xL, $y1, $xR, $y1)
            $g.DrawLine($pen, [single]($xR - $ah), [single]($y1 - $ah), $xR, $y1)
            $g.DrawLine($pen, [single]($xR - $ah), [single]($y1 + $ah), $xR, $y1)

            $g.DrawLine($pen, $xR, $y2, $xL, $y2)
            $g.DrawLine($pen, [single]($xL + $ah), [single]($y2 - $ah), $xL, $y2)
            $g.DrawLine($pen, [single]($xL + $ah), [single]($y2 + $ah), $xL, $y2)

            $ms = New-Object System.IO.MemoryStream
            try {
                $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
                $pngList.Add($ms.ToArray())
            } finally { $ms.Dispose() }

            $pen.Dispose(); $brush.Dispose(); $path.Dispose()
        } finally {
            $g.Dispose()
            $bmp.Dispose()
        }
    }

    $fs = [System.IO.File]::Create($OutPath)
    $bw = New-Object System.IO.BinaryWriter($fs)
    try {
        $bw.Write([uint16]0)
        $bw.Write([uint16]1)
        $bw.Write([uint16]$sizes.Count)
        [uint32]$offset = 6 + (16 * $sizes.Count)
        for ($i = 0; $i -lt $sizes.Count; $i++) {
            [int]$s = $sizes[$i]
            [byte[]]$bytes = $pngList[$i]
            [byte]$dim = if ($s -ge 256) { 0 } else { [byte]$s }
            $bw.Write($dim)
            $bw.Write($dim)
            $bw.Write([byte]0)
            $bw.Write([byte]0)
            $bw.Write([uint16]1)
            $bw.Write([uint16]32)
            $bw.Write([uint32]$bytes.Length)
            $bw.Write([uint32]$offset)
            $offset += [uint32]$bytes.Length
        }
        foreach ($bytes in $pngList) { $bw.Write($bytes) }
    } finally {
        $bw.Dispose()
        $fs.Dispose()
    }
}

$assetsDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'assets'
[void][IO.Directory]::CreateDirectory($assetsDir)
New-SwitcherIcon -OutPath (Join-Path $assetsDir 'chatgpt-switcher.ico') `
    -StartColor ([System.Drawing.Color]::FromArgb(16, 185, 129)) `
    -EndColor ([System.Drawing.Color]::FromArgb(15, 118, 110))
New-SwitcherIcon -OutPath (Join-Path $assetsDir 'antigravity-switcher.ico') `
    -StartColor ([System.Drawing.Color]::FromArgb(59, 130, 246)) `
    -EndColor ([System.Drawing.Color]::FromArgb(37, 99, 235))
Write-Host 'Icons generated cleanly.'
