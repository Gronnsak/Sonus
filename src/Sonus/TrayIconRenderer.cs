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

/// How the tray icon looks: a tile in the theme's accent with a dark or light speaker (Sonus), or a plain speaker in
/// the taskbar's text colour like Windows' own volume icon (the Windows look).
public sealed record TrayStyle(bool Plain, Color Tile, Color Ink, Color OffTile, Color OffInk)
{
    public static readonly TrayStyle Sonus = new(false, Color.FromArgb(0x6F, 0xBF, 0x8B), Color.FromArgb(0x14, 0x23, 0x1A),
        Color.FromArgb(0x6B, 0x64, 0x57), Color.FromArgb(0xF4, 0xF1, 0xEA));

    /// For a theme: the Windows look draws white on a dark taskbar and black on a light one.
    public static TrayStyle For(Ui.ThemeColors t)
    {
        static Color C(System.Windows.Media.Color c) => Color.FromArgb(c.R, c.G, c.B);
        if (t.WindowsLook)
        {
            var ink = t.IsLight ? Color.Black : Color.White;      // the taskbar follows the same Windows mode
            return new TrayStyle(true, Color.Transparent, ink, Color.Transparent, ink);
        }
        return new TrayStyle(false, C(t.Accent), C(t.OnAccent), C(t.HoverLine), C(t.IsLight ? t.Panel : t.Text));
    }
}

/// Draws the tray icon: a rounded tile with a glyph, in the theme's accent, with a speaker whose
/// waves follow the volume; grey when muted or when there is no output device. In the Windows look it is a plain
/// speaker like Windows' own. Rendered at the system small-icon size.
public static class TrayIconRenderer
{
    /// Set from the theme (TrayController).
    public static TrayStyle Style { get; set; } = TrayStyle.Sonus;

    static readonly string GlyphFont =
        new InstalledFontCollection().Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";


    /// Speaker glyph for a volume 0-100 (Segoe Fluent Icons Volume0-3).
    public static string VolumeGlyph(int volume) => volume <= 0 ? "" : volume < 34 ? "" : volume < 67 ? "" : "";

    public static TrayState StateFor(int volume, bool muted, bool hasDevice) =>
        !hasDevice ? TrayState.NoDevice
        : muted ? TrayState.Muted
        : volume <= 0 ? TrayState.Volume0 : volume < 34 ? TrayState.Volume1 : volume < 67 ? TrayState.Volume2 : TrayState.Volume3;

    public static Bitmap RenderBitmap(TrayState state, int size)
    {
        var st = Style;
        var (glyph, tile, ink) = state switch
        {
            TrayState.Muted => ("\uE74F", st.OffTile, st.OffInk),
            TrayState.NoDevice => ("\uE711", st.OffTile, st.OffInk),
            TrayState.Volume0 => ("\uE992", st.Tile, st.Ink),
            TrayState.Volume1 => ("\uE993", st.Tile, st.Ink),
            TrayState.Volume2 => ("\uE994", st.Tile, st.Ink),
            _ => ("\uE995", st.Tile, st.Ink),
        };

        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        if (!st.Plain)
        {
            float r = size * 0.22f;
            using var path = RoundedRect(new RectangleF(0.5f, 0.5f, size - 1f, size - 1f), r);
            using var fill = new SolidBrush(tile);
            g.FillPath(fill, path);
        }

        // The icon font's strokes are a hairline at tray size: take the glyph as an outline, fill it and trace it with
        // a thin pen, which thickens it evenly
        using var fmt = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        using var family = new FontFamily(GlyphFont);
        using var shape = new GraphicsPath();
        // Without a tile the speaker fills the icon, as Windows' own does
        shape.AddString(glyph, family, (int)FontStyle.Regular, size * (st.Plain ? 0.94f : 0.72f), new RectangleF(0, size * 0.02f, size, size), fmt);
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
