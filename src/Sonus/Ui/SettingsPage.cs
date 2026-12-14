using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Sonus.Audio;

namespace Sonus.Ui;

/// Settings tab: which output device to show, which apps show in the mixer, start with Windows.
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

    /// Rebuilds the page from the current devices, apps and settings.
    public void Rebuild()
    {
        Children.Clear();
        var s = _settings.Current;

        // ---- output device
        Section("OUTPUT DEVICE", first: true);
        Hint("Sonus follows the Windows default output unless you pick a device here.");
        // One row per device (any number of them, any name length), the picked one with a check mark
        var devices = _mixer.ListDevices();
        string? defaultName = devices.FirstOrDefault(d => d.IsDefault)?.Name;
        Children.Add(DeviceRow("\uE895", "Windows default", defaultName is null ? null : $"Now {defaultName}", null,
            s.DeviceId is null, () => _pickDevice(null)));
        foreach (var d in devices)
        {
            string id = d.Id;
            Children.Add(DeviceRow(MixerPage.DeviceGlyph(d.FormFactor), d.Name, null, d.FullName, s.DeviceId == id, () => _pickDevice(id)));
        }
        if (s.DeviceId is not null && devices.All(d => d.Id != s.DeviceId))
            Hint("The picked device isn't connected, so the Windows default shows for now.");

        // ---- apps
        Section("APPS IN THE MIXER");
        Hint("Turn an app off to hide it. Its sound is not changed. \"Hidden\" in the mixer shows them again for a moment.");
        var present = _mixer.Apps.ToDictionary(a => a.Key);
        var keys = present.Keys.Union(s.HiddenApps.Select(h => h.Key)).ToList();
        if (keys.Count == 0) Hint("No apps yet: they show up once they play sound.");
        var rows = keys
            .Select(k => (Key: k, App: present.GetValueOrDefault(k), Name: present.GetValueOrDefault(k)?.Name ?? s.HiddenApps.First(h => h.Key == k).Name))
            .OrderBy(r => r.App?.App.IsSystem == true)
            .ThenBy(r => r.Name, AudioMixer.NameOrder);
        var list = new StackPanel();
        foreach (var r in rows)
        {
            bool hidden = s.IsHidden(r.Key);
            var icon = r.App?.App.IsSystem == true || r.Key == AppInfo.SystemKey
                ? AppIcons.Image(null, 22, "")
                : AppIcons.Image(AppIcons.For(r.Key, r.App?.App.ExePath), 22);
            string? note = r.App is null ? "Not running" : null;
            string key = r.Key, name = r.Name;
            list.Children.Add(SwitchRow(icon, name, note, !hidden, on => _settings.Update(x => x.WithHidden(key, name, !on))));
        }
        Children.Add(list);         // the whole page scrolls (Flyout)

        // ---- general
        Section("GENERAL");
        bool dev = Autostart.IsDevelopmentBuild;
        Children.Add(SwitchRow(Glyph(""), "Start with Windows", dev ? "Install first (tools\\Install-Sonus.ps1)" : null,
            Autostart.IsEnabled, on =>
            {
                try { Autostart.Set(on); }
                catch (Exception ex) { Log.Write($"autostart: {ex.Message}"); }
                Dispatcher.BeginInvoke(Rebuild);
            }, enabled: !dev));
        Children.Add(LinkRow(Glyph(""), "Windows sound settings", () => Open("ms-settings:sound")));
        Children.Add(LinkRow(Glyph(""), "Open the data folder", () => Open(AppPaths.DataRoot)));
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
            Text = "\uE73E", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13, Foreground = (Brush)FindResource("Accent"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            Visibility = selected ? Visibility.Visible : Visibility.Hidden,
        };
        var icon = Glyph(glyph);
        if (selected) ((TextBlock)icon).Foreground = (Brush)FindResource("Accent");
        var row = RowShell(icon, name, note, check, minHeight: 34);
        row.ToolTip = tooltip;
        row.MouseLeftButtonUp += (_, _) => { if (!selected) pick(); };
        return row;
    }

    FrameworkElement Glyph(string glyph) => new TextBlock
    {
        Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 15, Width = 22, TextAlignment = TextAlignment.Center,
        Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center,
    };

    /// Icon, name (+ muted note), switch on the right. Clicking anywhere on the row flips the switch.
    FrameworkElement SwitchRow(FrameworkElement icon, string name, string? note, bool on, Action<bool> changed, bool enabled = true)
    {
        var sw = new CheckBox { Style = (Style)FindResource("Switch"), IsChecked = on, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Center };
        sw.Click += (_, _) => changed(sw.IsChecked == true);
        var row = RowShell(icon, name, note, sw);
        row.IsEnabled = enabled;
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (!enabled || e.OriginalSource is DependencyObject o && IsInside(o, sw)) return;
            sw.IsChecked = !(sw.IsChecked == true);
            changed(sw.IsChecked == true);
        };
        return row;
    }

    FrameworkElement LinkRow(FrameworkElement icon, string name, Action click)
    {
        var arrow = new TextBlock
        {
            Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 12, Foreground = (Brush)FindResource("Muted"),
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
        };
        var row = RowShell(icon, name, null, arrow);
        row.MouseLeftButtonUp += (_, _) => click();
        return row;
    }

    Border RowShell(FrameworkElement icon, string name, string? note, FrameworkElement right, double minHeight = 40)
    {
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        if (note is not null) text.Children.Add(new TextBlock { Text = note, Style = (Style)FindResource("MutedText"), FontSize = 11.5 });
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
        row.MouseEnter += (_, _) => row.Background = (Brush)FindResource("HoverBg");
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
