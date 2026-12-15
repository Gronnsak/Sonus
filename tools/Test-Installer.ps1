# Tests the installer without touching an installed or running Sonus. Builds installer\Sonus.iss with InstallerTest
# (its own app id, mutex, exit event and Start with Windows value) from release\Sonus, so run Make-Release.ps1 first.
# Then, silently, in a temporary folder:
#   install     files, Start menu shortcut, Apps entry; Start with Windows set for an older copy now starts this one
#   update      a stand-in for a running Sonus (holds the mutex, waits on the exit event) is asked to exit
#   stuck       a stand-in that doesn't listen: Setup stops and says Sonus is still running
#   uninstall   files, shortcut, Apps entry and Start with Windows are gone
# Never starts the installed Sonus.exe and never runs the .NET installer.
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\Test-Installer.ps1

$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$iscc = @($env:LOCALAPPDATA, $env:ProgramFiles, ${env:ProgramFiles(x86)}) | Where-Object { $_ } |
    ForEach-Object { Join-Path $_ $(if ($_ -eq $env:LOCALAPPDATA) { 'Programs\Inno Setup 7\ISCC.exe' } else { 'Inno Setup 7\ISCC.exe' }) } |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
if (-not $iscc) { throw 'Inno Setup 7 is needed: winget install --id JRSoftware.InnoSetup.7' }
if (-not (Test-Path (Join-Path $repo 'release\installer'))) { throw 'Run tools\Make-Release.ps1 first' }

# The names InstallerTest gives (installer\Sonus.iss)
$appKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6A0B1E44-0C51-4C38-9F5B-6E2C1F1A7D20}_is1'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$runValue = 'Sonus-InstallerTest'
$mutex = 'Local\Sonus.InstallerTest'
$exitEvent = 'Local\Sonus.InstallerTest.Exit'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'Sonus Installer Test.lnk'

$work = Join-Path $env:TEMP 'Sonus-InstallerTest'
$dir = Join-Path $work 'Sonus'
if (Test-Path $appKey) { throw "A test install is still there ($appKey): uninstall it first" }
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory $work | Out-Null

$failed = 0
function Check([string]$what, [bool]$ok) {
    if ($ok) { Write-Host "  ok    $what" } else { Write-Host "  FAIL  $what" -ForegroundColor Red; $script:failed++ }
}
function Get-RunValue { (Get-ItemProperty $runKey -Name $runValue -ErrorAction SilentlyContinue).$runValue }
function Start-Setup([string]$exe, [string]$log, [string[]]$more) {
    $p = Start-Process $exe -ArgumentList (@('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$log`"") + $more) -Wait -PassThru
    $p.ExitCode
}
# A stand-in for a running Sonus: holds the mutex; one that listens exits when the exit event is set
function Start-StandIn([bool]$listens, [string]$signaled) {
    $ready = Join-Path $work 'stand-in ready'
    Remove-Item $ready -ErrorAction SilentlyContinue
    $script = "`$m = New-Object Threading.Mutex(`$true, '$mutex'); " +
        $(if ($listens) { "`$e = New-Object Threading.EventWaitHandle(`$false, 'AutoReset', '$exitEvent'); " } else { '' }) +
        "Set-Content -LiteralPath '$ready' 'ready'; " +
        $(if ($listens) { "if (`$e.WaitOne(60000)) { Set-Content -LiteralPath '$signaled' 'exit event set' }" } else { 'Start-Sleep 60' })
    $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($script))
    $p = Start-Process powershell -ArgumentList '-NoProfile', '-WindowStyle', 'Hidden', '-EncodedCommand', $encoded -PassThru
    for ($i = 0; $i -lt 100 -and -not (Test-Path $ready); $i++) { Start-Sleep -Milliseconds 100 }
    if (-not (Test-Path $ready)) { $p.Kill(); throw 'The stand-in did not start' }
    $p
}

Write-Host 'Building the test installers ...'
foreach ($v in '0.0.1', '0.0.2') {
    & $iscc /Q /DInstallerTest "/DAppVersion=$v" "/O$work" "/FSetup-$v" (Join-Path $repo 'installer\Sonus.iss')
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE)" }
}
$command = "`"$dir\Sonus.exe`""

try {
    Write-Host 'Install'
    Set-ItemProperty $runKey -Name $runValue -Value '"C:\Older copy\Sonus.exe"'
    $code = Start-Setup "$work\Setup-0.0.1.exe" "$work\install.log" @("/DIR=`"$dir`"")
    Check 'Setup finished (exit code 0)' ($code -eq 0)
    Check 'Sonus.exe and its files are in the folder' ((Test-Path "$dir\Sonus.exe") -and (Test-Path "$dir\Sonus.dll"))
    Check 'Start menu shortcut' (Test-Path $shortcut)
    Check 'Apps entry with version 0.0.1' ((Get-ItemProperty $appKey -ErrorAction SilentlyContinue).DisplayVersion -eq '0.0.1')
    Check 'Start with Windows now starts this copy' ((Get-RunValue) -eq $command)

    Write-Host 'Update while Sonus runs'
    $signaled = Join-Path $work 'stand-in asked to exit'
    $standIn = Start-StandIn $true $signaled
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $code = Start-Setup "$work\Setup-0.0.2.exe" "$work\update.log" @()
    Check "Setup finished (exit code $code, $([math]::Round($watch.Elapsed.TotalSeconds, 1)) s)" ($code -eq 0)
    Check 'The running Sonus was asked to exit, and did' ((Test-Path $signaled) -and $standIn.WaitForExit(5000))
    Check 'Apps entry with version 0.0.2' ((Get-ItemProperty $appKey -ErrorAction SilentlyContinue).DisplayVersion -eq '0.0.2')
    Check 'Same folder as before' ((Get-ItemProperty $appKey).InstallLocation -eq "$dir\")

    Write-Host 'Update while a Sonus that does not listen runs'
    $standIn = Start-StandIn $false ''
    $code = Start-Setup "$work\Setup-0.0.2.exe" "$work\stuck.log" @()
    Check "Setup stopped (exit code $code)" ($code -ne 0)
    Check 'and said Sonus is still running' ((Get-Content "$work\stuck.log" -Raw) -match 'Sonus is still running')
    if (-not $standIn.HasExited) { $standIn.Kill() }

    Write-Host 'Uninstall'
    $uninstaller = (Get-ItemProperty $appKey).UninstallString.Trim('"')
    Start-Process $uninstaller -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$work\uninstall.log`"" -Wait
    for ($i = 0; $i -lt 100 -and ((Test-Path $appKey) -or (Test-Path "$dir\Sonus.exe")); $i++) { Start-Sleep -Milliseconds 100 }
    Check 'Files are gone' (-not (Test-Path "$dir\Sonus.exe"))
    Check 'Start menu shortcut is gone' (-not (Test-Path $shortcut))
    Check 'Apps entry is gone' (-not (Test-Path $appKey))
    Check 'Start with Windows is gone' ($null -eq (Get-RunValue))
}
finally {
    Remove-ItemProperty $runKey -Name $runValue -ErrorAction SilentlyContinue
}

if ($failed) { Write-Host "$failed check(s) failed. Logs: $work" -ForegroundColor Red; exit 1 }
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'All checks passed.' -ForegroundColor Green
