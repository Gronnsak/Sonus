using System.IO;

namespace Sonus;

/// Where the app keeps its data. A "portable" marker file next to the exe (written by tools\Install-Sonus.ps1)
/// keeps everything in <exe folder>\data; otherwise %APPDATA%\Sonus is used.
public static class AppPaths
{
    public static string ExeFolder { get; } = AppContext.BaseDirectory;

    public static bool IsPortable { get; } = File.Exists(Path.Combine(ExeFolder, "portable"));

    public static string DataRoot { get; } = IsPortable
        ? Path.Combine(ExeFolder, "data")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Sonus");

    public static string Settings => Path.Combine(DataRoot, "settings.json");
    public static string Icons => Path.Combine(DataRoot, "icons");
    public static string Log => Path.Combine(DataRoot, "log.txt");
    /// Volumes push to talk has lowered right now (Audio/Ducker), put back at the next start if Sonus stops meanwhile.
    public static string Lowered => Path.Combine(DataRoot, "lowered.json");
}
