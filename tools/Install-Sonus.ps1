# Publishes Sonus to <repo>\dist (portable: data in dist\data) and starts it from there.
# Re-run after changes to update the installed copy. "Start with Windows" (tray menu or Settings)
# points at dist\Sonus.exe.
#
# Usage (from the repo root):
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\Install-Sonus.ps1 [-NoStart]

param([switch]$NoStart)

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$dest = Join-Path $repo 'dist'

Write-Host "Stopping running instances..."
Get-Process Sonus -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

Write-Host "Publishing Release build to $dest ..."
dotnet publish (Join-Path $repo 'src\Sonus') -c Release -o $dest --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Portable marker: the app keeps its data (settings, icon cache, log) in dist\data
Set-Content -Path (Join-Path $dest 'portable') -Value 'Data lives in the data folder next to the exe.' -Encoding utf8
New-Item -ItemType Directory -Force (Join-Path $dest 'data') | Out-Null

$exe = Join-Path $dest 'Sonus.exe'
if (-not $NoStart) {
    Write-Host "Starting $exe"
    Start-Process $exe
}
