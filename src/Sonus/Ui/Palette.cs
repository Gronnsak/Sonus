using System.Windows;
using System.Windows.Media;

namespace Sonus.Ui;

/// Brushes for controls that draw themselves (slider, level meter): the theme's brushes from Theme.xaml, the same
/// objects ThemeManager recolours. Refresh after a theme change, then redraw.
public static class Palette
{
    static Palette() => Refresh();

    public static Brush Text { get; private set; } = null!;
    public static Brush Accent { get; private set; } = null!;
    public static Brush Line { get; private set; } = null!;
    /// Slider track behind the fill, and the thumb's face.
    public static Brush SliderTrack { get; private set; } = null!;
    public static Brush ThumbFill { get; private set; } = null!;
    /// Slider fill and thumb rim while the channel is muted.
    public static Brush MutedFill { get; private set; } = null!;
    /// Recessed track behind the level meter.
    public static Brush MeterTrack { get; private set; } = null!;
    /// Level meter fill: the accent, then warm, then red near full scale.
    public static Brush MeterFill { get; private set; } = null!;
    /// Draw like Windows 11 (ThemeColors.WindowsLook).
    public static bool WindowsLook { get; private set; }

    public static void Refresh()
    {
        static Brush B(string key) => (Brush)Application.Current.Resources[key];
        Text = B("Text");
        Accent = B("Accent");
        Line = B("Line");
        SliderTrack = B("SliderTrack");
        ThumbFill = B("ThumbFill");
        MutedFill = B("HoverLine");
        MeterTrack = B("MeterTrack");
        var t = ThemeManager.Current;
        WindowsLook = t.WindowsLook;
        var fill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(t.Accent, 0),
                new GradientStop(t.Accent, 0.80),
                new GradientStop(t.Warn, 0.92),
                new GradientStop(t.Bad, 1.0),
            },
        };
        fill.Freeze();
        MeterFill = fill;
    }
}
