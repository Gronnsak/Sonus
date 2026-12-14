using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Sonus;

/// What the tray icon shows.
public enum TrayState { Volume0, Volume1, Volume2, Volume3, Muted, NoDevice }

/// Draws the tray icon: a rounded tile with a glyph. Green with a dark speaker whose waves
/// follow the volume; grey when muted or when there is no output device. Rendered at the system small-icon size.
public static class TrayIconRenderer
{
    static readonly string GlyphFont =
        new InstalledFontCollection().Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";

    static readonly Color Green = Color.FromArgb(0x6F, 0xBF, 0x8B);
    static readonly Color Dark = Color.FromArgb(0x14, 0x23, 0x1A);
    static readonly Color Grey = Color.FromArgb(0x6B, 0x64, 0x57);
    static readonly Color Light = Color.FromArgb(0xF4, 0xF1, 0xEA);

    /// Speaker glyph for a volume 0-100 (Segoe Fluent Icons Volume0-3).
    public static string VolumeGlyph(int volume) => volume <= 0 ? "" : volume < 34 ? "" : volume < 67 ? "" : "";

    public static TrayState StateFor(int volume, bool muted, bool hasDevice) =>
        !hasDevice ? TrayState.NoDevice
        : muted ? TrayState.Muted
        : volume <= 0 ? TrayState.Volume0 : volume < 34 ? TrayState.Volume1 : volume < 67 ? TrayState.Volume2 : TrayState.Volume3;

    public static Bitmap RenderBitmap(TrayState state, int size)
    {
        var (glyph, tile, ink) = state switch
        {
            TrayState.Muted => ("", Grey, Light),
            TrayState.NoDevice => ("", Grey, Light),
            TrayState.Volume0 => ("", Green, Dark),
            TrayState.Volume1 => ("", Green, Dark),
            TrayState.Volume2 => ("", Green, Dark),
            _ => ("", Green, Dark),
        };

        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        float r = size * 0.22f;
        using (var path = RoundedRect(new RectangleF(0.5f, 0.5f, size - 1f, size - 1f), r))
        using (var fill = new SolidBrush(tile))
            g.FillPath(fill, path);

        // The icon font's strokes are a hairline at tray size: take the glyph as an outline, fill it and trace it with
        // a thin pen, which thickens it evenly
        using var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var family = new FontFamily(GlyphFont);
        using var shape = new GraphicsPath();
        shape.AddString(glyph, family, (int)FontStyle.Regular, size * 0.72f, new RectangleF(0, size * 0.02f, size, size), fmt);
        using var brush = new SolidBrush(ink);
        using var pen = new Pen(ink, Math.Max(0.5f, size * 0.035f)) { LineJoin = LineJoin.Round };
        g.FillPath(brush, shape);
        g.DrawPath(pen, shape);
        return bmp;
    }

    public static IconHandle Render(TrayState state)
    {
        int size = SystemInformation.SmallIconSize.Width;
        using var bmp = RenderBitmap(state, size);
        return new IconHandle(bmp.GetHicon());
    }

    /// Developer aid: every state at 16, 20, 24 and 32 px, plus an enlarged sheet.
    public static void RenderPreviews(string dir)
    {
        Directory.CreateDirectory(dir);
        var states = Enum.GetValues<TrayState>();
        int[] sizes = { 16, 20, 24, 32 };
        const int zoom = 4;
        using var sheet = new Bitmap(states.Length * (32 * zoom + 16), sizes.Length * (32 * zoom + 16));
        using (var g = Graphics.FromImage(sheet))
        {
            g.Clear(Color.FromArgb(0x1C, 0x1B, 0x19));
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            for (int i = 0; i < states.Length; i++)
                for (int j = 0; j < sizes.Length; j++)
                {
                    using var b = RenderBitmap(states[i], sizes[j]);
                    b.Save(Path.Combine(dir, $"{states[i]}-{sizes[j]}.png"), ImageFormat.Png);
                    g.DrawImage(b, i * (32 * zoom + 16) + 8, j * (32 * zoom + 16) + 8, sizes[j] * zoom, sizes[j] * zoom);
                }
        }
        sheet.Save(Path.Combine(dir, "sheet.png"), ImageFormat.Png);
    }

    static GraphicsPath RoundedRect(RectangleF r, float radius)
    {
        float d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.Left, r.Top, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Top, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.Left, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// An Icon that owns its HICON (from Bitmap.GetHicon); Dispose destroys it.
public sealed class IconHandle : IDisposable
{
    readonly IntPtr _handle;

    public IconHandle(IntPtr handle)
    {
        _handle = handle;
        Icon = Icon.FromHandle(handle);
    }

    public Icon Icon { get; }

    public void Dispose()
    {
        Icon.Dispose();
        DestroyIcon(_handle);
    }

    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
}
