using System.Windows.Media;

namespace Sonus.Ui;

/// Theme colours for controls that draw themselves (same values as Theme.xaml:
/// warm dark beige, warm white text, green accent).
public static class Palette
{
    public static readonly Color BgColor = Rgb(0x26, 0x24, 0x20);
    public static readonly Color PanelColor = Rgb(0x2F, 0x2C, 0x27);
    public static readonly Color RaisedColor = Rgb(0x3A, 0x36, 0x2F);
    public static readonly Color LineColor = Rgb(0x4A, 0x45, 0x3C);
    public static readonly Color TextColor = Rgb(0xF4, 0xF1, 0xEA);
    public static readonly Color MutedColor = Rgb(0xBB, 0xB3, 0xA4);
    public static readonly Color AccentColor = Rgb(0x6F, 0xBF, 0x8B);
    public static readonly Color WarnColor = Rgb(0xD9, 0xA0, 0x5B);
    public static readonly Color BadColor = Rgb(0xE2, 0x7D, 0x6C);

    public static readonly Brush Bg = Freeze(BgColor);
    public static readonly Brush Raised = Freeze(RaisedColor);
    public static readonly Brush Line = Freeze(LineColor);
    public static readonly Brush Text = Freeze(TextColor);
    public static readonly Brush Accent = Freeze(AccentColor);
    /// Slider fill and thumb rim while the channel is muted.
    public static readonly Brush MutedFill = Freeze(Rgb(0x6B, 0x64, 0x57));
    /// Recessed track behind the level meter.
    public static readonly Brush MeterTrack = Freeze(Rgb(0x24, 0x22, 0x1E));

    static Color Rgb(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

    static Brush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
