# Builds a GitHub release in release\:
#   Sonus-Setup-<version>.exe  the installer (installer\Sonus.iss, Inno Setup 7): installs for the current user in
#                              %LOCALAPPDATA%\Programs\Sonus and gets the .NET Desktop Runtime when it is missing
#   Sonus-<version>.zip        a Sonus folder with Sonus.exe and its files, for those who'd rather unzip
# Built apart from dist\ (whose data folder holds settings, log and icon cache). Not portable: the app keeps its data
# in %APPDATA%\Sonus; an empty file named "portable" next to Sonus.exe keeps it in a data folder there instead.
# Stops if any file holds the Windows user name or the folder it was built in.
#
# Needs Inno Setup 7 (only here, to build the installer): winget install --id JRSoftware.InnoSetup.7
# Usage (from the repo root):
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\Make-Release.ps1 -Version 1.0.0

param([Parameter(Mandatory = $true)][string]$Version)

$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Give the version as 1.0.0, not '$Version'" }
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $repo 'release'
$stage = Join-Path $out 'Sonus'
$pictures = Join-Path $out 'installer'
$zip = Join-Path $out "Sonus-$Version.zip"
$setup = Join-Path $out "Sonus-Setup-$Version.exe"

# Inno Setup's compiler: installed for this user (winget, as above) or for everyone, or on PATH
$iscc = @($env:LOCALAPPDATA, $env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ } |
    ForEach-Object { Join-Path $_ $(if ($_ -eq $env:LOCALAPPDATA) { 'Programs\Inno Setup 7\ISCC.exe' } else { 'Inno Setup 7\ISCC.exe' }) } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
if (-not $iscc) { throw 'Inno Setup 7 builds the installer: winget install --id JRSoftware.InnoSetup.7' }

foreach ($old in @($stage, $pictures, $zip, $setup)) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }

Write-Host "Publishing Sonus $Version ..."
dotnet publish (Join-Path $repo 'src\Sonus') -c Release -o $stage -p:Version=$Version --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Nothing personal: the user name and the build folder, as 8-bit and as UTF-16 text (.NET keeps strings as UTF-16)
$needles = @($env:USERNAME, $env:USERPROFILE, $repo) | Where-Object { $_ }
$latin1 = [Text.Encoding]::GetEncoding(28591)
function Assert-NothingPersonal([IO.FileInfo]$file) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    foreach ($text in @($latin1.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))) {
        foreach ($needle in $needles) {
            if ($text.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                throw "$($file.Name) contains '$needle': not released"
            }
        }
    }
}
Get-ChildItem $stage -File -Recurse | ForEach-Object { Assert-NothingPersonal $_ }

Compress-Archive -Path $stage -DestinationPath $zip

# The installer's pictures, from the app icon's 256 px image: the small one in the top right corner and the large one
# on the last page (164:314, the icon in the middle), at the sizes Inno Setup asks for at 100-250 % scale
Add-Type -AssemblyName System.Drawing
$icoBytes = [IO.File]::ReadAllBytes((Join-Path $repo 'src\Sonus\Assets\Sonus.ico'))
$icon = $null
for ($i = 0; $i -lt [BitConverter]::ToUInt16($icoBytes, 4); $i++) {
    $entry = 6 + 16 * $i
    if ($icoBytes[$entry] -eq 0) {                        # width 0 = 256 px, stored as PNG
        $length = [BitConverter]::ToInt32($icoBytes, $entry + 8)
        $offset = [BitConverter]::ToInt32($icoBytes, $entry + 12)
        $icon = [System.Drawing.Image]::FromStream([IO.MemoryStream]::new($icoBytes, $offset, $length))
    }
}
if (-not $icon) { throw 'Sonus.ico has no 256 px image' }
New-Item -ItemType Directory -Force $pictures | Out-Null
function Save-Picture([string]$name, [int]$width, [int]$height, [int]$iconSize) {
    $bmp = New-Object System.Drawing.Bitmap $width, $height, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.DrawImage($icon, [int](($width - $iconSize) / 2), [int](($height - $iconSize) / 2), $iconSize, $iconSize)
    $g.Dispose()
    $bmp.Save((Join-Path $pictures $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}
foreach ($size in 58, 77, 97, 116, 124, 143, 159) { Save-Picture "small-$size.png" $size $size $size }
foreach ($size in @(@(202, 386), @(269, 515), @(336, 643), @(403, 772), @(430, 824), @(498, 953), @(534, 1022))) {
    Save-Picture "large-$($size[0]).png" $size[0] $size[1] ([int]($size[0] * 0.5))
}
$icon.Dispose()

Write-Host "Building the installer ..."
& $iscc /Q "/DAppVersion=$Version" (Join-Path $repo 'installer\Sonus.iss')
if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }
Assert-NothingPersonal (Get-Item $setup)

$kb = { param($f) [math]::Round((Get-Item $f).Length / 1KB) }
Write-Host "Ready: $setup ($(& $kb $setup) KB) and $zip ($(& $kb $zip) KB)."
Write-Host 'Checked: no file holds the user name or the build folder.'
