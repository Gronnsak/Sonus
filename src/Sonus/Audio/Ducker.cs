using System.Diagnostics;
using System.Windows.Threading;
using Sonus.Input;

namespace Sonus.Audio;

/// Push to talk: while the key is held every app fades down to Level of its own volume, and back up when the key is
/// let go. The fade follows an S-curve in dB (smoothstep): quick on the way down so the first words aren't spoken
/// over the music, slower on the way back. Pressing again halfway turns it around from where it is.
/// Only the apps' session volumes change (AudioMixer.SetDuck): the master volume and the mixer's sliders stay where
/// the user put them. UI thread only.
public sealed class Ducker : IDisposable
{
    public const double DownSeconds = 0.15, UpSeconds = 0.5;
    const double FrameSeconds = 0.015;
    /// Longest hold: a key-up the hook missed (Windows drops a hook that times out; an elevated window's keys may not
    /// reach it) must not leave the PC quiet for good. Pressing the key again also ends it (KeyWatch).
    const double MaxHoldSeconds = 300;

    readonly AudioMixer _mixer;
    readonly DispatcherTimer _timer;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    KeyWatch? _watch;
    double _p;              // 0 = as set .. 1 = fully lowered; moves linearly in time, the curve is applied in Apply
    double _last;
    double _depthDb = -12;
    bool _held;
    int _logged;            // the first presses of a run go to the log (did the key reach Sonus?)
    double _downAt;

    public Ducker(AudioMixer mixer)
    {
        _mixer = mixer;
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(FrameSeconds) };
        _timer.Tick += (_, _) => Tick();
    }

    public int Key { get; private set; }
    /// Share of each app's volume while the key is held, 0..1.
    public float Level { get; private set; } = 0.25f;
    public bool Held => _held;
    /// Lowered or on the way (developer aids, tests).
    public bool Active => _held || _p > 0;

    /// From the settings: watch the key only while the feature is on.
    public void Configure(bool enabled, int key, float level)
    {
        Level = Math.Clamp(level, 0f, 1f);
        _depthDb = 20 * Math.Log10(Math.Max(Level, 0.01f));      // 0 % = -40 dB, as good as silent
        if (_watch is not null && (!enabled || key != Key))
        {
            _watch.Dispose();
            _watch = null;
            SetHeld(false);
        }
        Key = key;
        if (enabled && _watch is null && key > 0)
        {
            _watch = new KeyWatch(key, Dispatcher.CurrentDispatcher);
            _watch.KeyChanged += SetHeld;
        }
        if (_p > 0) Apply();                                   // a new level while lowered
    }

    public void SetHeld(bool held)
    {
        if (held == _held) return;
        _held = held;
        double t = _clock.Elapsed.TotalSeconds;
        if (_watch is not null && _logged < 20)
        {
            _logged++;
            Log.Write(held ? $"push to talk: {KeyWatch.KeyName(Key)} down" : $"push to talk: up after {t - _downAt:0.0} s");
        }
        if (held) _downAt = t;
        if (held) _mixer.RefreshSessions();                    // sounds that started since the last refresh (1 s)
        _last = _clock.Elapsed.TotalSeconds;
        _timer.Interval = TimeSpan.FromSeconds(FrameSeconds);
        _timer.Start();
    }

    void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds, dt = Math.Min(now - _last, 0.1);
        _last = now;
        double target = _held ? 1 : 0;
        if (_p != target)
        {
            _p = _held ? Math.Min(1, _p + dt / DownSeconds) : Math.Max(0, _p - dt / UpSeconds);
            Apply();
            if (_p == target)
            {
                // Held: nothing to do until the key-up, so the next tick is the longest hold
                if (_held) _timer.Interval = TimeSpan.FromSeconds(Math.Max(1, MaxHoldSeconds - (now - _downAt)));
                else _timer.Stop();
            }
            return;
        }
        if (!_held) { _timer.Stop(); return; }
        // Not GetAsyncKeyState: it reports the key as up while held when another program has it as a hotkey
        // (that check let the sound back up 0.7 s into every press)
        if (now - _downAt >= MaxHoldSeconds - 0.5)
        {
            Log.Write($"push to talk: {KeyWatch.KeyName(Key)} held for {MaxHoldSeconds / 60:0} min without a key-up: sound back");
            _watch?.ForgetDown();
            SetHeld(false);
        }
    }

    void Apply()
    {
        double s = _p * _p * (3 - 2 * _p);                     // smoothstep: eases out of and into each end
        _mixer.SetDuck(_p <= 0 ? 1f : (float)Math.Pow(10, s * _depthDb / 20));
    }

    /// Stops watching and puts every volume back at once.
    public void Dispose()
    {
        _watch?.Dispose();
        _watch = null;
        _timer.Stop();
        _held = false;
        _p = 0;
        _mixer.SetDuck(1);
    }
}
