# Draws the Sonus app icon (exe, Explorer): a rounded green square with a dark speaker glyph, like the tray icon.
# Writes src/Sonus/Assets/Sonus.ico with PNG images at 16-256 px.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\Make-AppIcon.ps1
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot "..\src\Sonus\Assets\Sonus.ico"
New-Item -ItemType Directory -Force (Split-Path $out) | Out-Null

$green = [System.Drawing.Color]::FromArgb(0x6F, 0xBF, 0x8B)   # theme Accent
$dark = [System.Drawing.Color]::FromArgb(0x14, 0x23, 0x1A)    # theme OnAccent
$edge = [System.Drawing.Color]::FromArgb(0x4F, 0x9A, 0x6A)    # a shade darker for the rim
$families = (New-Object System.Drawing.Text.InstalledFontCollection).Families.Name
$glyphFont = if ($families -contains "Segoe Fluent Icons") { "Segoe Fluent Icons" } else { "Segoe MDL2 Assets" }
$glyph = [string][char]0xE995                                   # Volume3: speaker with three waves

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.TextRenderingHint = 'AntiAliasGridFit'
    $g.Clear([System.Drawing.Color]::Transparent)

    $inset = [Math]::Max(0, [Math]::Round($size * 0.03))
    $r = [Math]::Max(3, $size * 0.22)
    $w = $size - 2 * $inset
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($inset, $inset, 2 * $r, 2 * $r, 180, 90)
    $path.AddArc($inset + $w - 2 * $r, $inset, 2 * $r, 2 * $r, 270, 90)
    $path.AddArc($inset + $w - 2 * $r, $inset + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $path.AddArc($inset, $inset + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object System.Drawing.SolidBrush $green), $path)
    if ($size -ge 32) { $g.DrawPath((New-Object System.Drawing.Pen $edge, ([Math]::Max(1, $size / 48))), $path) }

    $font = New-Object System.Drawing.Font $glyphFont, ($size * 0.6), ([System.Drawing.FontStyle]::Regular), ([System.Drawing.GraphicsUnit]::Pixel)
    $fmt = New-Object System.Drawing.StringFormat ([System.Drawing.StringFormat]::GenericTypographic)
    $fmt.Alignment = 'Center'
    $fmt.LineAlignment = 'Center'
    $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $g.DrawString($glyph, $font, (New-Object System.Drawing.SolidBrush $dark), $rect, $fmt)
    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    return ,$ms.ToArray()
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = foreach ($s in $sizes) { ,(New-IconPng $s) }

# ICO container with PNG-compressed entries (supported since Windows Vista)
$fs = [System.IO.File]::Create($out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $b = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$b); $bw.Write([byte]$b); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$images[$i].Length); $bw.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Dispose()
"Wrote $out ($((Get-Item $out).Length) bytes, sizes $($sizes -join ', '))"

# Preview PNG for checking by eye
$docs = Join-Path $PSScriptRoot "..\docs"
New-Item -ItemType Directory -Force $docs | Out-Null
[System.IO.File]::WriteAllBytes((Join-Path $docs "app-icon-256.png"), $images[-1])
