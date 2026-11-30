namespace GedayGui.Theme;

/// <summary>Every color the UI uses. Controls never hard-code colors; they ask the palette.</summary>
internal sealed class Palette
{
    public bool IsDark { get; init; }

    // Surfaces, back to front.
    public Color Window { get; init; }       // form background
    public Color Surface { get; init; }      // cards
    public Color Input { get; init; }        // text boxes, secondary buttons, chips
    public Color Hover { get; init; }        // hover state on Input-colored things
    public Color LogBack { get; init; }      // console / preview wells

    public Color Border { get; init; }
    public Color BorderStrong { get; init; }

    public Color Text { get; init; }
    public Color TextMuted { get; init; }
    public Color TextDim { get; init; }

    public Color Accent { get; init; }
    public Color AccentHover { get; init; }
    public Color AccentPressed { get; init; }
    public Color OnAccent { get; init; }

    public Color Success { get; init; }
    public Color Warning { get; init; }
    public Color Error { get; init; }

    /// <summary>Accent tinted into a surface — selected chips, list selection.</summary>
    public Color AccentSoft => Blend(Accent, Surface, IsDark ? 0.22 : 0.12);

    public Color Selection => Blend(Accent, Surface, IsDark ? 0.35 : 0.18);

    public static Palette Dark { get; } = new()
    {
        IsDark = true,
        Window = Rgb(0x111214),
        Surface = Rgb(0x1A1B1F),
        Input = Rgb(0x232529),
        Hover = Rgb(0x2C2F34),
        LogBack = Rgb(0x0D0E10),
        Border = Rgb(0x2B2D32),
        BorderStrong = Rgb(0x3D4047),
        Text = Rgb(0xE9EAEC),
        TextMuted = Rgb(0x9DA2AA),
        TextDim = Rgb(0x6A6F78),
        Accent = Rgb(0xC8102E),        // crimson
        AccentHover = Rgb(0xDC2A47),
        AccentPressed = Rgb(0xA00C24),
        OnAccent = Color.White,
        Success = Rgb(0x46C27A),
        Warning = Rgb(0xE3A33A),
        Error = Rgb(0xFF5C5C),
    };

    public static Palette Light { get; } = new()
    {
        IsDark = false,
        Window = Rgb(0xF2F3F5),
        Surface = Rgb(0xFFFFFF),
        Input = Rgb(0xF7F7F8),
        Hover = Rgb(0xECEDEF),
        LogBack = Rgb(0xF9FAFB),
        Border = Rgb(0xDCDFE3),
        BorderStrong = Rgb(0xC3C7CD),
        Text = Rgb(0x1A1C1F),
        TextMuted = Rgb(0x5B616A),
        TextDim = Rgb(0x8E949C),
        Accent = Rgb(0xB30E29),
        AccentHover = Rgb(0xC9203C),
        AccentPressed = Rgb(0x8E0B21),
        OnAccent = Color.White,
        Success = Rgb(0x1A7F45),
        Warning = Rgb(0x9A6200),
        Error = Rgb(0xC62828),
    };

    /// <summary>Mixes <paramref name="fg"/> over <paramref name="bg"/> at <paramref name="amount"/> (0..1).</summary>
    public static Color Blend(Color fg, Color bg, double amount)
    {
        amount = Math.Clamp(amount, 0, 1);
        int Mix(int a, int b) => (int)Math.Round(a * amount + b * (1 - amount));
        return Color.FromArgb(Mix(fg.R, bg.R), Mix(fg.G, bg.G), Mix(fg.B, bg.B));
    }

    private static Color Rgb(int hex) => Color.FromArgb((hex >> 16) & 0xFF, (hex >> 8) & 0xFF, hex & 0xFF);
}
