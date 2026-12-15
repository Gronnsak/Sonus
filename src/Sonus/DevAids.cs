using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sonus.Audio;

namespace Sonus;

/// Developer aids, run instead of the tray app. None of them saves settings.
///   --render-icons <dir>                          tray icon states as PNGs
///   --render-flyout <png> [mixer|settings] [--sample] [--hide key,key] [--show-hidden] [--sample-apps N] [--scroll-end]
///                   [--settings-page apps|fade|exclude|theme] [--fade-key vk] [--exclude key,key]
///                   [--theme id] [--accent #hex] [--windows-theme light|dark]   (also for --render-icons)
///                   [--switch-theme id] [--demo] [--scale n] [--transparent]
///                                                 the flyout with live data (--demo: made-up device and apps, default
///                                                 settings), drawn off-screen
///   --render-docs <dir>                           the README pictures (--demo, twice the size, transparent)
///   --render-traymenu <png>                       the right-click menu
///   --dump <file> [seconds]                       devices, apps, volumes and peak levels as text
///   --meter-test <key> <file>                     is an app's peak meter before or after its volume?
///                                                 (sets the app to 100 % and 25 % for a moment, then restores)
///   --duck-test <key> <file>                      Fade on one app only, with the key simulated: its volume
///                                                 over time (down, up, down again halfway up, then excluded:
///                                                 stays, taken in and out while held), then restored
///   --key-test <file>                             Fade's key watch when Windows drops its hook: F23, held as a
///                                                 hotkey by the test (nothing else gets it), pressed with the hook,
///                                                 right after it is dropped, and after it is put back
public static class DevAids
{
    public static bool Run(Application app, string[] args)
    {
        string? Arg(string name, int offset = 1)
        {
            int i = Array.IndexOf(args, name);
            return i >= 0 && i + offset < args.Length ? args[i + offset] : null;
        }

        if (Arg("--render-icons") is { } iconDir) { ApplyPreviewTheme(PreviewSettings(args), args); TrayIconRenderer.RenderPreviews(iconDir); return true; }
        if (Arg("--render-flyout") is { } flyoutPng) { RenderFlyout(app, flyoutPng, Arg("--render-flyout", 2) ?? "mixer", args); return true; }
        if (Arg("--render-traymenu") is { } menuPng) { RenderMenu(menuPng); return true; }
        if (Arg("--render-docs") is { } docsDir) { RenderDocs(app, docsDir); return true; }
        if (Arg("--dump") is { } dumpFile) { Dump(dumpFile, double.TryParse(Arg("--dump", 2), out double s) ? s : 3); return true; }
        if (Arg("--sessions") is { } sessionsFile) { Sessions(sessionsFile, double.TryParse(Arg("--sessions", 2), out double ss) ? ss : 4); return true; }
        if (Arg("--meter-test") is { } key && Arg("--meter-test", 2) is { } testFile) { MeterTest(key, testFile); return true; }
        if (Arg("--duck-test") is { } duckKey && Arg("--duck-test", 2) is { } duckFile) { DuckTest(duckKey, duckFile); return true; }
        if (Arg("--key-test") is { } keyFile) { KeyTest(keyFile); return true; }
        return false;
    }

    /// --theme id, --accent #hex (PreviewSettings), or --windows-theme light|dark: Windows' look in that mode with
    /// Windows' accent, whatever Windows is set to.
    static void ApplyPreviewTheme(AppSettings s, string[] args)
    {
        if (Arg(args, "--windows-theme") is { } mode)
        {
            // --demo: Windows' default blue, not this PC's accent
            var (light2, dark1) = args.Contains("--demo") ? (Ui.Themes.Hex("#4CC2FF"), Ui.Themes.Hex("#0067C0")) : Ui.WindowsTheme.Accent();
            Ui.ThemeManager.Apply(Ui.Themes.Windows(mode == "light", light2, dark1));
        }
        else Ui.ThemeManager.Apply(s);
        TrayIconRenderer.Style = TrayStyle.For(Ui.ThemeManager.Current);
    }

    static string? Arg(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    static AppSettings PreviewSettings(string[] args)
    {
        bool demo = args.Contains("--demo");
        var s = demo ? new AppSettings() : AppSettings.Load();
        string Name(string key) => demo ? AudioMixer.DemoApps.FirstOrDefault(a => a.Key == key).Name ?? key : key;
        if (Arg(args, "--theme") is { } theme) s = s with { ThemeId = theme, ThemeAccent = null, ThemeWindows = false };
        if (Arg(args, "--accent") is { } accent) s = s with { ThemeAccent = accent };
        if (Arg(args, "--windows-theme") is not null) s = s with { ThemeWindows = true };
        if (int.TryParse(Arg(args, "--fade-key"), out int vk)) s = s with { DuckEnabled = true, DuckKey = vk };
        if (Arg(args, "--exclude") is { } exclude)
            foreach (var key in exclude.Split(',', StringSplitOptions.RemoveEmptyEntries))
                s = s with { DuckExclude = AppRef.Toggle(s.DuckExclude, key, Name(key), true) };
        int i = Array.IndexOf(args, "--hide");
        if (i >= 0 && i + 1 < args.Length)
            foreach (var key in args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                s = s.WithHidden(key, Name(key), true);
        return s;
    }

    static void RenderFlyout(Application app, string png, string page, string[] args)
    {
        var settings = new SettingsStore(PreviewSettings(args));
        ApplyPreviewTheme(settings.Current, args);
        using var mixer = new AudioMixer { PreferredDeviceId = settings.Current.DeviceId };
        Autostart.Demo = args.Contains("--demo");
        if (Autostart.Demo) mixer.UseDemo();
        if (int.TryParse(Arg(args, "--sample-apps"), out int extra)) mixer.AddPreviewApps(extra);
        var f = new Ui.Flyout(mixer, settings) { IsPreview = true, ShowActivated = false };
        f.ShowFlyout(settingsTab: page == "settings");
        if (args.Contains("--show-hidden")) f.PreviewShowHidden();
        Pump(f.Dispatcher, 300);
        if (args.Contains("--sample")) f.PreviewMeters();
        // --switch-theme id: built in one theme, then switched while open (does everything follow?)
        if (Arg(args, "--switch-theme") is { } next) { Pump(f.Dispatcher, 300); Ui.ThemeManager.Apply(Ui.Themes.ById(next)); }
        if (Arg(args, "--settings-page") is { } settingsPage) f.PreviewSettingsPage(settingsPage);
        if (args.Contains("--scroll-end")) f.PreviewScrollEnd();
        Pump(f.Dispatcher, 300);
        Save((FrameworkElement)f.Content, png, 28, double.TryParse(Arg(args, "--scale"), out double scale) ? scale : 1,
            args.Contains("--transparent"));
        f.Close();
        Autostart.Demo = false;
    }

    /// The README pictures (docs\): made-up device and apps (--demo), so nothing of this PC shows.
    static void RenderDocs(Application app, string dir)
    {
        (string File, string Page, string[] Args)[] shots =
        [
            ("mixer.png", "mixer", []),
            ("settings.png", "settings", ["--fade-key", "124"]),
            ("apps.png", "settings", ["--settings-page", "apps", "--hide", "steam"]),
            ("fade.png", "settings", ["--settings-page", "fade", "--fade-key", "124", "--exclude", "discord"]),
            ("exclude.png", "settings", ["--settings-page", "exclude", "--fade-key", "124", "--exclude", "discord"]),
            ("themes.png", "settings", ["--settings-page", "theme"]),
            ("mixer-midnight.png", "mixer", ["--theme", "midnight"]),
            ("mixer-paper.png", "mixer", ["--theme", "paper"]),
            ("mixer-windows-light.png", "mixer", ["--windows-theme", "light"]),
        ];
        foreach (var (file, page, extra) in shots)
            RenderFlyout(app, Path.Combine(dir, file), page, ["--demo", "--sample", "--scale", "2", "--transparent", .. extra]);
    }

    static void RenderMenu(string png)
    {
        var settings = new SettingsStore(AppSettings.Load());
        using var mixer = new AudioMixer { PreferredDeviceId = settings.Current.DeviceId };
        using var tray = new TrayController(mixer, settings);
        mixer.RefreshDevice();
        var m = new Ui.TrayMenu(tray) { Left = -10000, Top = -10000, ShowActivated = false };
        m.Show();
        Pump(m.Dispatcher, 200);
        Save((FrameworkElement)m.Content, png, 24);
        m.Close();
    }

    static void Pump(Dispatcher d, int ms)
    {
        var until = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < until) d.Invoke(() => Thread.Sleep(10), DispatcherPriority.Background);
        d.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    static void Save(FrameworkElement root, string png, int margin, double scale = 1, bool transparent = false)
    {
        int w = (int)root.ActualWidth + margin, h = (int)root.ActualHeight + margin;
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        if (!transparent)
        {
            var bg = new DrawingVisual();
            using (var dc = bg.RenderOpen()) dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1B, 0x19)), null, new Rect(0, 0, w, h));
            bmp.Render(bg);
        }
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(png))!);
        using var fs = File.Create(png);
        enc.Save(fs);
    }

    static void Dump(string file, double seconds)
    {
        var sb = new StringBuilder();
        var settings = AppSettings.Load();
        using var mixer = new AudioMixer { PreferredDeviceId = settings.DeviceId };
        sb.AppendLine("Output devices:");
        foreach (var d in mixer.ListDevices()) sb.AppendLine($"  {(d.IsDefault ? "*" : " ")} {d.Name}  |  {d.FullName}  |  form factor {d.FormFactor}, icon {d.IconPath}");
        var dev = mixer.Device;
        sb.AppendLine(dev is null ? "Showing: none" : $"Showing: {dev.Name} ({dev.FullName})  volume {dev.Volume * 100:0} %  muted {dev.Muted}");
        sb.AppendLine($"Apps ({mixer.Apps.Count}):");
        foreach (var a in mixer.Apps)
            sb.AppendLine($"  {a.Key,-22} \"{a.Name}\"  sessions={a.Sessions.Count} active={a.IsActive} volume={a.Volume * 100:0} muted={a.Muted} hidden={settings.IsHidden(a.Key)}  {a.App.ExePath}");

        var maxApp = mixer.Apps.ToDictionary(a => a.Key, _ => 0f);
        var maxLate = mixer.Apps.ToDictionary(a => a.Key, _ => 0f);      // after the first second (mirror check settled)
        var settled = DateTime.UtcNow.AddSeconds(1);
        var maxRaw = mixer.Apps.ToDictionary(a => a.Key, _ => 0f);
        float maxDev = 0;
        var until = DateTime.UtcNow.AddSeconds(seconds);
        mixer.MeterProcesses = true;        // as while the mixer is open
        var nextRefresh = DateTime.UtcNow.AddSeconds(1);
        while (DateTime.UtcNow < until)
        {
            if (DateTime.UtcNow > nextRefresh) { mixer.RefreshSessions(); nextRefresh = DateTime.UtcNow.AddSeconds(1); }
            mixer.SampleMeters(0.02);
            maxDev = Math.Max(maxDev, dev?.Peak ?? 0);
            foreach (var a in mixer.Apps)
            {
                // Apps can appear during the run (sessions are re-read every second)
                maxApp[a.Key] = Math.Max(maxApp.GetValueOrDefault(a.Key), a.Peak);
                maxLate[a.Key] = Math.Max(maxLate.GetValueOrDefault(a.Key), DateTime.UtcNow > settled ? a.Peak : 0);
                maxRaw[a.Key] = Math.Max(maxRaw.GetValueOrDefault(a.Key), a.RawPeak);
            }
            Thread.Sleep(20);
        }
        sb.AppendLine($"Max peak over {seconds:0.#} s:  device {maxDev:0.0000}");
        foreach (var a in mixer.Apps)
            sb.AppendLine($"  {a.Key,-22} shown {maxApp.GetValueOrDefault(a.Key):0.0000} (after 1 s: {maxLate.GetValueOrDefault(a.Key):0.0000})  raw {maxRaw.GetValueOrDefault(a.Key):0.0000}  sessions recording the mix: {a.Sessions.Count(s => s.MirrorsMix)}/{a.Sessions.Count}");

        // The process meters on their own (the process is idle otherwise)
        var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
        Thread.Sleep(3000);
        cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu;
        sb.AppendLine($"Process meters ({mixer.ProcessMeters.Count()} running): {cpu.TotalMilliseconds / 30:0.00} % of one core for the whole otherwise idle process");

        // What the hidden tray timer does every second
        var watch = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 100; i++) { mixer.RefreshDevice(); mixer.RefreshSessions(); mixer.SampleMeters(); }
        sb.AppendLine($"Hidden tick (device + sessions + one meter sample): {watch.Elapsed.TotalMilliseconds / 100:0.00} ms");

        mixer.RefreshSessions();     // a second read must find the same sessions (RCW bookkeeping)
        sb.AppendLine($"Second read: {mixer.Apps.Count} apps: {string.Join(", ", mixer.Apps.Select(a => a.Key))}");
        File.WriteAllText(file, sb.ToString());
    }

    /// Read-only: every session's details, its loudest peak over a few seconds, and how often its peak equals the
    /// device's (a session that captures the mix tracks the device meter).
    static void Sessions(string file, double seconds)
    {
        var sb = new StringBuilder();
        using var mixer = new AudioMixer { PreferredDeviceId = AppSettings.Load().DeviceId };
        var dev = mixer.Device;
        var list = mixer.AllSessions.ToList();
        var max = list.ToDictionary(s => s, _ => 0f);
        var same = list.ToDictionary(s => s, _ => 0);
        var sounding = list.ToDictionary(s => s, _ => 0);
        var alone = list.ToDictionary(s => s, _ => 0);     // sounding while no other non-mirror session sounds
        int samples = 0, loud = 0;
        var timeline = new List<string>();
        float devMax = 0;
        var until = DateTime.UtcNow.AddSeconds(seconds);
        mixer.MeterProcesses = true;        // as while the mixer is open
        var nextRefresh = DateTime.UtcNow.AddSeconds(1);
        while (DateTime.UtcNow < until)
        {
            if (DateTime.UtcNow > nextRefresh) { mixer.RefreshSessions(); nextRefresh = DateTime.UtcNow.AddSeconds(1); }
            mixer.SampleMeters(0.02);
            float d = dev?.Peak ?? 0;
            devMax = Math.Max(devMax, d);
            samples++;
            if (d > 0.01) loud++;
            foreach (var s in list)
            {
                float p = s.LastPeak;
                max[s] = Math.Max(max[s], p);
                if (d > 0.01 && Math.Abs(p - d) < 0.002) same[s]++;
                if (p > 0.01)
                {
                    sounding[s]++;
                    if (!list.Any(o => o != s && !o.MirrorsMix && o.LastPeak > 0.01)) alone[s]++;
                }
            }
            if (samples % 1 == 0)
                timeline.Add($"dev {d:0.000} gain {mixer.MeterGain:0.00} | " + string.Join("  ", list.Where(s => s.LastPeak > 0.001).Select(s => $"{s.App.Key}/{s.Pid}{(s.MirrorsMix ? $"(rec, own {s.ProcessPeak:0.000})" : "")} {s.LastPeak:0.000} v{s.Volume:0.000}")));
            Thread.Sleep(20);
        }
        sb.AppendLine($"Device {dev?.Name}: max peak {devMax:0.0000}, {samples} samples, {loud} with sound; {dev?.DescribeVolume()}");
        foreach (var s in list.OrderBy(s => s.App.Key))
            sb.AppendLine($"  {s.Describe()}\n      max peak {max[s]:0.0000}, equal to the device in {same[s]}/{loud} samples, sound in {sounding[s]}, of those alone {alone[s]}\n");
        // Timeline: one line per 0.2 s, device and every sounding session (who plays when)
        sb.AppendLine("Process meters: " + string.Join(", ", mixer.ProcessMeters.Select(m => $"pid {m.Pid} started={m.Started} {m.Error}")));
        sb.AppendLine("Timeline (every 5th sample, 0.1 s):");
        foreach (var line in timeline) sb.AppendLine("  " + line);
        File.WriteAllText(file, sb.ToString());
    }

    /// Only on a session the test owns (a silent player): it changes that app's volume for two seconds.
    static void DuckTest(string key, string file)
    {
        var sb = new StringBuilder();
        using var mixer = new AudioMixer { PreferredDeviceId = AppSettings.Load().DeviceId };
        var app = mixer.Apps.FirstOrDefault(a => a.Key == key);
        if (app is null) { File.WriteAllText(file, $"No app '{key}' on {mixer.Device?.Name}. Apps: {string.Join(", ", mixer.Apps.Select(a => a.Key))}"); return; }
        mixer.DuckOnly = key;
        var s0 = app.Sessions[0];
        float before = s0.Volume;
        var ducker = new Ducker(mixer);
        ducker.Configure(enabled: false, key: 0, 0.25f);                    // no hook: the key is simulated
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var d = Dispatcher.CurrentDispatcher;
        var sample = new DispatcherTimer(TimeSpan.FromMilliseconds(1), DispatcherPriority.Send, (_, _) =>
            sb.AppendLine($"{clock.Elapsed.TotalMilliseconds,7:0} ms  windows {s0.Volume:0.0000}  user {app.Volume:0.0000}  gain {mixer.DuckGain:0.0000}  file {File.Exists(AppPaths.Lowered)}"), d);
        void RunFor(double ms, string what)
        {
            sb.AppendLine($"--- {what} at {clock.Elapsed.TotalMilliseconds:0} ms");
            var frame = new DispatcherFrame();
            var stop = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Send, (_, _) => frame.Continue = false, d);
            stop.Start();
            Dispatcher.PushFrame(frame);
            stop.Stop();
        }
        sb.AppendLine($"{app.Name} before: {before:0.0000}, level 25 %, down {Ducker.DownSeconds * 1000:0} ms, up {Ducker.UpSeconds * 1000:0} ms");
        try
        {
            sample.Start();
            ducker.SetHeld(true); RunFor(500, "key down");
            ducker.SetHeld(false); RunFor(200, "key up");
            ducker.SetHeld(true); RunFor(300, "key down again halfway up");
            ducker.SetHeld(false); RunFor(700, "key up");
            // Exclude apps: an excluded app stays; taken in or out while lowered, it follows at once
            mixer.SetDuckExcluded([key]);
            ducker.SetHeld(true); RunFor(400, "key down, app excluded");
            mixer.SetDuckExcluded([]); RunFor(200, "exclusion removed while held");
            mixer.SetDuckExcluded([key]); RunFor(200, "excluded again while held");
            ducker.SetHeld(false); RunFor(600, "key up");
            mixer.SetDuckExcluded([]);
            sample.Stop();
        }
        finally { ducker.Dispose(); }
        sb.AppendLine($"after: {s0.Volume:0.0000} (before {before:0.0000}), lowered.json left: {File.Exists(AppPaths.Lowered)}");
        File.WriteAllText(file, sb.ToString());
    }

    /// Fade's key watch when Windows drops its hook, with the key held as a hotkey by another thread (as a dictation
    /// program holds its key). F23: the test holds it as a hotkey first, so no program gets the presses it sends;
    /// nothing is sent if F23 is taken. Raw input only sees the key-up of such a key, which is enough to notice.
    static void KeyTest(string file)
    {
        const int F23 = 0x86;
        var sb = new StringBuilder();
        var d = Dispatcher.CurrentDispatcher;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var held = new ManualResetEventSlim();
        bool hotkey = false;
        uint holderThread = 0;
        var holder = new Thread(() =>
        {
            holderThread = KeyTestNative.GetCurrentThreadId();
            hotkey = KeyTestNative.RegisterHotKey(IntPtr.Zero, 1, 0x4000, F23);          // MOD_NOREPEAT
            held.Set();
            if (!hotkey) return;
            while (KeyTestNative.GetMessage(out _, IntPtr.Zero, 0, 0) > 0) { }
            KeyTestNative.UnregisterHotKey(IntPtr.Zero, 1);
        }) { IsBackground = true };
        holder.Start();
        held.Wait(2000);
        if (!hotkey) { File.WriteAllText(file, "F23 is another program's hotkey: nothing sent"); return; }

        void Wait(double ms)
        {
            var frame = new DispatcherFrame();
            var stop = new DispatcherTimer(TimeSpan.FromMilliseconds(ms), DispatcherPriority.Send, (_, _) => frame.Continue = false, d);
            stop.Start();
            Dispatcher.PushFrame(frame);
            stop.Stop();
        }
        var watch = new Input.KeyWatch(F23, d);
        watch.KeyChanged += down => sb.AppendLine($"{clock.ElapsedMilliseconds,6} ms  {(down ? "down" : "up")}");
        void Press(string what)
        {
            sb.AppendLine($"--- {what} at {clock.ElapsedMilliseconds} ms, hook put back {watch.Rehooks} times so far");
            KeyTestNative.Press(F23);
            Wait(300);
        }
        try
        {
            Wait(1500);
            Press("press 1, with the hook: down, up");
            Wait(1500);                                      // more than a second after the last key the hook saw
            watch.DropHook();
            Wait(100);
            Press("press 2, hook dropped: nothing (the hotkey takes the key-down from raw input; its key-up puts the hook back)");
            Press("press 3: down, up");
            sb.AppendLine($"hook put back {watch.Rehooks} times");
        }
        finally
        {
            watch.Dispose();
            KeyTestNative.PostThreadMessage(holderThread, 0x12, IntPtr.Zero, IntPtr.Zero);  // WM_QUIT
            holder.Join(1000);
        }
        File.WriteAllText(file, sb.ToString());
    }

    static void MeterTest(string key, string file)
    {
        var sb = new StringBuilder();
        using var mixer = new AudioMixer { PreferredDeviceId = AppSettings.Load().DeviceId };
        var app = mixer.Apps.FirstOrDefault(a => a.Key == key);
        if (app is null) { File.WriteAllText(file, $"No app '{key}' on {mixer.Device?.Name}. Apps: {string.Join(", ", mixer.Apps.Select(a => a.Key))}"); return; }
        float original = app.Volume;
        float Sample(float volume)
        {
            app.SetVolume(volume);
            Thread.Sleep(300);
            float max = 0;
            var until = DateTime.UtcNow.AddSeconds(1.5);
            while (DateTime.UtcNow < until) { max = Math.Max(max, app.RawPeak); Thread.Sleep(15); }
            return max;
        }
        try
        {
            float full = Sample(1f), quarter = Sample(0.25f);
            sb.AppendLine($"{app.Name}: raw session peak at 100 % = {full:0.00000}, at 25 % = {quarter:0.00000}, ratio {(full > 0 ? quarter / full : 0):0.000}");
            sb.AppendLine("ratio ~1.0 = meter is before the app volume (scale it); ~0.25 = after (use as is)");
        }
        finally { app.SetVolume(original); }
        sb.AppendLine($"restored to {original * 100:0} %");
        File.WriteAllText(file, sb.ToString());
    }
}

/// For --key-test: a hotkey and key presses sent as if typed.
static class KeyTestNative
{
    [StructLayout(LayoutKind.Sequential)]
    public struct Msg { public IntPtr hwnd; public uint message; public IntPtr wParam, lParam; public uint time; public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public IntPtr Extra; }

    [StructLayout(LayoutKind.Explicit, Size = 40)]
    struct Input { [FieldOffset(0)] public uint Type; [FieldOffset(8)] public KeyInput Key; }

    /// Down and up.
    public static void Press(int vk)
    {
        var keys = new Input[2];
        keys[0].Type = keys[1].Type = 1;                     // INPUT_KEYBOARD
        keys[0].Key.Vk = keys[1].Key.Vk = (ushort)vk;
        keys[1].Key.Flags = 2;                               // KEYEVENTF_KEYUP
        SendInput(2, keys, Marshal.SizeOf<Input>());
    }

    [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    [DllImport("user32.dll")] public static extern int GetMessage(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] public static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("kernel32.dll")] public static extern uint GetCurrentThreadId();
}
