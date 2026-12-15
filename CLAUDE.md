# Sonus

A Windows tray volume mixer that replaces EarTrumpet. Left-click the tray icon: a flyout above the taskbar with the
output device (master volume, mute, live level) and one row per app (volume, mute, live level, hide). Settings tab:
output device, then General: pages for apps in the mixer, Fade (push to talk: apps fade down while a key is held;
with apps to exclude) and theme, start with Windows (on by default). Default look: warm dark beige with a green accent
(Theme.xaml); other themes and a Windows 11 look in Settings > Theme. `README.md` (English) shows each page.

## Layout
- `Sonus.slnx`, `src/Sonus/` (WPF + WinForms NotifyIcon, .NET 10, no NuGet packages). Build: `dotnet build Sonus.slnx`.
- `src/Sonus/Audio/CoreAudio.cs`: hand-declared Core Audio COM interfaces. **Check every IID and method order against the
  Windows SDK headers** in `C:\Program Files (x86)\Windows Kits\10\Include\10.0.26100.0\um` (mmdeviceapi.h,
  endpointvolume.h, audiopolicy.h, audioclient.h). A wrong ISimpleAudioVolume IID from memory cost a debugging round
  (2026-12-14): QueryInterface fails with E_NOINTERFACE and every app silently drops out.
- `Audio/AudioMixer.cs`: picks the device (Windows default, or the one picked in Settings), polls sessions, groups them
  per app (`AppGroup`). RCW rule: each `GetSession` is paired with one Release, except for a new session, which keeps it.
- `Audio/ProcessInfo.cs`: app key = exe name in lower case (`#system` = system sounds); names from FileDescription.
  `Aliases` merge helper processes into their app (steamwebhelper -> steam, medalencoder -> medal).
- `Audio/ProcessMeter.cs`: peak of what one process tree plays (process loopback capture on its own MTA thread), for
  recorder sessions while the flyout is open.
- `Audio/Ducker.cs` + `Input/KeyWatch.cs`: Fade (push to talk; called Fade in the UI, Duck* in code and
  settings.json). While the hotkey chosen in Settings is held, every app's session volume fades to 25 % of itself
  (S-curve in dB: down 150 ms, back up 500 ms), master volume and sliders untouched. Off by default, no key until one
  is chosen. Apps checked under Exclude apps (`DuckExclude`) keep their volume; changed while lowered, they follow at
  once (`AudioMixer.SetDuckExcluded`). KeyWatch is a WH_KEYBOARD_LL hook on its own thread: sees key-down and key-up
  without taking the key (the push-to-talk program's own RegisterHotKey keeps working). Windows drops such a hook
  silently when it keeps a keystroke waiting too long, so KeyWatch compiles its callback first, runs at high priority
  and watches the hook with raw input: keystrokes reach raw input after the hooks, so one a second newer than the last
  the hook saw puts the hook back (logged "fade: Windows had dropped the keyboard hook: put back"). `lowered.json` in the data
  folder holds the volumes to put back while lowered; the next start puts them back if Sonus was stopped in the middle
  (Windows remembers an app's volume).
- Themes: `Ui/Themes.cs` (Sonus = default, Graphite, Midnight, Paper; ten accents; Windows 11 light/dark),
  `Ui/ThemeManager.cs` (puts one on; the "Windows" switch on the theme page follows Windows' mode
  `SystemUsesLightTheme`, like its own flyouts, and its accent from `Explorer\Accent\AccentPalette`: light2 on dark,
  dark1 on light; live via `SystemEvents.UserPreferenceChanged`), `Ui/Palette.cs` (brushes for the drawn slider and
  meter). Settings > General > Theme opens the theme page. **Theme brushes are only taken by reference**:
  `DynamicResource` in Theme.xaml, `SetResourceReference` / `.Themed(...)` in code, never `(Brush)FindResource`: WPF
  freezes what Application resources hold (all of Theme.xaml's brushes were frozen before the first window,
  2026-12-14), so a theme change replaces the brushes, and a brush taken by value keeps the old colour. Templates hold
  no colours: fades animate the opacity of a layer painted with a theme brush.
- `Ui/SettingsPage.cs`: the settings and their pages (`View`: Apps, Fade, Exclude, Theme; a chevron row opens one,
  Back returns; the flyout opens on the settings themselves). Switches for on/off, checkboxes (style `Check`) where
  several apps are picked.
- `Ui/Flyout.cs` (popup, placement, 30 fps meter timer only while visible), `Ui/MixerPage.cs`,
  `Ui/ChannelRow.cs` (one row), `Ui/VolumeSlider.cs`, `Ui/LevelMeter.cs`, `Ui/TrayMenu.cs`, `TrayController.cs`.
- `Autostart.cs`: Start with Windows (HKCU Run). On by default: `App` turns it on once, at the first start of an
  installed copy (`AppSettings.AutostartInitialized`), never from a dev build (`bin\Debug`, `bin\Release`); after that
  it is the user's choice.
- `README.md` pictures in `docs\`: `Sonus.exe --render-docs docs` renders them all from made-up data (`--demo`: a
  "Headphones" device and common apps, default settings; app icons from their running copies), twice the size on a
  transparent background. Re-render after UI changes; never a picture of this PC's devices or apps.
- `tools/Install-Sonus.ps1`: publish to `dist\` (portable: data in `dist\data`: settings.json, icon cache, log.txt),
  stopping a running copy first.
- `tools/Make-AppIcon.ps1`: draws `Assets/Sonus.ico` (green tile, dark speaker glyph).
- `tools/Make-Release.ps1 -Version x.y.z`: `release\Sonus-Setup-x.y.z.exe`, the only file of a GitHub release (no
  zip: the installer lets one pick the folder), built apart from `dist\` (its data folder is personal); not portable
  (data in `%APPDATA%\Sonus`). Stops if a file holds the Windows user name or the build folder: without `PathMap` and `EnableSourceLink=false` in
  the csproj, the dll and pdb carry the build folder (2026-12-14). Needs Inno Setup 7 (winget
  `JRSoftware.InnoSetup.7`; found per user in `%LOCALAPPDATA%\Programs` or in Program Files).
- `installer/Sonus.iss` (Inno Setup 7): installs per user in `%LOCALAPPDATA%\Programs\Sonus`, no admin. Fresh: the
  folder page installs; an update skips it (Ready page). If no `Microsoft.WindowsDesktop.App\10.*` is in the x64 .NET
  folder (registered `InstallLocation`, HKLM 32-bit view), Install offers "Install .NET for me": downloads
  `aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe`, runs it only if Authenticode-signed by Microsoft (an
  unknown aka.ms link lands on a Bing page), `/install /passive /norestart` (asInvoker: it asks UAC itself), then
  checks again. Closes a running Sonus through `Local\Sonus.Exit` (App.xaml.cs), taskkill after 5 s; points an
  existing Start with Windows value at the installed copy; uninstall removes that value if it points there. Paths are
  relative, and Setup is byte-identical built from two folders (no build path inside). Inno 7 quirks: a `[Code]` line
  starting with `[` is read as a section; dark mode ignores `WizardImageFile` without `...DynamicDark`; task dialogs
  are its own `TTaskDialogForm` with `TNewButton` children; a command-link note is split at `#10` (`#13#10` adds a
  blank line). `tools/Test-Installer.ps1`: silent install, update with a stand-in Sonus, uninstall, with InstallerTest
  names (own AppId, mutex, event, Run value), so a test never touches a real Sonus.

## Facts measured during development
- Some USB headsets report form factor 1 = speakers, and Windows' sound settings then show them with a speaker icon
  (mmres.dll -3030), so speakers get a plain sound icon (`MixerPage.DeviceGlyph`), not a speaker box.
- **Session peak meters read before the app's own volume** (test 2026-12-14: same peak at 100 % and 25 %), so the app meter
  is peak x app volume (`AudioMixer.SessionMeterIsPreVolume`). App meters are before the master volume.
- **In a Discord call the device meter is ~0.2 x Spotify's own meter** (2026-12-15, Spotify's volume 1.0 throughout):
  Windows' call ducking (default: other sounds 80 % quieter; `UserDuckingPreference` not set). Not verified outside a
  call, and the master volume was not changed to test it (the headset reports hardware volume + mute). The peaks
  of the device and the app meters aren't read at the same moment of the sound: device / app varies 0.10-0.45 without
  a voice. `AudioMixer.MeterGain` learns the ratio (low running quantile, only while
  no recorder's process plays) and session meters are scaled by it.
- **Recorders show up as sessions of the output device**: WASAPI loopback capture (Medal's MedalEncoder replay buffer,
  Discord's echo cancellation) is listed like a playing app, and its meter copies the whole mix. Windows gives them no mark
  (same id format, state, channels). `AudioMixer.SampleMeters` recognises them: their meter equals the device meter
  (121/129 samples) at moments when another app plays with its own level; real apps never do (0/129). Such sessions
  (`Session.MirrorsMix`) don't count in the app meter (their process is measured instead, see below); volume and mute still apply to all of the app's sessions. When
  only one app plays and its meter equals the device's (master and app at 100 %), nothing can be told apart, so the check
  waits; it runs once a second while the flyout is hidden too, so it is settled before the mixer opens.
  At full scale the device meter reads 1.0 and a recorder's 0.985, so such samples are skipped (they unmarked Discord
  and Medal during loud voices).
- **Discord's voices share its recording session** (2026-12-15, in a call: one session per process, and its meter
  equals the device meter). So for every active recorder session `AudioMixer` runs an `Audio/ProcessMeter` while the
  flyout is open: Windows process loopback capture (build 20348+, `VAD\Process_Loopback`, the API OBS's Application
  Audio Capture uses) of that process tree, measured for its peak only. In a call it showed quiet voices (0.03-0.18)
  under Spotify at 0.7 and loud ones up to 0.97; Medal's process reads 0. Taken to be after the app's Windows-mixer
  volume (OBS forum reports, not tested), so not scaled again. The capture itself
  shows up as a session of the device under Sonus's pid: `RefreshSessions` skips Sonus's own pid.
  Not checked: whether Windows shows the microphone privacy icon for it.
  An earlier estimate (device level no app explains) missed voices under loud music and was replaced.
- Placement (`Flyout.Place`): next to the main taskbar (`Shell_TrayWnd`) on its screen, against the taskbar's own
  rectangle (an auto-hidden taskbar is not in the work area), any edge. Page heights follow the screen: the app list
  and the whole Settings page scroll (thin dark scrollbar from the theme).
- From EarTrumpet (studied 2026-12-15): a new session of a muted app starts muted; group volume/mute = first session,
  set on all (same as here); peaks are raw there (here x volume, see above). Session enumerator failures (Windows Audio
  restarted) make `RefreshDevice` get the device again. Their open issues: focus stealing (Sonus only activates on a
  click), missing sessions after invalidation, scroll-wheel on the tray icon needs raw input since Windows 10 1903.
- Fade (`--duck-test` on a silent player, 2026-12-15): -12 dB reached after ~165 ms, back after ~520 ms, a
  press halfway up turns around smoothly, volume back to exactly 1.0000, `lowered.json` deleted. Session volume reads
  back exactly what was set (the "changed elsewhere meanwhile" check has 0.02 slack anyway). The first 20 presses of
  a run are logged ("fade: <key> down / up after x s"). Excluded (same test): stays at 1.0000 while the
  gain is 0.25; taken in while held it drops to 0.25 at once, excluded again it is back at 1.0000 at once.
- **A start with Windows lost the Fade key for a whole day** (2026-12-15: no press logged after the autostart,
  none failed to hook): Windows had most likely dropped the hook (it does that silently to a hook that keeps a
  keystroke waiting, here probably the first keystroke's compiling while Windows was starting). Raw input can't
  replace the hook: **a key another program holds with RegisterHotKey reaches raw input only as its key-up** (test
  2026-12-15: F23 held as a hotkey, down 0 / up 1), but that key-up is enough to notice a dropped hook (`--key-test`).
- **GetAsyncKeyState reports a key as up while it is held when another program has it as a hotkey** (2026-12-14: a
  check with it let the sound back up 0.7 s into every press), so only the hook's key-up counts; a missed key-up ends
  at the next press of the key, or after 5 minutes (`Ducker.MaxHoldSeconds`).
- CPU: ~0 % with the flyout hidden (1 s timer: tray icon, session list, one meter sample), ~4 % of one core while open
  with music playing, plus ~0.5 % for two process meters (Discord, Medal).
  The flyout shadow is a separate cached layer: on the card itself it doubled the cost.

## Conventions
- The mouse wheel only changes a slider while its left button is held on it, or with Ctrl (2) / Shift (1 step); Shift
  while dragging = fine (quarter speed). Popups are app-styled windows, never MessageBox (except a crash).
- UI text is English.
- Test without sound: read what already plays (`--dump`, `--sessions`), and change volumes only on a session the test
  owns (a silent player), never someone's apps.
- Nothing personal in git: no machine, device or user details in code, comments, commit messages or this file.
  Notes about one PC go in `CLAUDE.local.md` (ignored by git).

## Developer aids (`Sonus.exe ...`, nothing is saved)
`--render-flyout <png> [mixer|settings] [--sample] [--hide key,key] [--show-hidden] [--sample-apps N]` (N extra rows to
see a long list) `[--scroll-end] [--settings-page apps|fade|exclude|theme] [--fade-key vk] [--exclude key,key]
[--theme id] [--accent #hex] [--windows-theme light|dark] [--switch-theme id]` (builds it in one theme, then switches
while open) `[--demo] [--scale n] [--transparent]`, `--render-docs <dir>` (the README pictures), `--render-traymenu <png>`,
`--render-icons <dir> [--theme id] [--accent #hex] [--windows-theme light|dark]`, `--dump <file> [seconds]` (devices with form factor and icon, apps, volumes, peaks, recording sessions),
`--sessions <file> [seconds]` (every session's ids, state, peak, how often it equals the device meter, then a timeline of
every sample: device, MeterGain, each session's peak, volume and its process's own peak; read-only; replay it offline to
tune; `--dump` and `--sessions` run the process meters as the open flyout does), `--meter-test <key> <file>` (changes
that app's volume for 3 s: only on a session the test owns), `--duck-test <key> <file>` (Fade on that app only,
key simulated, volume timeline, then the same with the app excluded: only on a session the test owns), `--key-test <file>`
(Fade's key watch losing its hook: F23, held as a hotkey by the test so nothing else gets it, pressed before and after
the hook is dropped), `--open` (start with the flyout open).

## Running
`tools\Install-Sonus.ps1` publishes and updates `dist\` (it stops the running copy); start `dist\Sonus.exe` (it turns on
Start with Windows at its first start).

Notes for this machine, if present: @CLAUDE.local.md
