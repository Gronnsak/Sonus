using System.IO;

namespace Sonus;

/// Small diagnostic log (data\log.txt), truncated when it passes 1 MB.
public static class Log
{
    public static string Path { get; } = AppPaths.Log;

    static readonly object Gate = new();

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
                var info = new FileInfo(Path);
                if (info.Exists && info.Length > 1_000_000) File.WriteAllText(Path, "");
                File.AppendAllText(Path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
        }
        catch { /* logging must never break the app */ }
    }
}
