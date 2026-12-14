using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Sonus;

/// App icons taken from their .exe and kept as PNGs in data\icons, so Settings can show the icon of a hidden app
/// that isn't running.
public static class AppIcons
{
    static readonly Dictionary<string, ImageSource?> Memory = new(StringComparer.OrdinalIgnoreCase);

    /// The icon for an app key, from its exe when known, else from the saved PNG. Null if never seen.
    public static ImageSource? For(string key, string? exePath)
    {
        if (Memory.TryGetValue(key, out var known) && (known is not null || exePath is null)) return known;
        var icon = (exePath is not null ? Extract(key, exePath) : null) ?? Load(key);
        Memory[key] = icon;
        return icon;
    }

    /// An icon element: the app's icon, or a muted glyph when there is none.
    public static FrameworkElement Image(ImageSource? icon, double size, string fallbackGlyph = "")
    {
        if (icon is not null)
        {
            var img = new Image { Source = icon, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            return img;
        }
        return new TextBlock
        {
            Text = fallbackGlyph, FontFamily = (FontFamily)Application.Current.FindResource("IconFont"), FontSize = size * 0.72,
            Width = size, Height = size, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Foreground = (Brush)Application.Current.FindResource("Muted"), Padding = new Thickness(0, size * 0.12, 0, 0),
        };
    }

    static string PngPath(string key) =>
        Path.Combine(AppPaths.Icons, string.Concat(key.Select(c => Path.GetInvalidFileNameChars().Contains(c) || c == ':' ? '_' : c)) + ".png");

    static ImageSource? Load(string key)
    {
        try
        {
            var path = PngPath(key);
            if (!File.Exists(path)) return null;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;       // don't keep the file open
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    /// 48 px icon from the exe (sharp at 150 % scaling), saved as PNG for later.
    static ImageSource? Extract(string key, string exePath)
    {
        IntPtr large = IntPtr.Zero, small = IntPtr.Zero;
        try
        {
            BitmapSource? src = null;
            if (SHDefExtractIcon(exePath, 0, 0, out large, out small, 48 | (16 << 16)) == 0 && large != IntPtr.Zero)
                src = Imaging.CreateBitmapSourceFromHIcon(large, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            else
            {
                using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
                if (icon is not null) src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            if (src is null) return null;
            src.Freeze();
            try
            {
                Directory.CreateDirectory(AppPaths.Icons);
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(src));
                using var fs = File.Create(PngPath(key));
                enc.Save(fs);
            }
            catch { /* cache only */ }
            return src;
        }
        catch (Exception ex) { Log.Write($"icon for {key}: {ex.Message}"); return null; }
        finally
        {
            if (large != IntPtr.Zero) DestroyIcon(large);
            if (small != IntPtr.Zero) DestroyIcon(small);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern int SHDefExtractIcon(string iconFile, int index, uint flags, out IntPtr large, out IntPtr small, uint sizes);
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
}
