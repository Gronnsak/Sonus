; Sonus Setup, built with Inno Setup 7 by tools\Make-Release.ps1 (it publishes release\Sonus and draws the wizard
; images in release\installer first, then passes AppVersion).
;
; Installs for the current user, in %LOCALAPPDATA%\Programs\Sonus (Windows' per-user program folder): no
; administrator rights, like Sonus itself (settings in %APPDATA%\Sonus, Start with Windows under HKCU). When the
; .NET Desktop Runtime Sonus needs is missing, it offers to download it from Microsoft and install it.
; Paths are relative to this file, so Setup carries no folder of the PC it was built on.

#ifndef AppVersion
  #error Build with tools\Make-Release.ps1 -Version x.y.z
#endif
#ifndef DotNetMajor
  #define DotNetMajor "10"                          ; Sonus.csproj: net10.0-windows
#endif
#define DotNetUrl "https://aka.ms/dotnet/" + DotNetMajor + ".0/windowsdesktop-runtime-win-x64.exe"

#ifdef InstallerTest
  ; tools\Test-Installer.ps1: its own app id and names no real Sonus uses, so a test never touches an installed
  ; or running Sonus
  #define AppId "{{6A0B1E44-0C51-4C38-9F5B-6E2C1F1A7D20}"
  #define AppName "Sonus Installer Test"
  #define SonusMutex "Local\Sonus.InstallerTest"
  #define SonusExitEvent "Local\Sonus.InstallerTest.Exit"
  #define SonusProcess "Sonus-InstallerTest.exe"
  #define RunValue "Sonus-InstallerTest"
#else
  #define AppId "{{33A5394D-C25E-4669-AE43-6D28A14E1AB8}" ; never change: Windows knows the installed Sonus by it
  #define AppName "Sonus"
  #define SonusMutex "Local\Sonus.SingleInstance"   ; App.xaml.cs
  #define SonusExitEvent "Local\Sonus.Exit"         ; App.xaml.cs
  #define SonusProcess "Sonus.exe"
  #define RunValue "Sonus"                          ; Autostart.cs
#endif

[Setup]
AppId={#AppId}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\Sonus.exe
VersionInfoVersion={#AppVersion}
VersionInfoProductName=Sonus
VersionInfoDescription=Sonus Setup
; For the current user only: {autopf} is then %LOCALAPPDATA%\Programs
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
; Short: the folder page installs (an update, which skips it, shows the Ready page instead)
DisableReadyPage=yes
; Sonus is an x64 program (emulated on Arm64 Windows), so it needs the x64 .NET
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Setup asks a running Sonus to exit itself (CloseSonus), so the volumes Fade lowered go back
CloseApplications=no
WizardStyle=modern dynamic
; The app icon on a transparent background, for light and dark alike (dark mode has its own built-in pictures)
WizardSmallImageFile=..\release\installer\small-*.png
WizardSmallImageFileDynamicDark=..\release\installer\small-*.png
WizardImageFile=..\release\installer\large-*.png
WizardImageFileDynamicDark=..\release\installer\large-*.png
SetupIconFile=..\src\Sonus\Assets\Sonus.ico
OutputDir=..\release
OutputBaseFilename=Sonus-Setup-{#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Messages]
SelectDirLabel3=Sonus is installed just for you, so Windows won't ask for administrator rights.
SelectDirBrowseLabel=Click Install to continue, or Browse to pick another folder.
FinishedHeadingLabel=Sonus is installed
FinishedLabelNoIcons=Sonus lives in the tray, by the clock: click its icon to open the mixer. If you can't see it, click the ^ arrow next to the clock.%n%nSonus also starts with Windows. You can turn that off in its tray menu.
FinishedLabel=Sonus lives in the tray, by the clock: click its icon to open the mixer. If you can't see it, click the ^ arrow next to the clock.%n%nSonus also starts with Windows. You can turn that off in its tray menu.

[Files]
Source: "..\release\Sonus\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\Sonus.exe"

[Run]
Filename: "{app}\Sonus.exe"; Description: "Start Sonus"; Flags: nowait postinstall skipifsilent; Check: DotNetInstalled

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  EVENT_MODIFY_STATE = $0002;

var
  DotNetPage: TDownloadWizardPage;
  DotNetSkipped: Boolean;     // the user chose to install Sonus without it

function OpenEvent(DesiredAccess: Cardinal; InheritHandle: BOOL; Name: String): THandle;
  external 'OpenEventW@kernel32.dll stdcall';
function SetEvent(Event: THandle): BOOL;
  external 'SetEvent@kernel32.dll stdcall';
function CloseHandle(Handle: THandle): BOOL;
  external 'CloseHandle@kernel32.dll stdcall';

{ .NET }

// The .NET Desktop Runtime Sonus needs, where the Sonus.exe launcher looks for it: a <major>.x folder of the x64
// .NET, in the folder its installer registered (else the default one)
function DotNetInstalled: Boolean;
var
  Root: String;
  Found: TFindRec;
begin
  Result := False;
  if not RegQueryStringValue(HKLM32, 'SOFTWARE\dotnet\Setup\InstalledVersions\x64', 'InstallLocation', Root) then
    Root := ExpandConstant('{commonpf64}\dotnet');
  Root := AddBackslash(Root) + 'shared\Microsoft.WindowsDesktop.App\';
  if FindFirst(Root + '{#DotNetMajor}.*', Found) then
  try
    repeat
      Result := FileExists(Root + Found.Name + '\PresentationFramework.dll');
    until Result or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

// Signed by Microsoft (a link that no longer leads to the installer lands on a web page instead)
function SignedByMicrosoft(FileName: String): Boolean;
var
  Code: Integer;
begin
  StringChangeEx(FileName, '''', '''''', True);
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "$s = Get-AuthenticodeSignature -LiteralPath ''' + FileName + '''; ' +
    'if ($s.Status -eq ''Valid'' -and $s.SignerCertificate.Subject -like ''*O=Microsoft Corporation,*'') ' +
    '{ exit 0 } else { exit 1 }"', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  Log(Format('Microsoft signature: %d', [Code]));
end;

// Downloads the .NET Desktop Runtime from Microsoft and runs its installer, which asks Windows for permission (.NET
// is installed for the whole PC). Returns what went wrong, or '' when .NET is there.
function InstallDotNet: String;
var
  Exe: String;
  Code: Integer;
begin
  Result := '';
  Exe := ExpandConstant('{tmp}\dotnet-desktop-runtime.exe');
  DotNetPage.Clear;
  DotNetPage.Add('{#DotNetUrl}', 'dotnet-desktop-runtime.exe', '');
  DotNetPage.Show;
  try
    try
      DotNetPage.Download;
      if not SignedByMicrosoft(Exe) then
        Result := 'The download from Microsoft wasn''t the .NET installer. Try again later.'
      else
      begin
        DotNetPage.AbortButton.Hide;
        DotNetPage.ProgressBar.Style := npbstMarquee;
        DotNetPage.SetText('Installing .NET {#DotNetMajor} Desktop Runtime...',
          'Windows asks for permission first. This takes a minute.');
        if not Exec(Exe, '/install /passive /norestart', '', SW_SHOW, ewWaitUntilTerminated, Code) then
          Result := SysErrorMessage(Code)
        else if not DotNetInstalled then
        begin
          if Code = 1602 then
            Result := 'The .NET installation was cancelled.'
          else
            Result := Format('The .NET installer stopped with code %d.', [Code]);
        end;
        Log(Format('.NET installer: %d', [Code]));
      end;
    except
      if DotNetPage.AbortedByUser then
        Result := 'The download was stopped.'
      else
        Result := GetExceptionMessage;
    end;
  finally
    DotNetPage.ProgressBar.Style := npbstNormal;
    DotNetPage.Hide;
  end;
end;

// Sonus can't start without .NET: one button installs it, another goes on without it, Cancel stays on the page
function OfferDotNet: Boolean;
var
  Error: String;
begin
  case TaskDialogMsgBox('Sonus needs .NET {#DotNetMajor}',
      'Sonus runs on Microsoft''s free .NET {#DotNetMajor} Desktop Runtime, which isn''t on this PC yet.',
      mbInformation, MB_YESNOCANCEL, [   // (a line starting with [ would be read as a new section)
        'Install .NET for me'#10'Setup downloads it from Microsoft (about 60 MB) and installs it. ' +
          'Windows asks for permission first.',
        'Not now'#10'Sonus is installed, but it can''t start until .NET {#DotNetMajor} is installed.'],
      IDYES) of
    IDYES:
      begin
        Result := True;
        repeat
          Error := InstallDotNet;
          if Error = '' then
            Exit;
          Log('.NET: ' + Error);
        until TaskDialogMsgBox('.NET {#DotNetMajor} wasn''t installed', Error, mbError, MB_RETRYCANCEL, [
          'Try again', 'Install Sonus without .NET'], 0) <> IDRETRY;
        DotNetSkipped := True;
      end;
    IDNO:
      begin
        Result := True;
        DotNetSkipped := True;
      end;
  else
    Result := False;
  end;
end;

{ A running Sonus }

function SonusRunning: Boolean;
begin
  Result := CheckForMutexes('{#SonusMutex}');
end;

// Asks a running Sonus to exit, as from its tray menu, so the volumes Fade lowered go back and its tray icon goes
// away. One that hasn't exited after 5 seconds (older versions can't be asked) is stopped.
procedure CloseSonus;
var
  Event: THandle;
  I, Code: Integer;
begin
  if not SonusRunning then
    Exit;
  Event := OpenEvent(EVENT_MODIFY_STATE, False, '{#SonusExitEvent}');
  if Event <> 0 then
  begin
    SetEvent(Event);
    CloseHandle(Event);
    Log('Asked Sonus to exit');
    for I := 1 to 50 do
    begin
      if not SonusRunning then
        Exit;
      Sleep(100);
    end;
  end;
  Log('Sonus is still running: stopping it');
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im {#SonusProcess}', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for I := 1 to 30 do
  begin
    if not SonusRunning then
      Exit;
    Sleep(100);
  end;
end;

// As Autostart.cs writes it
function SonusCommand: String;
begin
  Result := '"' + ExpandConstant('{app}\Sonus.exe') + '"';
end;

{ Setup and Uninstall }

procedure InitializeWizard;
begin
  DotNetPage := CreateDownloadPage('Getting .NET {#DotNetMajor}',
    'Sonus runs on Microsoft''s .NET {#DotNetMajor} Desktop Runtime.', nil);
  DotNetPage.ShowBaseNameInsteadOfUrl := True;
  Log(Format('.NET {#DotNetMajor} Desktop Runtime installed: %d', [Ord(DotNetInstalled)]));
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectDir then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall);
  if (CurPageID = wpFinished) and not DotNetInstalled then
  begin
    WizardForm.FinishedHeadingLabel.Caption := 'Sonus is installed, but needs .NET';
    WizardForm.FinishedLabel.Caption := 'Sonus can''t start until Microsoft''s .NET {#DotNetMajor} Desktop ' +
      'Runtime is installed. Run this Setup again and choose Install .NET for me.';
  end;
end;

// The page whose button says Install: the folder page, or the Ready page of an update
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID in [wpSelectDir, wpReady]) and not WizardSilent and not DotNetSkipped and not DotNetInstalled then
    Result := OfferDotNet;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  CloseSonus;
  if SonusRunning then
    Result := 'Sonus is still running. Choose Exit in its tray menu, then run Setup again.'
  else
    Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Current: String;
begin
  // Start with Windows was on for a Sonus elsewhere (an unzipped copy): it now starts this one
  if (CurStep = ssPostInstall) and RegQueryStringValue(HKCU, RunKey, '{#RunValue}', Current) and
     (CompareText(Current, SonusCommand) <> 0) then
  begin
    RegWriteStringValue(HKCU, RunKey, '{#RunValue}', SonusCommand);
    Log('Start with Windows: now ' + SonusCommand + ', was ' + Current);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Current: String;
begin
  if CurUninstallStep = usUninstall then
    CloseSonus;
  // Start with Windows pointed at the copy just removed. Settings stay in %APPDATA%\Sonus.
  if (CurUninstallStep = usPostUninstall) and RegQueryStringValue(HKCU, RunKey, '{#RunValue}', Current) and
     (CompareText(Current, SonusCommand) = 0) then
    RegDeleteValue(HKCU, RunKey, '{#RunValue}');
end;
