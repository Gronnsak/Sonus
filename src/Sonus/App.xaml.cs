using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Sonus.Audio;

namespace Sonus;

public partial class App : Application
{
    const string MutexName = @"Local\Sonus.SingleInstance";
    const string ShowEventName = @"Local\Sonus.Show";
    /// Set by the installer and uninstaller (installer\Sonus.iss) before they replace or remove the files: Sonus exits
    /// as from its tray menu, so the volumes Fade lowered go back and the tray icon goes away.
    const string ExitEventName = @"Local\Sonus.Exit";

    Mutex? _singleInstance;
    EventWaitHandle? _showEvent;
    RegisteredWaitHandle? _showWait;
    EventWaitHandle? _exitEvent;
    RegisteredWaitHandle? _exitWait;
    AudioMixer? _mixer;
    TrayController? _tray;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Never disappear silently: log and show unexpected errors
        DispatcherUnhandledException += (_, ex) =>
        {
            Log.Write($"UNHANDLED (UI): {ex.Exception}");
            MessageBox.Show($"Sonus hit an unexpected error:\n\n{ex.Exception.Message}\n\nDetails are in {Log.Path}", "Sonus",
                MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => Log.Write($"UNHANDLED: {ex.ExceptionObject}");
        TaskScheduler.UnobservedTaskException += (_, ex) => { Log.Write($"UNOBSERVED TASK: {ex.Exception}"); ex.SetObserved(); };

        if (DevAids.Run(this, e.Args))
        {
            Shutdown();
            return;
        }
        Log.Write($"start {Environment.ProcessPath} {string.Join(' ', e.Args)} (portable: {AppPaths.IsPortable})");

        _singleInstance = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            // Already running: open its mixer instead of starting a second copy
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);

        var settings = new SettingsStore(AppSettings.Load());
        if (!settings.Current.AutostartInitialized && !Autostart.IsDevelopmentBuild)
        {
            // Start with Windows is on by default: turned on once, at the first start of an installed copy
            try { Autostart.Set(true); Log.Write("start with Windows: on (first start)"); }
            catch (Exception ex) { Log.Write($"autostart: {ex.Message}"); }
            settings.Update(x => x with { AutostartInitialized = true });
        }
        Ui.ThemeManager.Apply(settings.Current);
        settings.Changed += () => Ui.ThemeManager.Apply(settings.Current);
        _mixer = new AudioMixer { PreferredDeviceId = settings.Current.DeviceId };
        _tray = new TrayController(_mixer, settings);
        _tray.ExitRequested += (_, _) => Shutdown();
        _tray.Start();
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent,
            (_, _) => Dispatcher.BeginInvoke(() => _tray?.ShowFlyout()), null, Timeout.Infinite, executeOnlyOnce: false);
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ExitEventName);
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => Dispatcher.BeginInvoke(() =>
        {
            Log.Write("exit: asked by the installer");
            Shutdown();
        }), null, Timeout.Infinite, executeOnlyOnce: true);

        if (e.Args.Contains("--open"))
            Dispatcher.BeginInvoke(() => _tray.ShowFlyout(), DispatcherPriority.ApplicationIdle);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _showWait?.Unregister(null);
        _exitWait?.Unregister(null);
        _tray?.Dispose();
        _mixer?.Dispose();
        _showEvent?.Dispose();
        _exitEvent?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
