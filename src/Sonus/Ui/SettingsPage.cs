using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Sonus.Audio;
using Sonus.Input;

namespace Sonus.Ui;

/// Settings tab: which output device to show, then General with its own pages (apps in the mixer, push to talk and
/// its excluded apps, theme), start with Windows and links out.
public sealed class SettingsPage : StackPanel
{
    readonly AudioMixer _mixer;
    readonly SettingsStore _settings;
    readonly Action<string?> _pickDevice;

    public SettingsPage(AudioMixer mixer, SettingsStore settings, Action<string?> pickDevice)
    {
        _mixer = mixer;
        _settings = settings;
        _pickDevice = pickDevice;
        Margin = new Thickness(4, 0, 6, 4);
    }

    /// The settings themselves, or one of their pages (a row with a chevron opens it, Back returns).
    public enum View { Main, Apps, Push, Exclude, Theme }

    View _view;

    /// Rebuilds the page from the current devices, apps and settings.
    public void Rebuild()
    {
        _capture?.Dispose();
        _capture = null;
        Children.Clear();
        switch (_view)
        {
            case View.Apps: BuildApps(); break;
            case View.Push: BuildPush(); break;
            case View.Exclude: BuildExclude(); break;
            case View.Theme: BuildTheme(); break;
            default: BuildMain(); break;
        }
    }

    /// Opens a page (or the settings themselves) at its top.
    public void Show(View view)
    {
        _view = view;
        Rebuild();
        (Parent as ScrollViewer)?.ScrollToTop();
    }

    /// Back to the settings themselves next time the page is built (the flyout opens).
    public void LeaveSubpage() => _view = View.Main;

    void BuildMain()
    {
        var s = _settings.Current;

        // ---- output device
        Section("OUTPUT DEVICE", first: true);
        Hint("Sonus follows the Windows default output unless you pick a device here.");
        // One row per device (any number of them, any name length), the picked one with a check mark
        var devices = _mixer.ListDevices();
        string? defaultName = devices.FirstOrDefault(d => d.IsDefault)?.Name;
        Children.Add(DeviceRow("", "Windows default", defaultName is null ? null : $"Now {defaultName}", null,
            s.DeviceId is null, () => _pickDevice(null)));
        foreach (var d in devices)
        {
            string id = d.Id;
            Children.Add(DeviceRow(MixerPage.DeviceGlyph(d.FormFactor), d.Name, null, d.FullName, s.DeviceId == id, () => _pickDevice(id)));
        }
        if (s.DeviceId is not null && devices.All(d => d.Id != s.DeviceId))
            Hint("The picked device isn't connected, so the Windows default shows for now.");

        // ---- general
        Section("GENERAL");
        Children.Add(LinkRow(Glyph(""), "Apps in the mixer", () => Show(View.Apps), AppsNote(s), inside: true));
        Children.Add(LinkRow(Glyph(""), "Push to talk", () => Show(View.Push), PushNote(s), inside: true));
        Children.Add(LinkRow(Glyph(""), "Theme", () => Show(View.Theme), ThemeNote(s), inside: true));
        bool dev = Autostart.IsDevelopmentBuild;
        Children.Add(SwitchRow(Glyph("\uE7E8"), "Start with Windows", dev ? "Install first (tools\\Install-Sonus.ps1)" : null,
            Autostart.IsEnabled, on =>
            {
                try { Autostart.Set(on); }
                catch (Exception ex) { Log.Write($"autostart: {ex.Message}"); }
                Dispatcher.BeginInvoke(Rebuild);
            }, enabled: !dev));
        Children.Add(LinkRow(Glyph("\uE7F5"), "Windows sound settings", () => Open("ms-settings:sound")));
        Children.Add(LinkRow(Glyph("\uE8B7"), "Open the data folder", () => Open(AppPaths.DataRoot)));
    }

    static string AppsNote(AppSettings s) => s.HiddenApps.Count == 0 ? "All shown" : $"{s.HiddenApps.Count} hidden";

    static string PushNote(AppSettings s) =>
        !s.DuckEnabled ? "Off" : s.DuckKey > 0 ? $"On · {KeyWatch.KeyName(s.DuckKey)}" : "On · no key chosen yet";

    static string ExcludeNote(AppSettings s) =>
        s.DuckExclude.Count == 0 ? "None: every app fades" : string.Join(", ", s.DuckExclude.Select(a => a.Name).Order(AudioMixer.NameOrder));

    /// Apps page: a switch per app, off = hidden from the mixer.
    void BuildApps()
    {
        var s = _settings.Current;
        BackRow(View.Main);
        Section("APPS IN THE MIXER");
        Hint("Turn an app off to hide it. Its sound is not changed. \"Hidden\" in the mixer shows them again for a moment.");
        var apps = KnownApps(s.HiddenApps);
        if (apps.Count == 0) Hint("No apps yet: they show up once they play sound.");
        foreach (var (key, name, app) in apps)
            Children.Add(SwitchRow(AppIcon(key, app), name, app is null ? "Not running" : null, !s.IsHidden(key),
                on => _settings.Update(x => x.WithHidden(key, name, !on))));
    }

    /// Push to talk page: on/off, the key, how far apps go down, and the apps it leaves alone.
    void BuildPush()
    {
        var s = _settings.Current;
        BackRow(View.Main);
        Section("PUSH TO TALK");
        Hint("While the key is held, apps fade down, and back up when you let go. Sonus only listens: the key still works in other apps.");
        Children.Add(SwitchRow(Glyph(""), "Lower the sound while the key is held", null, s.DuckEnabled,
            on => _settings.Update(x => x with { DuckEnabled = on })));
        var keyButton = new Button
        {
            Style = (Style)FindResource("Btn"), Content = KeyLabel(s.DuckKey), Padding = new Thickness(12, 4, 12, 4),
            MinWidth = 64, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0), Focusable = false,
        };
        keyButton.Click += (_, _) => CaptureKey(keyButton);
        var keyRow = RowShell(Glyph(""), "Key", null, keyButton);
        keyRow.MouseLeftButtonUp += (_, e) => { if (!(e.OriginalSource is DependencyObject o && IsInside(o, keyButton))) CaptureKey(keyButton); };
        var level = new TextBlock
        {
            Text = $"{s.DuckLevel} %", Width = 38, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            FontSize = 12,
        }.Themed(TextBlock.ForegroundProperty, "Muted");
        var slider = new VolumeSlider { Width = 116, Value = s.DuckLevel, VerticalAlignment = VerticalAlignment.Center, ToolTip = null };
        slider.ValueChanged += v =>
        {
            level.Text = $"{v} %";
            // Saved as it moves, without rebuilding the page under the mouse (Quiet)
            Quiet = true;
            try { _settings.Update(x => x with { DuckLevel = v }); }
            finally { Quiet = false; }
        };
        var levelRight = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 6, 0) };
        levelRight.Children.Add(slider);
        levelRight.Children.Add(level);
        var levelRow = RowShell(Glyph(""), "Lower apps to", "Of each app's own volume", levelRight);
        levelRow.Cursor = null;
        var excludeRow = LinkRow(Glyph(""), "Exclude apps", () => Show(View.Exclude), ExcludeNote(s), inside: true);
        foreach (var row in new[] { keyRow, levelRow, excludeRow })
        {
            row.IsEnabled = s.DuckEnabled;
            row.Opacity = s.DuckEnabled ? 1 : 0.45;
            Children.Add(row);
        }
    }

    /// Exclude page: a checkbox per app; checked = push to talk leaves it at its volume.
    void BuildExclude()
    {
        var s = _settings.Current;
        BackRow(View.Push);
        Section("EXCLUDE FROM PUSH TO TALK");
        Hint("Checked apps keep their volume while the key is held. The others fade down.");
        var apps = KnownApps(s.DuckExclude);
        if (apps.Count == 0) Hint("No apps yet: they show up once they play sound.");
        foreach (var (key, name, app) in apps)
            Children.Add(CheckRow(AppIcon(key, app), name, app is null ? "Not running" : null, s.IsDuckExcluded(key),
                on => _settings.Update(x => x with { DuckExclude = AppRef.Toggle(x.DuckExclude, key, name, on) })));
    }

    /// The apps playing now and the ones a list remembers (not running), system sounds last, then by name.
    List<(string Key, string Name, AppGroup? App)> KnownApps(List<AppRef> remembered)
    {
        var present = _mixer.Apps.ToDictionary(a => a.Key);
        return present.Keys.Union(remembered.Select(a => a.Key))
            .Select(k => (Key: k, Name: present.GetValueOrDefault(k)?.Name ?? remembered.First(a => a.Key == k).Name, App: present.GetValueOrDefault(k)))
            .OrderBy(r => r.App?.App.IsSystem == true || r.Key == AppInfo.SystemKey)
            .ThenBy(r => r.Name, AudioMixer.NameOrder)
            .ToList();
    }

    static FrameworkElement AppIcon(string key, AppGroup? app) =>
        app?.App.IsSystem == true || key == AppInfo.SystemKey
            ? AppIcons.Image(null, 22, "\uE7F5")
            : AppIcons.Image(AppIcons.For(key, app?.App.ExePath), 22);

    void BackRow(View to)
    {
        var back = RowShell(Glyph(""), "Back", null, new FrameworkElement(), minHeight: 34);
        back.MouseLeftButtonUp += (_, _) => Show(to);
        Children.Add(back);
    }

    static string KeyLabel(int vk) => vk > 0 ? KeyWatch.KeyName(vk) : "Choose";

    static string ThemeNote(AppSettings s)
    {
        if (s.ThemeWindows) return "Windows";
        var name = Themes.ById(s.ThemeId).Name;
        if (!Themes.TryHex(s.ThemeAccent, out var accent)) return name;
        var known = Themes.Accents.FirstOrDefault(a => a.Color == accent).Name;
        return $"{name} · {known ?? Themes.ToHex(accent)}";
    }

    /// Theme page: the themes as small previews, then the accent colours. All change the UI at once.
    void BuildTheme()
    {
        var s = _settings.Current;
        BackRow(View.Main);
        Section("THEME");
        Children.Add(SwitchRow(Glyph("\uE770"), "Windows", "Windows' look, light/dark mode and accent",
            s.ThemeWindows, on => _settings.Update(x => x with { ThemeWindows = on })));
        var body = new StackPanel();
        if (s.ThemeWindows)
        {
            Hint("Windows decides the colors now: its light or dark mode and its accent color. Turn off Windows to pick your own.");
            body.IsEnabled = false;
            body.Opacity = 0.45;
        }
        body.Children.Add(Label("COLORS", first: false));
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(3, 0, 3, 0) };
        foreach (var (id, theme) in Themes.All)
        {
            string themeId = id;
            grid.Children.Add(ThemeTile(theme, s.ThemeId == id, () => _settings.Update(x => x with { ThemeId = themeId, ThemeAccent = null })));
        }
        body.Children.Add(grid);

        body.Children.Add(Label("ACCENT", first: false));
        var own = Themes.OwnAccent(s.ThemeId);
        Themes.TryHex(s.ThemeAccent, out var picked);
        bool ownPicked = s.ThemeAccent is null || picked == own;
        var swatches = new WrapPanel { Margin = new Thickness(4, 0, 0, 4) };
        swatches.Children.Add(Swatch(own, $"{Themes.ById(s.ThemeId).Name}'s own", ownPicked, () => _settings.Update(x => x with { ThemeAccent = null })));
        foreach (var (name, color) in Themes.Accents)
        {
            if (color == own) continue;
            string hex = Themes.ToHex(color);
            swatches.Children.Add(Swatch(color, name, !ownPicked && picked == color, () => _settings.Update(x => x with { ThemeAccent = hex })));
        }
        body.Children.Add(swatches);
        Children.Add(body);
    }

    TextBlock Label(string text, bool first) =>
        new() { Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(6, first ? 4 : 18, 0, 6) };

    /// A theme as a small card in its own colours: name, and a slider with its accent.
    FrameworkElement ThemeTile(ThemeColors t, bool selected, Action pick)
    {
        Brush B(Color c) => new SolidColorBrush(c);
        var name = new TextBlock { Text = t.Name, Foreground = B(t.Text), FontSize = 12.5, FontWeight = FontWeights.SemiBold };
        var check = new TextBlock
        {
            Text = "\uE73E", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, Foreground = B(t.Accent),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Visibility = selected ? Visibility.Visible : Visibility.Collapsed,
        };
        var top = new Grid { Children = { name, check } };
        // A mixer row in miniature: track, accent fill, thumb
        var slider = new Grid { Height = 12, Margin = new Thickness(0, 8, 0, 0) };
        slider.Children.Add(new Border { Height = 4, CornerRadius = new CornerRadius(2), Background = B(t.SliderTrack), VerticalAlignment = VerticalAlignment.Center });
        slider.Children.Add(new Border
        {
            Height = 4, CornerRadius = new CornerRadius(2), Background = B(t.Accent), VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left, Width = 70,
        });
        slider.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 12, Height = 12, Fill = B(t.ThumbFill), Stroke = B(t.Accent), StrokeThickness = 2,
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(64, 0, 0, 0),
        });
        var tile = new Border
        {
            Background = B(t.Panel), CornerRadius = new CornerRadius(10), Padding = new Thickness(11, 9, 11, 10), Margin = new Thickness(3),
            BorderThickness = new Thickness(selected ? 2 : 1), Cursor = System.Windows.Input.Cursors.Hand,
            Child = new StackPanel { Children = { top, slider } }, ToolTip = t.Name,
        };
        if (selected) tile.SetResourceReference(Border.BorderBrushProperty, "Accent");
        else tile.BorderBrush = B(t.Line);
        tile.MouseLeftButtonUp += (_, _) => { if (!selected) pick(); };
        return tile;
    }

    /// One accent: a dot, ringed when it is the one in use.
    FrameworkElement Swatch(Color c, string name, bool selected, Action pick)
    {
        var ring = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), BorderThickness = new Thickness(2), Margin = new Thickness(0, 0, 3, 3),
            Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = name,
            Child = new System.Windows.Shapes.Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(c) },
        };
        if (selected) ring.SetResourceReference(Border.BorderBrushProperty, "Text");
        else
        {
            ring.MouseEnter += (_, _) => ring.SetResourceReference(Border.BorderBrushProperty, "HoverLine");
            ring.MouseLeave += (_, _) => ring.BorderBrush = Brushes.Transparent;
        }
        ring.MouseLeftButtonUp += (_, _) => { if (!selected) pick(); };
        return ring;
    }

    /// A setting changes without the page being rebuilt (Flyout skips the rebuild): the slider being dragged stays.
    public bool Quiet { get; private set; }

    KeyWatch? _capture;

    /// Click: the next key pressed anywhere becomes the push-to-talk key. Click again or Esc: keep the old one.
    void CaptureKey(Button button)
    {
        string current = KeyLabel(_settings.Current.DuckKey);
        if (_capture is not null)
        {
            _capture.Dispose();
            _capture = null;
            button.Content = current;
            return;
        }
        button.Content = "Press a key";
        void Next(int vk)
        {
            _capture = null;
            if (!button.IsVisible || vk == KeyWatch.VkEscape) { button.Content = current; return; }
            if (KeyWatch.IsTypingKey(vk))
            {
                // Held while typing it would lower the sound all the time: F13-F24 are free on most keyboards
                button.Content = "Not a typing key";
                _capture = KeyWatch.Capture(Dispatcher, Next);
                return;
            }
            _settings.Update(x => x with { DuckKey = vk });
            button.Content = KeyWatch.KeyName(vk);
        }
        _capture = KeyWatch.Capture(Dispatcher, Next);
    }

    static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"open {target}: {ex.Message}"); }
    }

    void Section(string text, bool first = false) =>
        Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("SectionLabel"), Margin = new Thickness(6, first ? 4 : 18, 0, 4) });

    void Hint(string text) =>
        Children.Add(new TextBlock
        {
            Text = text, Style = (Style)FindResource("MutedText"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(6, 0, 6, 6),
        });

    FrameworkElement DeviceRow(string glyph, string name, string? note, string? tooltip, bool selected, Action pick)
    {
        var check = new TextBlock
        {
            Text = "\uE73E", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            Visibility = selected ? Visibility.Visible : Visibility.Hidden,
        }.Themed(TextBlock.ForegroundProperty, "Accent");
        var icon = Glyph(glyph);
        if (selected) icon.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        var row = RowShell(icon, name, note, check, minHeight: 34);
        row.ToolTip = tooltip;
        row.MouseLeftButtonUp += (_, _) => { if (!selected) pick(); };
        return row;
    }

    FrameworkElement Glyph(string glyph) => new TextBlock
    {
        Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 15, Width = 22, TextAlignment = TextAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    }.Themed(TextBlock.ForegroundProperty, "Muted");

    /// Icon, name (+ muted note), switch on the right. Clicking anywhere on the row flips the switch.
    FrameworkElement SwitchRow(FrameworkElement icon, string name, string? note, bool on, Action<bool> changed, bool enabled = true)
    {
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        return ToggleRow(RowShell(icon, name, note, sw), sw, changed, enabled);
    }

    /// Checkbox, icon, name (+ muted note): for lists where several are picked. Clicking the row ticks the box.
    FrameworkElement CheckRow(FrameworkElement icon, string name, string? note, bool on, Action<bool> changed)
    {
        var box = new CheckBox { Style = (Style)FindResource("Check"), IsChecked = on, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Children = { box, icon } };
        icon.VerticalAlignment = VerticalAlignment.Center;
        return ToggleRow(RowShell(left, name, note, new FrameworkElement(), minHeight: 38), box, changed, enabled: true);
    }

    Border ToggleRow(Border row, CheckBox box, Action<bool> changed, bool enabled)
    {
        box.Click += (_, _) => changed(box.IsChecked == true);
        row.IsEnabled = enabled;
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (!enabled || e.OriginalSource is DependencyObject o && IsInside(o, box)) return;
            box.IsChecked = !(box.IsChecked == true);
            changed(box.IsChecked == true);
        };
        return row;
    }

    /// A row that opens something: outside Sonus (arrow out), or a page inside Settings (chevron).
    FrameworkElement LinkRow(FrameworkElement icon, string name, Action click, string? note = null, bool inside = false)
    {
        var arrow = new TextBlock
        {
            Text = inside ? "\uE76C" : "\uE8A7", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var row = RowShell(icon, name, note, arrow);
        row.MouseLeftButtonUp += (_, _) => click();
        return row;
    }

    Border RowShell(FrameworkElement icon, string name, string? note, FrameworkElement right, double minHeight = 40)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (note is not null) text.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("MutedText"), FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(right, Dock.Right);
        dock.Children.Add(right);
        DockPanel.SetDock(icon, Dock.Left);
        icon.VerticalAlignment = VerticalAlignment.Center;
        dock.Children.Add(icon);
        dock.Children.Add(text);
        var row = new Border
        {
            Child = dock, Padding = new Thickness(8, 6, 6, 6), CornerRadius = new CornerRadius(9), Background = Brushes.Transparent,
            Cursor = System.Windows.Input.Cursors.Hand, MinHeight = minHeight,
        };
        row.MouseEnter += (_, _) => row.SetResourceReference(Border.BackgroundProperty, "HoverBg");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        return row;
    }

    static bool IsInside(DependencyObject o, DependencyObject container)
    {
        for (var p = o; p is not null; p = p is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(p) : LogicalTreeHelper.GetParent(p))
            if (ReferenceEquals(p, container)) return true;
        return false;
    }
}
