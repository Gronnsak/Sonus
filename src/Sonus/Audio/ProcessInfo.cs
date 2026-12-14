using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Sonus.Audio;

/// Who an audio session belongs to. Key groups sessions into one mixer row and is what "hidden" remembers:
/// the exe name in lower case ("chrome", "discord"), or "#system" for Windows system sounds.
public sealed record AppInfo(string Key, string Name, string? ExePath, bool IsSystem)
{
    public const string SystemKey = "#system";
    public static readonly AppInfo SystemSounds = new(SystemKey, "System sounds", null, true);
}

internal static class ProcessInfo
{
    // Helper processes that belong to an app the user knows by another name: they share its row (same key)
    static readonly Dictionary<string, (string Key, string Name)> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["steamwebhelper"] = ("steam", "Steam"),
        ["medalencoder"] = ("medal", "Medal"),
    };

    // Processes whose own description reads badly
    static readonly Dictionary<string, string> KnownNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["steam"] = "Steam",
        ["medal"] = "Medal",
        ["msedgewebview2"] = "Edge WebView",
        ["applicationframehost"] = "Windows app",
    };

    static readonly Dictionary<string, string?> Descriptions = new(StringComparer.OrdinalIgnoreCase);

    public static AppInfo Describe(int pid, string? sessionName)
    {
        string? exe = pid > 0 ? ExePath(pid) : null;
        string? fromSession = Clean(sessionName);
        if (exe is null)
        {
            // Protected process, gone, or a session shared by several processes: go by the session's own name
            string n = fromSession ?? (pid > 0 ? $"Process {pid}" : "Unknown app");
            return new AppInfo("name:" + n.ToLowerInvariant(), n, null, false);
        }
        string key = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
        if (Aliases.TryGetValue(key, out var alias)) return new AppInfo(alias.Key, alias.Name, exe, false);
        string name = KnownNames.TryGetValue(key, out var known) ? known : Description(exe) ?? fromSession ?? Pretty(key);
        return new AppInfo(key, name, exe, false);
    }

    /// False once the process has exited (its session can linger as "inactive" for a while).
    public static bool IsAlive(int pid)
    {
        if (pid <= 0) return true;
        IntPtr h = OpenProcess(0x1000 /* QUERY_LIMITED_INFORMATION */, false, pid);
        if (h == IntPtr.Zero) return Marshal.GetLastWin32Error() != 87;   // 87 = no such process; access denied = alive
        try { return !GetExitCodeProcess(h, out int code) || code == 259 /* STILL_ACTIVE */; }
        finally { CloseHandle(h); }
    }

    /// Full path of a process's .exe. The limited-information query also works for most elevated apps and games.
    public static string? ExePath(int pid)
    {
        IntPtr h = OpenProcess(0x1000, false, pid);
        if (h == IntPtr.Zero) return null;
        try
        {
            var sb = new StringBuilder(1024);
            int size = sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString() : null;
        }
        finally { CloseHandle(h); }
    }

    static string? Description(string exe)
    {
        if (Descriptions.TryGetValue(exe, out var d)) return d;
        try
        {
            var v = FileVersionInfo.GetVersionInfo(exe);
            d = new[] { v.FileDescription, v.ProductName }.Select(s => s?.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s));
        }
        catch { d = null; }
        Descriptions[exe] = d;
        return d;
    }

    /// A session display name, with "@dll,-id" resource references resolved; null when there is nothing usable.
    static string? Clean(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (name.StartsWith('@'))
        {
            var sb = new StringBuilder(512);
            return SHLoadIndirectString(name, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0 ? sb.ToString() : null;
        }
        return name.Trim();
    }

    static string Pretty(string key) => key.Length == 0 ? key : char.ToUpperInvariant(key[0]) + key[1..];

    [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll")] static extern bool GetExitCodeProcess(IntPtr process, out int exitCode);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    static extern int SHLoadIndirectString(string source, StringBuilder output, int capacity, IntPtr reserved);
}
