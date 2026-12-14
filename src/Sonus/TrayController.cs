using System.Diagnostics;
using System.Windows.Forms;
using System.Windows.Threading;
using Sonus.Audio;

namespace Sonus;

/// Owns the tray icon. Left click opens or closes the mixer flyout, right click opens the menu. While the flyout is
/// hidden, a 1-second timer follows the output device and its volume for the icon and tooltip, and takes one meter
/// sample (AudioMixer.SampleMeters).
public sealed class TrayController : IDisposable
{
    readonly NotifyIcon _icon;
    readonly DispatcherTimer _timer;
    readonly Ui.Flyout _flyout;
    readonly Ducker _ducker;
    Ui.TrayMenu? _menu;
    IconHandle? _current;
    TrayState? _rendered;

    public TrayController(AudioMixer mixer, SettingsStore settings)
    {
        Mixer = mixer;
        Settings = settings;
        _flyout = new Ui.Flyout(mixer, settings);
        _flyout.LevelsChanged += UpdateIcon;
        mixer.DeviceChanged += UpdateIcon;
        _ducker = new Ducker(mixer);
        ConfigureDucker();
        settings.Changed += ConfigureDucker;

        TrayIconRenderer.Style = TrayStyle.For(Ui.ThemeManager.Current);
        Ui.ThemeManager.Changed += () =>
        {
            TrayIconRenderer.Style = TrayStyle.For(Ui.ThemeManager.Current);
            _rendered = null;
            UpdateIcon();
        };

        _icon = new NotifyIcon { Text = "Sonus", Visible = false };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) ToggleFlyout();
            else if (e.Button == MouseButtons.Right) ShowMenu();
        };

        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) =>
        {
            if (!_flyout.IsVisible)
            {
                Mixer.RefreshDevice();
                // One sample a second keeps learning which sessions only record the mix, so their rows are
                // right when the mixer opens (Medal, Discord run for hours)
                Mixer.RefreshSessions();
                Mixer.SampleMeters(1.0);
            }
            UpdateIcon();
        };
    }

    public AudioMixer Mixer { get; }
    public SettingsStore Settings { get; }
    public Ui.Flyout Flyout => _flyout;

    public event EventHandler? ExitRequested;

    void ConfigureDucker()
    {
        var s = Settings.Current;
        Mixer.SetDuckExcluded(s.DuckExclude.Select(a => a.Key));
        _ducker.Configure(s.DuckEnabled, s.DuckKey, s.DuckLevel / 100f);
    }

    public void Start()
    {
        Mixer.RefreshDevice();
        Mixer.RestoreLoweredVolumes();
        UpdateIcon();
        _icon.Visible = true;
        _timer.Start();
    }

    void ToggleFlyout()
    {
        if (_flyout.IsVisible) _flyout.HideFlyout();
        // The click on the tray icon took focus from the flyout and hid it a moment ago: leave it closed
        else if ((DateTime.UtcNow - _flyout.LastHidden).TotalMilliseconds > 350) ShowFlyout();
    }

    public void ShowFlyout(bool settingsTab = false)
    {
        _menu?.Close();
        _flyout.ShowFlyout(settingsTab);
    }

    void ShowMenu()
    {
        _flyout.HideFlyout();
        _menu?.Close();
        _menu = new Ui.TrayMenu(this);
        _menu.Closed += (_, _) => _menu = null;
        _menu.ShowAtCursor();
    }

    public void UpdateIcon()
    {
        var d = Mixer.Device;
        int volume = d is null ? 0 : (int)Math.Round(d.Volume * 100);
        bool muted = d?.Muted ?? false;
        var state = TrayIconRenderer.StateFor(volume, muted, d is not null);
        if (state != _rendered)
        {
            var next = TrayIconRenderer.Render(state);
            _icon.Icon = next.Icon;
            _current?.Dispose();
            _current = next;
            _rendered = state;
        }
        string text = d is null ? "Sonus · no output device" : $"{d.Name}: {(muted ? "muted" : volume + " %")}";
        if (_icon.Text != text) _icon.Text = text.Length > 127 ? text[..127] : text;
    }

    public void OpenSoundSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true }); }
        catch (Exception ex) { Log.Write($"sound settings: {ex.Message}"); }
    }

    public void ToggleAutostart()
    {
        try { Autostart.Set(!Autostart.IsEnabled); }
        catch (Exception ex) { Log.Write($"autostart: {ex.Message}"); }
    }

    public void Exit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        _ducker.Dispose();          // volumes back before the mixer goes
        _timer.Stop();
        _flyout.HideFlyout();
        _flyout.Close();
        _icon.Visible = false;
        _icon.Dispose();
        _current?.Dispose();
    }
}
