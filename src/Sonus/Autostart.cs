using Microsoft.Win32;

namespace Sonus;

/// Per-user "start with Windows" via HKCU\...\Run. Off unless the user enables it (tray menu or Settings).
public static class Autostart
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "Sonus";

    static string Command => $"\"{Environment.ProcessPath}\"";

    /// Running from a build output folder (bin\Debug, bin\Release): autostart would point at a dev build.
    /// Install with tools\Install-Sonus.ps1 first.
    public static bool IsDevelopmentBuild =>
        (Environment.ProcessPath ?? "").Contains(@"\bin\", StringComparison.OrdinalIgnoreCase);

    public static bool IsEnabled
    {
        get
        {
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
