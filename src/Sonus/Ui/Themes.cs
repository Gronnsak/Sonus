using System.Windows.Media;

namespace Sonus.Ui;

/// One theme: a colour for every brush in Theme.xaml (by the same name).
public sealed record ThemeColors
{
    public required string Name { get; init; }
    public bool IsLight { get; init; }
    /// Drawn like Windows 11: the slider thumb is a disc with an accent dot, the tray icon a plain speaker.
    public bool WindowsLook { get; init; }

    public required Color Bg { get; init; }
    public required Color Panel { get; init; }
    public required Color Raised { get; init; }
    public required Color Line { get; init; }
    public required Color Text { get; init; }
    public required Color Muted { get; init; }
    public required Color Inset { get; init; }
    public required Color InsetLine { get; init; }
    public required Color HoverBg { get; init; }
    public required Color PillHover { get; init; }
    public required Color BtnHover { get; init; }
    public required Color BtnPressed { get; init; }
    public required Color HoverLine { get; init; }
    public required Color SliderTrack { get; init; }
    public required Color ThumbFill { get; init; }
    public required Color MeterTrack { get; init; }
    public required Color Warn { get; init; }
    public required Color Bad { get; init; }
    public required Color BadBg { get; init; }

    public required Color Accent { get; init; }
    public required Color AccentDim { get; init; }
    public required Color SelBg { get; init; }
    public required Color SelLine { get; init; }
    public required Color OnAccent { get; init; }

    /// Brush name in Theme.xaml and its colour.
    public IEnumerable<(string Key, Color Color)> Entries() => new[]
    {
        ("Bg", Bg), ("Panel", Panel), ("Raised", Raised), ("Line", Line), ("Text", Text), ("Muted", Muted),
        ("Inset", Inset), ("InsetLine", InsetLine), ("HoverBg", HoverBg), ("PillHover", PillHover), ("BtnHover", BtnHover),
        ("BtnPressed", BtnPressed), ("HoverLine", HoverLine), ("SliderTrack", SliderTrack), ("ThumbFill", ThumbFill),
        ("MeterTrack", MeterTrack), ("Warn", Warn), ("Bad", Bad), ("BadBg", BadBg),
        ("Accent", Accent), ("AccentDim", AccentDim), ("SelBg", SelBg), ("SelLine", SelLine), ("OnAccent", OnAccent),
    };

    /// The same surfaces with another accent: the tints are mixed from it, and on a light theme it is darkened a little
    /// so it reads on white (Windows does the same with its accent).
    public ThemeColors WithAccent(Color accent)
    {
        var a = IsLight ? Themes.Mix(accent, Colors.Black, 0.22) : accent;
        return this with
        {
            Accent = a,
            AccentDim = Themes.Mix(Panel, a, IsLight ? 0.30 : 0.38),
            SelBg = Themes.Mix(Panel, a, IsLight ? 0.16 : 0.28),
            SelLine = Themes.Mix(Panel, a, 0.72),
            OnAccent = Themes.InkOn(a),
        };
    }
}

/// The themes to pick from, the accent colours, and Windows 11's look.
public static class Themes
{
    public const string DefaultId = "sonus";

    /// Warm dark beige with a green accent: the default.
    public static readonly ThemeColors Sonus = new()
    {
        Name = "Sonus",
        Bg = Hex("#262420"), Panel = Hex("#2F2C27"), Raised = Hex("#3A362F"), Line = Hex("#4A453C"),
        Text = Hex("#F4F1EA"), Muted = Hex("#BBB3A4"), Inset = Hex("#2A2723"), InsetLine = Hex("#3A362F"),
        HoverBg = Hex("#34302A"), PillHover = Hex("#332F29"), BtnHover = Hex("#3D3831"), BtnPressed = Hex("#47423A"),
        HoverLine = Hex("#6B6457"), SliderTrack = Hex("#3A362F"), ThumbFill = Hex("#F4F1EA"), MeterTrack = Hex("#24221E"),
        Warn = Hex("#D9A05B"), Bad = Hex("#E27D6C"), BadBg = Hex("#3F2723"),
        Accent = Hex("#6FBF8B"), AccentDim = Hex("#3F6B4F"), SelBg = Hex("#3B5A45"), SelLine = Hex("#5E9E74"), OnAccent = Hex("#14231A"),
    };

    /// Neutral dark grey, blue accent.
    public static readonly ThemeColors Graphite = Surface("Graphite", false,
        bg: "#1E1E20", panel: "#28282B", raised: "#36363A", line: "#46464B", text: "#F2F2F3", muted: "#ABABB2",
        inset: "#232326", hover: "#313135", hoverLine: "#68686F", meterTrack: "#1C1C1F", accent: "#5EA3E8");

    /// Deep blue night, violet accent.
    public static readonly ThemeColors Midnight = Surface("Midnight", false,
        bg: "#151A25", panel: "#1C2230", raised: "#283044", line: "#36405A", text: "#EEF1F7", muted: "#A3ACC0",
        inset: "#181D2A", hover: "#242B3D", hoverLine: "#5A6582", meterTrack: "#141823", accent: "#9D8DF1");

    /// Warm light paper, green accent.
    public static readonly ThemeColors Paper = Surface("Paper", true,
        bg: "#E7E2D8", panel: "#F6F3EC", raised: "#E2DCCF", line: "#D5CEBF", text: "#25221D", muted: "#6C655A",
        inset: "#EFEBE2", hover: "#EBE6DB", hoverLine: "#A69E8E", meterTrack: "#E4DFD4", accent: "#4FAF74");

    public static readonly IReadOnlyList<(string Id, ThemeColors Theme)> All = new[]
    {
        (DefaultId, Sonus), ("graphite", Graphite), ("midnight", Midnight), ("paper", Paper),
    };

    public static ThemeColors ById(string? id) => All.FirstOrDefault(t => t.Id == id).Theme ?? Sonus;

    /// The accent a theme comes with (before WithAccent darkens it on a light theme).
    public static Color OwnAccent(string id) => id switch
    {
        "graphite" => Hex("#5EA3E8"), "midnight" => Hex("#9D8DF1"), "paper" => Hex("#4FAF74"), _ => Hex("#6FBF8B"),
    };

    /// Accents to pick from (the theme's own comes first in Settings).
    public static readonly IReadOnlyList<(string Name, Color Color)> Accents = new[]
    {
        ("Green", Hex("#6FBF8B")), ("Teal", Hex("#4DB8AE")), ("Blue", Hex("#5EA3E8")), ("Indigo", Hex("#7D8CF0")),
        ("Violet", Hex("#A98BEB")), ("Pink", Hex("#E58BB8")), ("Red", Hex("#E57C6E")), ("Orange", Hex("#E89A55")),
        ("Yellow", Hex("#D8C25A")), ("Sand", Hex("#B9AC95")),
    };

    /// Windows 11's own flyout colours (the volume and quick settings flyouts) in its light or dark mode, with the
    /// Windows accent: its lighter shade on dark, its darker shade on light, as Windows draws its controls.
    public static ThemeColors Windows(bool light, Color accentLight2, Color accentDark1)
    {
        var t = light
            ? new ThemeColors
            {
                Name = "Windows light", IsLight = true, WindowsLook = true,
                Bg = Hex("#EDEDED"), Panel = Hex("#F3F3F3"), Raised = Hex("#FBFBFB"), Line = Hex("#E0E0E0"),
                Text = Hex("#1B1B1B"), Muted = Hex("#5D5D5D"), Inset = Hex("#FBFBFB"), InsetLine = Hex("#E5E5E5"),
                HoverBg = Hex("#EAEAEA"), PillHover = Hex("#EAEAEA"), BtnHover = Hex("#EAEAEA"), BtnPressed = Hex("#E1E1E1"),
                HoverLine = Hex("#A0A0A0"), SliderTrack = Hex("#8A8A8A"), ThumbFill = Hex("#FFFFFF"), MeterTrack = Hex("#E3E3E3"),
                Warn = Hex("#9D5D00"), Bad = Hex("#C42B1C"), BadBg = Hex("#FDE7E9"),
                Accent = accentDark1, AccentDim = accentDark1, SelBg = accentDark1, SelLine = accentDark1, OnAccent = Colors.White,
            }
            : new ThemeColors
            {
                Name = "Windows dark", WindowsLook = true,
                Bg = Hex("#202020"), Panel = Hex("#2C2C2C"), Raised = Hex("#383838"), Line = Hex("#3F3F3F"),
                Text = Hex("#FFFFFF"), Muted = Hex("#C5C5C5"), Inset = Hex("#323232"), InsetLine = Hex("#3B3B3B"),
                HoverBg = Hex("#373737"), PillHover = Hex("#353535"), BtnHover = Hex("#3A3A3A"), BtnPressed = Hex("#323232"),
                HoverLine = Hex("#6E6E6E"), SliderTrack = Hex("#9A9A9A"), ThumbFill = Hex("#454545"), MeterTrack = Hex("#3A3A3A"),
                Warn = Hex("#FCE100"), Bad = Hex("#FF99A4"), BadBg = Hex("#442726"),
                Accent = accentLight2, AccentDim = accentLight2, SelBg = accentLight2, SelLine = accentLight2, OnAccent = Colors.Black,
            };
        // Tints for the tabs and the device tile, from the accent Windows draws with
        return t with
        {
            AccentDim = Mix(t.Panel, t.Accent, light ? 0.22 : 0.30),
            SelBg = Mix(t.Panel, t.Accent, light ? 0.14 : 0.22),
            SelLine = Mix(t.Panel, t.Accent, 0.60),
        };
    }

    static ThemeColors Surface(string name, bool light, string bg, string panel, string raised, string line, string text,
        string muted, string inset, string hover, string hoverLine, string meterTrack, string accent)
    {
        var t = new ThemeColors
        {
            Name = name, IsLight = light,
            Bg = Hex(bg), Panel = Hex(panel), Raised = Hex(raised), Line = Hex(line), Text = Hex(text), Muted = Hex(muted),
            Inset = Hex(inset), InsetLine = Hex(raised), HoverBg = Hex(hover), PillHover = Mix(Hex(panel), Hex(hover), 0.8),
            BtnHover = Mix(Hex(hover), Hex(line), 0.35), BtnPressed = Mix(Hex(hover), Hex(line), 0.7), HoverLine = Hex(hoverLine),
            SliderTrack = Hex(raised), ThumbFill = light ? Colors.White : Hex(text), MeterTrack = Hex(meterTrack),
            Warn = light ? Hex("#B5772C") : Hex("#D9A05B"), Bad = light ? Hex("#C24F3D") : Hex("#E27D6C"),
            BadBg = light ? Hex("#F6DED8") : Hex("#3F2723"),
            Accent = default, AccentDim = default, SelBg = default, SelLine = default, OnAccent = default,
        };
        return t.WithAccent(Hex(accent));
    }

    public static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static bool TryHex(string? hex, out Color c)
    {
        c = default;
        try { if (hex is { Length: 7 } && hex[0] == '#') { c = Hex(hex); return true; } }
        catch { }
        return false;
    }

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t), (byte)Math.Round(a.G + (b.G - a.G) * t), (byte)Math.Round(a.B + (b.B - a.B) * t));

    /// Text on a filled accent: a very dark shade of it on a bright accent, white on a dark one (whichever contrasts more).
    public static Color InkOn(Color c) => Luminance(c) > 0.18 ? Mix(c, Colors.Black, 0.85) : Colors.White;

    static double Luminance(Color c)
    {
        static double L(byte v) { double x = v / 255.0; return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
        return 0.2126 * L(c.R) + 0.7152 * L(c.G) + 0.0722 * L(c.B);
    }
}
