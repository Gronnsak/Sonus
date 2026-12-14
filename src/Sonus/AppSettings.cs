using System.IO;
using System.Text.Json;

namespace Sonus;

/// An app kept out of the mixer. Name is remembered so Settings can list it while it isn't running.
public sealed record HiddenApp(string Key, string Name);

/// The current settings; Update saves them and tells the UI.
public sealed class SettingsStore
{
    public SettingsStore(AppSettings initial) => Current = initial;

    public AppSettings Current { get; private set; }
    public event Action? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current);
        Current.Save();
        Changed?.Invoke();
    }
}

/// settings.json in the data folder.
public sealed record AppSettings
{
    public List<HiddenApp> HiddenApps { get; init; } = new();
    /// Output device to show; null = follow the Windows default.
    public string? DeviceId { get; init; }
    /// Push to talk: while DuckKey is held, every app plays at DuckLevel % of its volume (Audio/Ducker).
    public bool DuckEnabled { get; init; }
    /// Virtual-key code of the push-to-talk hotkey; 0 = none chosen yet (Settings).
    public int DuckKey { get; init; }
    public int DuckLevel { get; init; } = 25;
    /// Theme (Ui/Themes): its id, and an accent picked over its own ("#RRGGBB"; null = the theme's own).
    public string ThemeId { get; init; } = Ui.Themes.DefaultId;
    public string? ThemeAccent { get; init; }
    /// Look like Windows 11 and follow its light/dark mode and accent instead (Ui/ThemeManager).
    public bool ThemeWindows { get; init; }

    public bool IsHidden(string key) => HiddenApps.Any(h => h.Key == key);

    public AppSettings WithHidden(string key, string name, bool hidden) => this with
    {
        HiddenApps = hidden
            ? HiddenApps.Where(h => h.Key != key).Append(new HiddenApp(key, name)).ToList()
            : HiddenApps.Where(h => h.Key != key).ToList(),
    };

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(AppPaths.Settings), Json) ?? new();
        }
        catch (Exception ex) { Log.Write($"settings.json unreadable, using defaults: {ex.Message}"); }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataRoot);
            string tmp = AppPaths.Settings + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, AppPaths.Settings, overwrite: true);
        }
        catch (Exception ex) { Log.Write($"settings save failed: {ex.Message}"); }
    }
}
