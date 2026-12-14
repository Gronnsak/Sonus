# Builds the zip for a GitHub release: release\Sonus-<version>.zip, a Sonus folder with Sonus.exe and its files.
# Built apart from dist\ (whose data folder holds settings, log and icon cache). Not portable: the app keeps its data
# in %APPDATA%\Sonus; an empty file named "portable" next to Sonus.exe keeps it in a data folder there instead.
# Stops if any file holds the Windows user name or the folder it was built in.
#
# Usage (from the repo root):
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\Make-Release.ps1 -Version 1.0.0

param([Parameter(Mandatory = $true)][string]$Version)

$ErrorActionPreference = 'Stop'
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Give the version as 1.0.0, not '$Version'" }
$repo = Split-Path $PSScriptRoot -Parent
$out = Join-Path $repo 'release'
$stage = Join-Path $out 'Sonus'
$zip = Join-Path $out "Sonus-$Version.zip"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }

Write-Host "Publishing Sonus $Version ..."
dotnet publish (Join-Path $repo 'src\Sonus') -c Release -o $stage -p:Version=$Version --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Nothing personal: the user name and the build folder, as 8-bit and as UTF-16 text (.NET keeps strings as UTF-16)
$needles = @($env:USERNAME, $env:USERPROFILE, $repo) | Where-Object { $_ }
$latin1 = [Text.Encoding]::GetEncoding(28591)
foreach ($file in Get-ChildItem $stage -File -Recurse) {
    $bytes = [IO.File]::ReadAllBytes($file.FullName)
    foreach ($text in @($latin1.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))) {
        foreach ($needle in $needles) {
            if ($text.IndexOf($needle, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
                throw "$($file.Name) contains '$needle': not released"
            }
        }
    }
}

Compress-Archive -Path $stage -DestinationPath $zip
$kb = [math]::Round((Get-Item $zip).Length / 1KB)
Write-Host "Ready: $zip ($kb KB). Checked: no file holds the user name or the build folder."
