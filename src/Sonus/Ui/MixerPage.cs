using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Sonus.Audio;

namespace Sonus.Ui;

/// Mixer tab: the output device on top, then one row per app with live meters. Hidden apps stay out unless
/// "Show hidden" is on (then they show dimmed below the others, with a button to bring them back).
public sealed class MixerPage : StackPanel
{
    readonly AudioMixer _mixer;
    readonly SettingsStore _settings;
    readonly Border _deviceCard;
    ChannelRow? _deviceRow;
    readonly StackPanel _list = new();
    readonly ScrollViewer _scroll;
    readonly TextBlock _empty;
    readonly ToggleButton _showHidden;
    readonly Dictionary<string, ChannelRow> _rows = new();
    TextBlock? _deviceGlyph;

    /// Segoe Fluent icon for an output device by its EndpointFormFactor. Speakers get a plain sound icon, not a
    /// speaker box: USB headsets often report themselves as speakers, and Windows' own sound settings then show
    /// them with a speaker icon (mmres.dll -3030).
    public static string DeviceGlyph(int formFactor) => formFactor switch
    {
        3 or 5 or 6 => "\uE7F6",      // headphones, headset, handset
        9 => "\uE7F4",                // display (HDMI/DisplayPort audio)
        _ => "\uE767",                // speakers and the rest
    };

    /// Volume or mute changed from a row.
    public event Action? Changed;

    public MixerPage(AudioMixer mixer, SettingsStore settings)
    {
        _mixer = mixer;
        _settings = settings;

        _deviceCard = new Border
        {
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12), Padding = new Thickness(4, 4, 4, 4),
        }.Themed(Border.BorderBrushProperty, "InsetLine").Themed(Border.BackgroundProperty, "Inset");
        Children.Add(_deviceCard);

        // "APPS" + the show-hidden toggle
        _showHidden = new ToggleButton { Style = (Style)FindResource("HiddenToggle"), Visibility = Visibility.Collapsed };
        _showHidden.Click += (_, _) => Reconcile();
        var header = new DockPanel { Margin = new Thickness(10, 14, 4, 4), LastChildFill = true };
        DockPanel.SetDock(_showHidden, Dock.Right);
        header.Children.Add(_showHidden);
        header.Children.Add(new TextBlock { Text = "APPS", Style = (Style)FindResource("SectionLabel"), VerticalAlignment = VerticalAlignment.Center });
        Children.Add(header);

        _empty = new TextBlock
        {
            Style = (Style)FindResource("MutedText"), FontSize = 12.5, Margin = new Thickness(10, 6, 10, 10), TextWrapping = TextWrapping.Wrap,
        };
        Children.Add(_empty);

        _scroll = new ScrollViewer
        {
            Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 460,
            Padding = new Thickness(0, 0, 2, 0), Focusable = false,
        };
        Children.Add(_scroll);

        _mixer.DeviceChanged += RebuildDevice;
        _mixer.AppsChanged += Reconcile;
        _settings.Changed += Reconcile;
        RebuildDevice();
        Reconcile();
    }

    /// Room for the app list (the flyout sets it from the screen height).
    public double MaxListHeight { set => _scroll.MaxHeight = value; }

    /// Turns "Show hidden" off again (each time the flyout opens).
    public void ResetShowHidden()
    {
        if (_showHidden.IsChecked == true) { _showHidden.IsChecked = false; Reconcile(); }
    }

    void RebuildDevice()
    {
        var d = _mixer.Device;
        if (d is null)
        {
            _deviceRow = null;
            _deviceCard.Child = new TextBlock
            {
                Text = "No output device. Connect one or pick a device in Settings.", Style = (Style)FindResource("MutedText"),
                FontSize = 12.5, Margin = new Thickness(10, 12, 10, 12), TextWrapping = TextWrapping.Wrap,
            };
            return;
        }
        if (_deviceRow is not null)
        {
            _deviceRow.SetChannel(d);
            _deviceRow.ToolTip = d.FullName;
            _deviceGlyph!.Text = DeviceGlyph(d.FormFactor);
            return;
        }
        var tile = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(8),
            Child = _deviceGlyph = new TextBlock
            {
                Text = DeviceGlyph(d.FormFactor), FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            }.Themed(TextBlock.ForegroundProperty, "Text"),
        }.Themed(Border.BackgroundProperty, "AccentDim");
        _deviceRow = new ChannelRow(d, tile, hideToggle: null, hover: false) { NameWeight = FontWeights.SemiBold, ToolTip = d.FullName };
        _deviceRow.Changed += () => Changed?.Invoke();
        _deviceCard.Child = _deviceRow;
    }

    /// Brings the app rows in line with the mixer's apps and the hidden list, reusing rows that stay.
    void Reconcile()
    {
        var s = _settings.Current;
        bool showHidden = _showHidden.IsChecked == true;
        int hiddenCount = _mixer.Apps.Count(a => s.IsHidden(a.Key));
        // Hidden apps after the others (OrderBy keeps the mixer's name order within each part)
        var wanted = _mixer.Apps.Where(a => showHidden || !s.IsHidden(a.Key)).OrderBy(a => s.IsHidden(a.Key)).ToList();

        foreach (var key in _rows.Keys.Where(k => wanted.All(a => a.Key != k)).ToList())
        {
            _list.Children.Remove(_rows[key]);
            _rows.Remove(key);
        }
        for (int i = 0; i < wanted.Count; i++)
        {
            var app = wanted[i];
            if (!_rows.TryGetValue(app.Key, out var row))
            {
                var icon = app.App.IsSystem
                    ? AppIcons.Image(null, 26, "")
                    : AppIcons.Image(AppIcons.For(app.Key, app.App.ExePath), 26);
                AppGroup captured = app;
                row = new ChannelRow(app, icon, hideToggle: () => ToggleHidden(captured));
                row.Changed += () => Changed?.Invoke();
                _rows[app.Key] = row;
            }
            else if (!ReferenceEquals(row.Channel, app)) row.SetChannel(app);
            row.IsHiddenApp = s.IsHidden(app.Key);
            int at = _list.Children.IndexOf(row);
            if (at != i)
            {
                if (at >= 0) _list.Children.RemoveAt(at);
                _list.Children.Insert(i, row);
            }
        }

        _showHidden.Visibility = hiddenCount > 0 ? Visibility.Visible : Visibility.Collapsed;
        _showHidden.Content = showHidden ? $"Showing {hiddenCount} hidden" : $"{hiddenCount} hidden";
        _showHidden.ToolTip = showHidden ? "Leave hidden apps out again" : "Show hidden apps here for now (dimmed)";
        if (hiddenCount == 0 && showHidden) _showHidden.IsChecked = false;

        string device = _mixer.Device?.Name ?? "this device";
        _empty.Text = _mixer.Apps.Count == 0
            ? $"No apps on {device} right now. An app shows up here once it plays sound."
            : $"Every app on {device} is hidden.";
        _empty.Visibility = wanted.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _scroll.Visibility = wanted.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void ToggleHidden(AppGroup app) =>
        _settings.Update(s => s.WithHidden(app.Key, app.Name, !s.IsHidden(app.Key)));

    /// Called every frame while the flyout shows; sync = also read volumes and mutes.
    public void Tick(double dt, bool sync)
    {
        if (_deviceRow is not null)
        {
            if (sync) _deviceRow.Sync();
            _deviceRow.Tick(dt);
        }
        foreach (var row in _rows.Values)
        {
            if (sync) row.Sync();
            row.Tick(dt);
        }
    }

    public void SyncAll()
    {
        _deviceRow?.Sync();
        foreach (var row in _rows.Values) { row.Sync(); row.ResetMeter(); }
        _deviceRow?.ResetMeter();
    }

    public void PreviewShowHidden()
    {
        _showHidden.IsChecked = true;
        Reconcile();
    }

    /// Developer aid for previews: sample meter levels so the picture shows them.
    public void PreviewMeters()
    {
        if (_mixer.IsDemo)                  // --demo: the made-up levels
        {
            _deviceRow?.PreviewPeak(_mixer.Device?.Peak ?? 0);
            foreach (var app in _mixer.Apps)
                if (_rows.TryGetValue(app.Key, out var row)) row.PreviewPeak(app.Peak);
            return;
        }
        var rnd = new Random(4);
        _deviceRow?.PreviewPeak(0.55);
        foreach (var row in _rows.Values) row.PreviewPeak(rnd.NextDouble() < 0.25 ? 0 : 0.03 + rnd.NextDouble() * 0.6);
    }
}
