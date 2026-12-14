using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Sonus.Ui;

/// Right-click menu of the tray icon, in the app's own style: device and volume,
/// open the mixer or Settings, Windows sound settings, start with Windows, exit. Closes when it loses focus.
public sealed class TrayMenu : Window
{
    const double MenuWidth = 256;
    readonly TrayController _tray;
    readonly StackPanel _rows = new();
    bool _closing;

    public TrayMenu(TrayController tray)
    {
        _tray = tray;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        FontFamily = (FontFamily)FindResource("UiFont");
        FontSize = 13;
        SetResourceReference(ForegroundProperty, "Text");
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);

        Content = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(6), Margin = new Thickness(12), Width = MenuWidth,
            Effect = new DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.5 },
            Child = _rows,
        }.Themed(Border.BorderBrushProperty, "Line").Themed(Border.BackgroundProperty, "Panel");
        Deactivated += (_, _) => SafeClose();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) SafeClose(); };
        Closing += (_, _) => _closing = true;
        Refresh();
    }

    // Closing deactivates the window, which would call Close() again mid-close
    void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    /// Shows the menu next to the mouse (tray menus open up and to the left), kept inside the work area.
    public void ShowAtCursor()
    {
        var cursor = System.Windows.Forms.Cursor.Position;
        var area = System.Windows.Forms.Screen.FromPoint(cursor).WorkingArea;
        Left = -10000; Top = -10000;
        Show();
        UpdateLayout();
        var dpi = VisualTreeHelper.GetDpi(this);
        double w = ActualWidth * dpi.DpiScaleX, h = ActualHeight * dpi.DpiScaleY;
        double x = Math.Clamp(cursor.X - w + 12 * dpi.DpiScaleX, area.Left, area.Right - w);
        double y = Math.Clamp(cursor.Y - h + 12 * dpi.DpiScaleY, area.Top, area.Bottom - h);
        Left = x / dpi.DpiScaleX;
        Top = y / dpi.DpiScaleY;
        Activate();
    }

    public void Refresh()
    {
        _rows.Children.Clear();

        // ---- header: device and volume
        var d = _tray.Mixer.Device;
        var header = new StackPanel { Margin = new Thickness(10, 8, 10, 8) };
        header.Children.Add(new TextBlock { Text = d?.Name ?? "No output device", FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (d is not null)
        {
            bool muted = d.Muted;
            int volume = (int)Math.Round(d.Volume * 100);
            header.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0),
                Children =
                {
                    new TextBlock
                    {
                        Text = muted ? "" : TrayIconRenderer.VolumeGlyph(volume), FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14,
                        VerticalAlignment = VerticalAlignment.Center,
                    }.Themed(TextBlock.ForegroundProperty, muted ? "Warn" : "Accent"),
                    new TextBlock { Text = muted ? "Muted" : $"{volume} %", Style = (Style)FindResource("MutedText"), Margin = new Thickness(8, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center },
                },
            });
        }
        _rows.Children.Add(header);
        Separator();

        Row("", "Open mixer", () => _tray.ShowFlyout(), bold: true);
        Row("", "Settings", () => _tray.ShowFlyout(settingsTab: true));
        if (d is not null)
            Row(d.Muted ? "" : "", d.Muted ? "Unmute" : "Mute", () => { d.SetMuted(!d.Muted); _tray.UpdateIcon(); });
        Row("", "Windows sound settings", () => _tray.OpenSoundSettings());
        Separator();

        var sw = new CheckBox
        {
            Style = (Style)FindResource("Switch"), IsChecked = Autostart.IsEnabled, IsHitTestVisible = false,
            IsEnabled = !Autostart.IsDevelopmentBuild, VerticalAlignment = VerticalAlignment.Center,
        };
        Row("", Autostart.IsDevelopmentBuild ? "Start with Windows (install first)" : "Start with Windows",
            () => { if (!Autostart.IsDevelopmentBuild) _tray.ToggleAutostart(); }, right: sw, keepOpen: true,
            enabled: !Autostart.IsDevelopmentBuild);
        Separator();

        Row("", "Exit", () => _tray.Exit());
    }

    void Separator() =>
        _rows.Children.Add(new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) }.Themed(Border.BackgroundProperty, "Line"));

    void Row(string glyph, string text, Action click, bool bold = false, FrameworkElement? right = null, bool keepOpen = false, bool enabled = true)
    {
        var dock = new DockPanel { Width = MenuWidth - 36, LastChildFill = true };
        if (right is not null) { DockPanel.SetDock(right, Dock.Right); dock.Children.Add(right); }
        dock.Children.Add(new TextBlock
        {
            Text = glyph, FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14, Width = 26,
            VerticalAlignment = VerticalAlignment.Center,
        }.Themed(TextBlock.ForegroundProperty, "Muted"));
        dock.Children.Add(new TextBlock
        {
            Text = text, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var b = new Button { Style = (Style)FindResource("MenuRow"), Content = dock, IsEnabled = enabled };
        b.Click += (_, _) =>
        {
            if (!keepOpen) SafeClose();
            click();
            if (keepOpen) Refresh();
        };
        _rows.Children.Add(b);
    }
}
