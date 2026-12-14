using Microsoft.Win32;

namespace Sonus;

/// Per-user "start with Windows" via HKCU\...\Run. On by default: App turns it on at the first start of an installed
/// copy (AppSettings.AutostartInitialized); after that the tray menu and Settings turn it on and off.
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Sonus";

    static string Command => $"\"{Environment.ProcessPath}\"";

    /// Running from a build output folder (bin\Debug, bin\Release): autostart would point at a dev build.
    /// Install with tools\Install-Sonus.ps1 first.
    public static bool IsDevelopmentBuild => !Demo &&
        ((Environment.ProcessPath ?? "").Contains(@"\bin\Debug\", StringComparison.OrdinalIgnoreCase) ||
         (Environment.ProcessPath ?? "").Contains(@"\bin\Release\", StringComparison.OrdinalIgnoreCase));

    /// Developer aid (--demo, README pictures): shows as an installed copy with Start with Windows on.
    internal static bool Demo { get; set; }

    public static bool IsEnabled
    {
        get
        {
            if (Demo) return true;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(ValueName) is string v && string.Equals(v, Command, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
