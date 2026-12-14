using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Sonus.Ui;

/// Volume 0-100: thin track, accent fill up to a round thumb.
/// Input rules: Shift while dragging = quarter speed; the wheel only changes it while
/// the left button is held on it, or with Ctrl (2 steps) / Shift (1 step), so scrolling the list never moves it.
/// Arrow keys 1, Page Up/Down 10, Home/End.
public sealed class VolumeSlider : FrameworkElement
{
    const double TrackHeight = 4, ThumbSize = 16;
    public const double Inset = ThumbSize / 2;
    public const string ShortcutTip = "Drag or click · hold Shift while dragging for fine control\nCtrl + wheel: 2 · Shift + wheel: 1 · arrow keys";

    int _value;
    bool _muted;

    /// Raised for every change the user makes (not when Value is set from code).
    public event Action<int>? ValueChanged;

    public VolumeSlider()
    {
        Height = 22;
        Focusable = true;
        FocusVisualStyle = (Style)Application.Current.FindResource("KbFocus");
        Cursor = Cursors.Hand;
        ToolTip = ShortcutTip;
        ToolTipService.SetInitialShowDelay(this, 1200);
        SnapsToDevicePixels = true;
    }

    public int Value
    {
        get => _value;
        set
        {
            int v = Math.Clamp(value, 0, 100);
            if (v == _value) return;
            _value = v;
            InvalidateVisual();
        }
    }

    /// Greys the fill while the channel is muted (the value still shows where it will come back to).
    public bool Muted
    {
        get => _muted;
        set { if (_muted != value) { _muted = value; InvalidateVisual(); } }
    }

    /// The user is dragging: code must not move the thumb under the mouse.
    public bool IsDragging => IsMouseCaptured;

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));     // whole area takes clicks
        var track = new Rect(Inset, (h - TrackHeight) / 2, Math.Max(0, w - ThumbSize), TrackHeight);
        dc.DrawRoundedRectangle(Palette.SliderTrack, null, track, TrackHeight / 2, TrackHeight / 2);

        double x = track.Left + track.Width * _value / 100.0;
        var fill = _muted ? Palette.MutedFill : Palette.Accent;
        if (x > track.Left)
            dc.DrawRoundedRectangle(fill, null, new Rect(track.Left, track.Top, x - track.Left, TrackHeight), TrackHeight / 2, TrackHeight / 2);

        bool hot = IsMouseOver || IsMouseCaptured;
        var center = new Point(x, h / 2);
        if (Palette.WindowsLook)
        {
            // Windows 11: a disc with a fine edge and an accent dot that grows on hover and shrinks while held
            dc.DrawEllipse(Palette.ThumbFill, new Pen(Palette.Line, 1), center, ThumbSize / 2 - 0.5, ThumbSize / 2 - 0.5);
            double dot = IsMouseCaptured ? 3.5 : hot ? 5.5 : 4.5;
            dc.DrawEllipse(fill, null, center, dot, dot);
        }
        else dc.DrawEllipse(hot && !_muted ? Palette.Accent : Palette.ThumbFill, new Pen(fill, 2), center, ThumbSize / 2 - 1, ThumbSize / 2 - 1);
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    void Change(int v)
    {
        v = Math.Clamp(v, 0, 100);
        if (v == _value) return;
        Value = v;
        ValueChanged?.Invoke(v);
    }

    int ValueAt(Point p) => (int)Math.Round(Math.Clamp((p.X - Inset) / Math.Max(1, ActualWidth - ThumbSize), 0, 1) * 100);

    // Shift while dragging moves the thumb at a quarter of the mouse speed. Once Shift is used in a drag, the rest of
    // that drag stays relative so letting go of Shift doesn't make the thumb jump to the mouse.
    const double FineDragFactor = 0.25;
    double _dragValue, _lastX;
    bool _relative;

    static bool Fine => Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus();
        CaptureMouse();
        var p = e.GetPosition(this);
        _lastX = p.X;
        _relative = Fine;
        if (!_relative) Change(ValueAt(p));
        _dragValue = _value;
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!IsMouseCaptured) return;
        var p = e.GetPosition(this);
        if (Fine && !_relative) { _relative = true; _dragValue = _value; }
        if (_relative)
        {
            double width = Math.Max(1, ActualWidth - ThumbSize);
            _dragValue = Math.Clamp(_dragValue + (p.X - _lastX) / width * 100 * (Fine ? FineDragFactor : 1), 0, 100);
            Change((int)Math.Round(_dragValue));
        }
        else Change(ValueAt(p));
        _lastX = p.X;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        InvalidateVisual();
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        bool adjust = (IsMouseCaptured && Mouse.LeftButton == MouseButtonState.Pressed)
                      || Keyboard.Modifiers.HasFlag(ModifierKeys.Control) || Fine;
        if (!adjust) return;                         // not handled: the list scrolls
        Change(_value + Math.Sign(e.Delta) * (Fine ? 1 : 2));
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        int? v = e.Key switch
        {
            Key.Left or Key.Down => _value - 1,
            Key.Right or Key.Up => _value + 1,
            Key.PageDown => _value - 10,
            Key.PageUp => _value + 10,
            Key.Home => 0,
            Key.End => 100,
            _ => null,
        };
        if (v is int n) { Change(n); e.Handled = true; }
    }
}
