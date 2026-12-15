<p align="center">
  <img src="docs/app-icon-256.png" width="88" alt="">
</p>

<h1 align="center">Sonus</h1>

<p align="center">
  A volume mixer that lives in the Windows tray.<br>
  Every app on its own slider, with a live level, one click away.
</p>

<p align="center">
  <img src="docs/mixer.png" width="412" alt="The Sonus mixer: the output device on top, then one row per app with volume, mute and a live level">
</p>

## The mixer

Click the speaker in the tray and the mixer opens right above it. Your output device sits on top, and every app that
plays sound gets its own slider, mute button and live level meter. You see at a glance which app is making the noise,
and turn it down without digging through Windows' settings.

- Drag a slider, or hold Ctrl and scroll (Shift for single steps). The list scrolls freely without changing anything.
- Hold Shift while dragging for fine control.
- Right-click the tray icon for mute, settings and Exit.

## Fade

Hold a key and every app fades smoothly down. Let go and the sound comes back. Made for push to talk and dictation:
your voice gets a quiet room, without a hard cut and without touching your sliders.

- Pick any key. Sonus only listens, so the key keeps working in your push-to-talk or dictation app.
- Choose how far apps fade, from a little quieter to near silence.
- Exclude the apps you still want to hear, like your voice chat.

<p align="center">
  <img src="docs/fade.png" width="380" alt="Fade settings: on or off, the key, how far apps fade, and the apps to exclude">
  <img src="docs/exclude.png" width="380" alt="Exclude apps: a checkbox for each app">
</p>

## Apps in the mixer

Some apps you never touch. Hide them and the mixer shows only what matters. Their sound plays on as before, and
"Hidden" in the mixer brings them back for a moment.

<p align="center">
  <img src="docs/apps.png" width="380" alt="Apps in the mixer: a switch for each app">
</p>

## Themes

Four themes and ten accent colours, or a Windows look that follows your light or dark mode and accent colour, the way
Windows' own flyouts do. A change shows at once.

<p align="center">
  <img src="docs/themes.png" width="380" alt="The theme page: a Windows switch, four themes and ten accent colours">
</p>
<p align="center">
  <img src="docs/mixer-midnight.png" width="250" alt="The mixer in the Midnight theme">
  <img src="docs/mixer-paper.png" width="250" alt="The mixer in the Paper theme">
  <img src="docs/mixer-windows-light.png" width="250" alt="The mixer in the Windows look, light mode">
</p>

## Settings

Follow the Windows default output or keep Sonus on one device, and find everything else in one place. Sonus starts
with Windows, so the mixer is always there when you need it.

<p align="center">
  <img src="docs/settings.png" width="380" alt="Settings: output device, then apps in the mixer, Fade, theme and start with Windows">
</p>

## Install

1. Download `Sonus-Setup-x.y.z.exe` from [Releases](../../releases) and run it.
2. Click **Install**. Sonus goes in `%LOCALAPPDATA%\Programs\Sonus`, just for you, so Windows doesn't ask for
   administrator rights. Browse picks another folder.
3. Sonus runs on Microsoft's free **.NET 10 Desktop Runtime**. If it isn't on your PC, Setup offers to download and
   install it for you (about 60 MB; Windows asks for permission, since .NET is shared by the whole PC).

Sonus isn't code-signed yet, so Windows may say it protected your PC: click **More info**, then **Run anyway**.

When Setup is done, Sonus starts and its speaker appears in the tray. If Windows tucks it away behind the ^ arrow,
turn it on under Settings > Personalization > Taskbar > Other system tray icons. Sonus starts with Windows from then
on. Turn that off in the tray menu or in Settings.

To update, run the new version's Setup: it closes Sonus, updates it and keeps your settings. To uninstall, go to
Settings > Apps > Installed apps > Sonus. Your settings stay in `%APPDATA%\Sonus`; delete that folder to remove them
too.

Rather not install? `Sonus-x.y.z.zip` holds the same files: unzip the `Sonus` folder where it should stay and run
`Sonus.exe`, after installing the
[.NET 10 Desktop Runtime](https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe) if you don't have it.

## Build from source

With the .NET 10 SDK:

```
dotnet build Sonus.slnx
```

`tools\Install-Sonus.ps1` publishes a portable copy to `dist\`, and `tools\Make-Release.ps1 -Version x.y.z` builds the
installer and the zip for a release (the installer needs [Inno Setup 7](https://jrsoftware.org/isinfo.php)). Made for
Windows 11.
