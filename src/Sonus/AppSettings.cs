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
