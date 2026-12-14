using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Sonus.Ui;

/// Puts a theme on the screen: replaces the brushes Theme.xaml names, which everything takes by reference, so every
/// window follows at once, and redraws what draws itself (Palette). With "Windows" on in Settings, the theme
/// is Windows 11's own light or dark flyout with its accent, and follows Windows when that changes.
public static class ThemeManager
{
    public static ThemeColors Current { get; private set; } = Themes.Sonus;

    /// After a new theme is on the brushes (redraw drawn controls, the tray icon).
    public static event Action? Changed;

    static AppSettings? _settings;
    static bool _listening;

    /// The theme the settings ask for.
    public static ThemeColors Resolve(AppSettings s)
    {
        if (s.ThemeWindows) return WindowsTheme.Read();
        var t = Themes.ById(s.ThemeId);
        return Themes.TryHex(s.ThemeAccent, out var accent) ? t.WithAccent(accent) : t;
    }

    /// From the settings (at start and after every change): puts the theme on when it differs from the current one.
    public static void Apply(AppSettings s)
    {
        _settings = s;
        var t = Resolve(s);
        if (t != Current) Apply(t);
        // Windows mode follows Windows: light/dark and the accent raise UserPreferenceChanged (WM_SETTINGCHANGE)
        if (s.ThemeWindows && !_listening)
        {
            SystemEvents.UserPreferenceChanged += OnWindowsChanged;
            _listening = true;
        }
        else if (!s.ThemeWindows && _listening)
        {
            SystemEvents.UserPreferenceChanged -= OnWindowsChanged;
            _listening = false;
        }
    }

    /// Windows mode: read Windows' mode and accent again (also when the flyout opens, in case a change was missed).
    public static void FollowWindows()
    {
        if (_settings is { ThemeWindows: true } s)
        {
            var t = Resolve(s);
            if (t != Current) Apply(t);
        }
    }

    static void OnWindowsChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
            Application.Current?.Dispatcher.BeginInvoke(FollowWindows);
    }

    public static void Apply(ThemeColors t)
    {
        Current = t;
        // A new brush per name: WPF freezes what Application resources hold (Theme.xaml's brushes were all frozen
        // before the first window, checked 2026-12-14), so they can't be recoloured. Everything takes them by
        // reference (DynamicResource in Theme.xaml, SetResourceReference / Themed in code) and follows.
        var res = Application.Current.Resources;
        foreach (var (key, color) in t.Entries()) res[key] = new SolidColorBrush(color);
        Palette.Refresh();
        Changed?.Invoke();
    }
}

/// Windows' light or dark mode for its own UI (taskbar, flyouts: "Choose your Windows mode") and its accent shades.
public static class WindowsTheme
{
    const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";

    /// The taskbar and Windows' flyouts are light (SystemUsesLightTheme; the volume flyout follows it, not the apps' mode).
    public static bool IsLight
    {
        get
        {
            try { return Registry.CurrentUser.OpenSubKey(Personalize)?.GetValue("SystemUsesLightTheme") is int v && v == 1; }
            catch { return false; }
        }
    }

    /// AccentPalette: eight RGBA shades, light 3..1, the accent, dark 1..3 (Windows' default blue: #0078D4 at 3).
    public static (Color Light2, Color Dark1) Accent()
    {
        try
        {
            if (Registry.CurrentUser.OpenSubKey(AccentKey)?.GetValue("AccentPalette") is byte[] p && p.Length >= 32)
                return (Color.FromRgb(p[4], p[5], p[6]), Color.FromRgb(p[16], p[17], p[18]));
        }
        catch { }
        return (Themes.Hex("#4CC2FF"), Themes.Hex("#0067C0"));     // Windows' default blue
    }

    public static ThemeColors Read()
    {
        var (light2, dark1) = Accent();
        return Themes.Windows(IsLight, light2, dark1);
    }
}
