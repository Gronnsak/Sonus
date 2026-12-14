using System.Windows;
using System.Windows.Media;

namespace Sonus.Ui;

/// Live level bar under a slider. Peaks are shown on a dB scale (-50 dB to 0 dB) so quiet sound (voice chat)
/// is still visible; fast rise, smooth fall, and a short peak-hold tick. Green, amber near full scale, red at the top.
public sealed class LevelMeter : FrameworkElement
{
    const double FloorDb = -50;
    const double FallPerSecond = 1.4;        // full scale in ~0.7 s
    const double HoldSeconds = 0.9;
    const double HoldFallPerSecond = 0.6;

    static readonly Brush Fill = CreateFill();

    double _level, _hold, _holdAge;

    public LevelMeter()
    {
        Height = 4;
        SnapsToDevicePixels = true;
        IsHitTestVisible = false;
    }

    /// 0..1 meter position for a linear peak value.
    public static double Scale(double peak) =>
        peak <= 0 ? 0 : Math.Clamp((20 * Math.Log10(peak) - FloorDb) / -FloorDb, 0, 1);

    /// Feeds one reading; dt = seconds since the last one. Redraws only when something visible changed.
    public void Push(double peak, double dt)
    {
        double target = Scale(peak);
        double level = target >= _level ? target : Math.Max(target, _level - FallPerSecond * dt);

        double hold = _hold;
        if (level >= hold) { hold = level; _holdAge = 0; }
        else
        {
            _holdAge += dt;
            if (_holdAge > HoldSeconds) hold = Math.Max(level, hold - HoldFallPerSecond * dt);
        }

        if (Math.Abs(level - _level) < 0.002 && Math.Abs(hold - _hold) < 0.002) return;
        _level = level;
        _hold = hold;
        InvalidateVisual();
    }

    public void Reset()
    {
        _level = _hold = _holdAge = 0;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0) return;
        var track = new Rect(0, 0, w, h);
        dc.DrawRoundedRectangle(Palette.MeterTrack, null, track, h / 2, h / 2);
        if (_level > 0.001)
        {
            // The gradient spans the whole track; the fill uncovers it, so colours sit at fixed levels
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w * _level, h)));
            dc.DrawRoundedRectangle(Fill, null, track, h / 2, h / 2);
            dc.Pop();
        }
        if (_hold > 0.02)
        {
            double x = Math.Clamp(w * _hold - 1, 0, w - 2);
            dc.DrawRectangle(Palette.Text, null, new Rect(x, 0, 2, h));
        }
    }

    static Brush CreateFill()
    {
        var b = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
            GradientStops =
            {
                new GradientStop(Palette.AccentColor, 0),
                new GradientStop(Palette.AccentColor, 0.80),
                new GradientStop(Palette.WarnColor, 0.92),
                new GradientStop(Palette.BadColor, 1.0),
            },
        };
        b.Freeze();
        return b;
    }
}
