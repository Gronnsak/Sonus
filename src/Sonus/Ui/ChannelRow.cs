using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Sonus.Audio;

namespace Sonus.Ui;

/// One volume row: icon, name, hide + mute buttons, slider with the value, live level meter.
/// Used for the output device (no hide button) and for each app.
public sealed class ChannelRow : Border
{
    readonly VolumeSlider _slider = new();
    readonly LevelMeter _meter = new() { Margin = new Thickness(VolumeSlider.Inset, 2, VolumeSlider.Inset + 38, 2) };
    readonly TextBlock _value;
    readonly TextBlock _name;
    readonly Button _mute;
    readonly Button? _hide;
    bool _muted;
    bool _isHiddenApp;

    public IVolumeChannel Channel { get; private set; }

    /// hideToggle: null for the device row; otherwise called when the hide / show button is clicked.
    public ChannelRow(IVolumeChannel channel, FrameworkElement icon, Action? hideToggle, bool hover = true)
    {
        Channel = channel;
        CornerRadius = new CornerRadius(10);
        Padding = new Thickness(6, 6, 4, 4);
        Background = Brushes.Transparent;

        _name = new TextBlock
        {
            Text = channel.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            ToolTip = channel.Name,
        }.Themed(TextBlock.ForegroundProperty, "Text");
        _value = new TextBlock
        {
            Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5,
            Margin = new Thickness(0, 0, 4, 1),
        }.Themed(TextBlock.ForegroundProperty, "Muted");
        System.Windows.Documents.Typography.SetNumeralAlignment(_value, FontNumeralAlignment.Tabular);
        _mute = new Button { Style = (Style)FindResource("IconBtn"), Width = 26, Height = 26, ToolTip = "Mute" };
        _mute.Click += (_, _) =>
        {
            Channel.SetMuted(!_muted);
            Sync();
            Changed?.Invoke();
        };

        var top = new DockPanel { LastChildFill = true, Height = 26 };
        DockPanel.SetDock(_mute, Dock.Right);
        top.Children.Add(_mute);
        if (hideToggle is not null)
        {
            _hide = new Button { Style = (Style)FindResource("IconBtn"), Width = 26, Height = 26, Content = "", FontSize = 13, Visibility = Visibility.Hidden };
            _hide.Click += (_, _) => hideToggle();
            DockPanel.SetDock(_hide, Dock.Right);
            top.Children.Add(_hide);
        }
        top.Children.Add(_name);

        var sliderLine = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_value, Dock.Right);
        sliderLine.Children.Add(_value);
        sliderLine.Children.Add(_slider);

        var right = new StackPanel { Children = { top, sliderLine, _meter } };
        var grid = new Grid
        {
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(40) }, new ColumnDefinition() },
        };
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.Margin = new Thickness(0, 2, 6, 0);
        grid.Children.Add(icon);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);
        Child = grid;

        _slider.ValueChanged += v =>
        {
            Channel.SetVolume(v / 100f);
            if (_muted && v > 0) Channel.SetMuted(false);    // moving the slider brings the sound back, as in Windows
            _value.Text = v.ToString();
            ShowMute(_muted && v == 0, v);
            Changed?.Invoke();
        };

        if (hover)
        {
            MouseEnter += (_, _) => { SetResourceReference(BackgroundProperty, "HoverBg"); if (_hide is not null) _hide.Visibility = Visibility.Visible; };
            MouseLeave += (_, _) => { Background = Brushes.Transparent; if (_hide is not null && !_isHiddenApp) _hide.Visibility = Visibility.Hidden; };
        }
        Sync();
    }

    /// The user changed volume or mute here (the tray icon follows).
    public event Action? Changed;

    /// Shows this app dimmed, with a "show in mixer" button instead of "hide" (Show hidden is on).
    public bool IsHiddenApp
    {
        get => _isHiddenApp;
        set
        {
            _isHiddenApp = value;
            Opacity = value ? 0.55 : 1;
            if (_hide is null) return;
            _hide.Content = value ? "" : "";
            _hide.ToolTip = value ? "Show in the mixer again" : "Hide from the mixer (Settings lists hidden apps)";
            _hide.Visibility = value || IsMouseOver ? Visibility.Visible : Visibility.Hidden;
        }
    }

    public void SetChannel(IVolumeChannel channel)
    {
        Channel = channel;
        _name.Text = channel.Name;
        _name.ToolTip = channel.Name;
        _meter.Reset();
        Sync();
    }

    public FontWeight NameWeight { set => _name.FontWeight = value; }

    /// Reads volume and mute from Windows (other apps and the device's own buttons can change them too).
    public void Sync()
    {
        int v = (int)Math.Round(Channel.Volume * 100);
        _muted = Channel.Muted;
        if (!_slider.IsDragging)
        {
            _slider.Value = v;
            _value.Text = v.ToString();
        }
        _slider.Muted = _muted;
        _value.SetResourceReference(TextBlock.ForegroundProperty, _muted ? "Warn" : "Muted");
        ShowMute(_muted, _slider.Value);
    }

    void ShowMute(bool muted, int volume)
    {
        _mute.Content = muted ? "" : TrayIconRenderer.VolumeGlyph(volume);
        _mute.SetResourceReference(Control.ForegroundProperty, muted ? "Warn" : "Muted");
        _mute.ToolTip = muted ? "Unmute" : "Mute";
    }

    public void Tick(double dt) => _meter.Push(_muted ? 0 : Channel.Peak, dt);

    public void ResetMeter() => _meter.Reset();

    /// Developer aid: shows a fixed level (render previews).
    public void PreviewPeak(double peak) => _meter.Push(peak, 0.03);
}
