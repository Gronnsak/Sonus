using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Sonus.Audio;

namespace Sonus.Ui;

/// The popup that opens from the tray icon, above the taskbar at the bottom-right corner. Two tabs: Mixer and
/// Settings. It is created once and hidden when it loses focus (Esc too). While it shows, meters update every
/// frame (~30 per second), volumes 4 times a second and the app list once a second; hidden, it does nothing.
public sealed class Flyout : Window
{
    const double CardWidth = 384;
    const int FrameMs = 33;

    readonly AudioMixer _mixer;
    readonly SettingsStore _settings;
    readonly Border _card;
    readonly Grid _root;
    readonly TranslateTransform _slide = new();
    readonly ContentControl _page = new() { Focusable = false };
    readonly RadioButton _tabMixer, _tabSettings;
    readonly MixerPage _mixerPage;
    readonly SettingsPage _settingsPage;
    readonly ScrollViewer _settingsScroll;
    readonly DispatcherTimer _timer;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _lastTick;
    long _frame;
    double _anchorBottom = double.NaN;

    /// Volume or mute changed here, or the tick read new values (the tray icon follows).
    public event Action? LevelsChanged;

    public Flyout(AudioMixer mixer, SettingsStore settings)
    {
        _mixer = mixer;
        _settings = settings;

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
        Title = "Sonus";

        _mixerPage = new MixerPage(mixer, settings);
        _mixerPage.Changed += () => LevelsChanged?.Invoke();
        _settingsPage = new SettingsPage(mixer, settings, PickDevice);
        // Many devices or apps: the settings page scrolls as a whole (height set in Place)
        _settingsScroll = new ScrollViewer
        {
            Content = _settingsPage, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = 760,
        };

        _tabMixer = Tab("Mixer");
        _tabSettings = Tab("Settings");
        _tabMixer.Checked += (_, _) => ShowPage(_mixerPage);
        _tabSettings.Checked += (_, _) => { _settingsPage.Rebuild(); ShowPage(_settingsScroll); };

        var tile = new Border
        {
            Width = 22, Height = 22, CornerRadius = new CornerRadius(6),
            Child = new TextBlock
            {
                Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            }.Themed(TextBlock.ForegroundProperty, "OnAccent"),
        }.Themed(Border.BackgroundProperty, "Accent");
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0),
            Children = { tile, new TextBlock { Text = "Sonus", FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, 0, 0, 1), VerticalAlignment = VerticalAlignment.Center } },
        };
        var tabs = new Border
        {
            Style = (Style)FindResource("PillGroup"),
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _tabMixer, _tabSettings } },
        };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 12), LastChildFill = false };
        DockPanel.SetDock(tabs, Dock.Right);
        header.Children.Add(tabs);
        header.Children.Add(title);

        _card = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 10, 10, 10), Width = CardWidth,
            Child = new DockPanel { Children = { header, _page } },
        }.Themed(Border.BorderBrushProperty, "Line").Themed(Border.BackgroundProperty, "Panel");
        DockPanel.SetDock(header, Dock.Top);
        // The shadow is its own cached layer behind the card: with the effect on the card itself, every meter frame
        // would blur the whole card again
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(14),
            Effect = new DropShadowEffect { BlurRadius = 20, ShadowDepth = 3, Opacity = 0.5 },
            CacheMode = new BitmapCache(),
        }.Themed(Border.BackgroundProperty, "Panel");
        _root = new Grid { Margin = new Thickness(14), RenderTransform = _slide, Children = { shadow, _card } };
        Content = _root;

        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(FrameMs) };
        _timer.Tick += (_, _) => Tick();

        _settings.Changed += () =>
        {
            if (_tabSettings.IsChecked == true && IsVisible && !_settingsPage.Quiet) Dispatcher.BeginInvoke(_settingsPage.Rebuild);
        };
        _mixer.AppsChanged += () =>
        {
            if (_tabSettings.IsChecked == true && IsVisible) Dispatcher.BeginInvoke(_settingsPage.Rebuild);
        };

        // Drawn controls (sliders, meters) take the new theme's brushes on their next render
        ThemeManager.Changed += () => Redraw(_root);

        Deactivated += (_, _) => { if (!IsPreview) HideFlyout(); };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) HideFlyout(); };
        // Keep the bottom edge on the taskbar while the list grows or shrinks
        SizeChanged += (_, _) => { if (!double.IsNaN(_anchorBottom)) Top = _anchorBottom - ActualHeight; };
        _tabMixer.IsChecked = true;
    }

    /// Render previews: never hides, no timer.
    public bool IsPreview { get; init; }

    /// When the flyout last hid (a click on the tray icon that took focus away must not reopen it at once).
    public DateTime LastHidden { get; private set; }

    RadioButton Tab(string text) =>
        new() { Style = (Style)FindResource("Pill"), Content = text, GroupName = "tab", FontSize = 12.5, MinWidth = 72 };

    void ShowPage(FrameworkElement page) => _page.Content = page;

    void PickDevice(string? id)
    {
        _settings.Update(s => s with { DeviceId = id });
        _mixer.PreferredDeviceId = id;
        LevelsChanged?.Invoke();
    }

    static void Redraw(DependencyObject o)
    {
        if (o is UIElement e) e.InvalidateVisual();
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) Redraw(VisualTreeHelper.GetChild(o, i));
    }

    public void ShowFlyout(bool settingsTab = false)
    {
        ThemeManager.FollowWindows();
        _settingsPage.LeaveSubpage();
        _mixer.RefreshDevice();
        _mixer.RefreshSessions();
        _mixerPage.ResetShowHidden();
        (settingsTab ? _tabSettings : _tabMixer).IsChecked = true;
        if (settingsTab) _settingsPage.Rebuild();
        _mixerPage.SyncAll();

        if (!IsVisible)
        {
            _anchorBottom = double.NaN;
            Left = -10000;
            Top = -10000;
            Show();
        }
        UpdateLayout();
        if (IsPreview) return;          // stays off-screen
        Place();
        Activate();
        _page.Focus();

        if (!IsPreview)
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(190)) { EasingFunction = ease });
            _root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
            _lastTick = _clock.Elapsed.TotalSeconds;
            _mixer.MeterProcesses = true;
            _timer.Start();
        }
    }

    public void HideFlyout()
    {
        if (!IsVisible) return;
        _timer.Stop();
        _mixer.MeterProcesses = false;
        Hide();
        LastHidden = DateTime.UtcNow;
    }

    /// Next to the tray: the corner of the taskbar's screen where the notification area is (bottom-right for a
    /// taskbar at the bottom), against the taskbar itself, so an auto-hidden taskbar is not covered either.
    /// Page heights follow the screen, so a long list scrolls instead of running off the screen.
    void Place()
    {
        var taskbar = TaskbarRect();
        var screen = taskbar is { } t
            ? System.Windows.Forms.Screen.FromRectangle(t)
            : System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var area = screen.WorkingArea;
        var bounds = screen.Bounds;
        int left = area.Left, top = area.Top, right = area.Right, bottom = area.Bottom;
        var edge = Edge.Bottom;
        if (taskbar is { } r && r.Width > 0 && r.Height > 0)
        {
            if (r.Width >= r.Height) edge = r.Top <= bounds.Top ? Edge.Top : Edge.Bottom;
            else edge = r.Left <= bounds.Left ? Edge.Left : Edge.Right;
            switch (edge)
            {
                case Edge.Bottom: bottom = Math.Min(bottom, r.Top); break;
                case Edge.Top: top = Math.Max(top, r.Bottom); break;
                case Edge.Left: left = Math.Max(left, r.Right); break;
                case Edge.Right: right = Math.Min(right, r.Left); break;
            }
        }

        var dpi = VisualTreeHelper.GetDpi(this);
        double l = left / dpi.DpiScaleX, rt = right / dpi.DpiScaleX, tp = top / dpi.DpiScaleY, bt = bottom / dpi.DpiScaleY;
        double height = bt - tp;
        // Window margin 28 + card padding/border 22 + header 46, and some air
        _settingsScroll.MaxHeight = Math.Clamp(height - 110, 200, 900);
        _mixerPage.MaxListHeight = Math.Clamp(height - 260, 160, 560);
        UpdateLayout();

        Left = edge == Edge.Left ? l : rt - ActualWidth;
        if (edge == Edge.Top)
        {
            _anchorBottom = double.NaN;
            Top = tp;
        }
        else
        {
            _anchorBottom = bt;
            Top = bt - ActualHeight;
        }
    }

    enum Edge { Bottom, Top, Left, Right }

    /// The main taskbar (the one with the notification area), in screen pixels; null if Explorer isn't running.
    static System.Drawing.Rectangle? TaskbarRect()
    {
        IntPtr hwnd = FindWindow("Shell_TrayWnd", null);
        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return null;
        return System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string className, string? windowName);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        double dt = Math.Clamp(now - _lastTick, 0, 0.25);
        _lastTick = now;
        _frame++;

        if (_frame % 30 == 0)
        {
            _mixer.RefreshDevice();      // events update the pages
            _mixer.RefreshSessions();
        }
        bool sync = _frame % 8 == 0;
        _mixer.SampleMeters(dt);
        _mixerPage.Tick(dt, sync);
        if (sync) LevelsChanged?.Invoke();
    }

    /// Developer aids for pictures: sample meter levels; hidden apps shown.
    public void PreviewMeters() => _mixerPage.PreviewMeters();
    /// Developer aid (--settings-page apps|push|exclude|theme).
    public void PreviewSettingsPage(string page) => _settingsPage.Show(Enum.Parse<SettingsPage.View>(page, ignoreCase: true));

    /// Developer aid (--scroll-end): the end of the settings page.
    public void PreviewScrollEnd() => _settingsScroll.ScrollToEnd();

    public void PreviewShowHidden() => _mixerPage.PreviewShowHidden();

    // Tool window: no Alt+Tab entry, like the Windows flyouts
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        SetWindowLong(hwnd, -20, GetWindowLong(hwnd, -20) | 0x80 /* WS_EX_TOOLWINDOW */);
    }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
