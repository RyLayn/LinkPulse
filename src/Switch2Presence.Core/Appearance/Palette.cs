namespace Switch2Presence.Core.Appearance;

public enum ThemeTone { System, Light, Dark, Black }
public enum BackdropStyle { Plain, Gradient, Cover }
public enum CoverScale { Small, Medium, Large }

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static Rgb Hex(int v) => new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    public Rgb Mix(Rgb other, double t) => new(Lerp(R, other.R, t), Lerp(G, other.G, t), Lerp(B, other.B, t));
    private static byte Lerp(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);

    /// <summary>Contraste según WCAG, entre 1 y 21.</summary>
    public double Contrast(Rgb other)
    {
        var (a, b) = (Luminance(), other.Luminance());
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private double Luminance()
    {
        static double Channel(byte c) { var v = c / 255.0; return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); }
        return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
    }

    public static Rgb FromHsv(double hue, double saturation, double value)
    {
        double F(double n) { var k = (n + hue / 60) % 6; return value - value * saturation * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return new((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }

    public (double Hue, double Saturation, double Value) ToHsv()
    {
        double r = R / 255.0, g = G / 255.0, b = B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        var h = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        return ((h * 60 + 360) % 360, max == 0 ? 0 : d / max, max);
    }
}

/// <summary>Color principal y secundario de un tema. Los nombres son propios: no se usan marcas de los juegos.</summary>
public sealed record Swatch(string Id, string Name, bool FromGames, Rgb Main, Rgb Second)
{
    /// <summary>El tema sigue la portada del juego elegido.</summary>
    public const string OfGame = "juego";
    /// <summary>El tema usa el tono elegido a mano.</summary>
    public const string Custom = "propio";

    /// <summary>La misma lista está en Android (Skin.kt).</summary>
    public static readonly IReadOnlyList<Swatch> All =
    [
        new("rojo", "Rojo", false, Rgb.Hex(0xE60012), Rgb.Hex(0xFF7A45)),
        new("linkpulse", "LinkPulse", false, Rgb.Hex(0x00D5F2), Rgb.Hex(0xFF2D55)),
        new("azul", "Azul", false, Rgb.Hex(0x2F7BFF), Rgb.Hex(0x22C7E8)),
        new("morado", "Morado", false, Rgb.Hex(0x8A4DFF), Rgb.Hex(0xE64DD2)),
        new("verde", "Verde", false, Rgb.Hex(0x22A861), Rgb.Hex(0xA6D94A)),
        new("naranja", "Naranja", false, Rgb.Hex(0xF27A1A), Rgb.Hex(0xF5C518)),
        new("rosa", "Rosa", false, Rgb.Hex(0xEC4C8E), Rgb.Hex(0xFF9E7A)),
        new("grafito", "Grafito", false, Rgb.Hex(0x7A8294), Rgb.Hex(0xB4BAC8)),
        new("fontanero", "Fontanero", true, Rgb.Hex(0xE52521), Rgb.Hex(0x2B6FE3)),
        new("heroe", "Héroe del bosque", true, Rgb.Hex(0x2E9E5B), Rgb.Hex(0xD9B44A)),
        new("tinta", "Guerra de tinta", true, Rgb.Hex(0xC6E01C), Rgb.Hex(0x7A3FF2)),
        new("estelar", "Cazadora estelar", true, Rgb.Hex(0xF2681B), Rgb.Hex(0x17A7A0)),
        new("bolarosa", "Bola rosa", true, Rgb.Hex(0xF277A8), Rgb.Hex(0xF9C74F)),
        new("isla", "Isla tranquila", true, Rgb.Hex(0x35B79C), Rgb.Hex(0xF2D28B)),
        new("rayo", "Entrenador eléctrico", true, Rgb.Hex(0xF5C518), Rgb.Hex(0x3B4CCA)),
        new("jungla", "Jungla dorada", true, Rgb.Hex(0xD08A2E), Rgb.Hex(0x4E9A41)),
        new("arcoiris", "Pista arcoíris", true, Rgb.Hex(0xE23BA8), Rgb.Hex(0x2FB8F0))
    ];

    public static Swatch Find(string? id) => All.FirstOrDefault(s => s.Id == id) ?? All[0];

    public static Swatch FromHue(double hue) => new(Custom, Tr("A tu gusto"), false, Rgb.FromHsv(hue, 0.78, 0.92), Rgb.FromHsv((hue + 40) % 360, 0.7, 0.95));

    /// <summary>Color más vivo de una portada, o null si es gris. Los píxeles llegan ya reducidos (unas decenas por lado).</summary>
    public static Swatch? FromPixels(IEnumerable<Rgb> pixels)
    {
        const int Bins = 24;
        var (weight, r, g, b) = (new double[Bins], new double[Bins], new double[Bins], new double[Bins]);
        foreach (var p in pixels)
        {
            var (h, s, v) = p.ToHsv();
            if (s < 0.28 || v < 0.22) continue;
            var (bin, w) = ((int)(h / 360 * Bins) % Bins, s * v);
            weight[bin] += w; r[bin] += p.R * w; g[bin] += p.G * w; b[bin] += p.B * w;
        }
        int Best(Func<int, bool> allowed) => Enumerable.Range(0, Bins).Where(i => weight[i] > 0 && allowed(i)).OrderByDescending(i => weight[i]).FirstOrDefault(-1);
        Rgb Vivid(int i)
        {
            var (h, s, v) = new Rgb((byte)(r[i] / weight[i]), (byte)(g[i] / weight[i]), (byte)(b[i] / weight[i])).ToHsv();
            return Rgb.FromHsv(h, Math.Clamp(s, 0.55, 0.88), Math.Clamp(v, 0.6, 0.92));
        }
        var first = Best(_ => true);
        if (first < 0) return null;
        // El segundo color debe distinguirse del primero.
        var second = Best(i => Math.Min(Math.Abs(i - first), Bins - Math.Abs(i - first)) >= 3);
        var main = Vivid(first);
        return new(OfGame, Tr("Color del juego"), false, main, second < 0 ? main.Mix(new(255, 255, 255), 0.35) : Vivid(second));
    }
}

/// <summary>Colores de la interfaz. Se calculan de forma que los textos sean legibles con cualquier color elegido.</summary>
public sealed record Palette(bool IsLight, Rgb Bg, Rgb Surface, Rgb Raised, Rgb Hover, Rgb Line, Rgb Text, Rgb Muted,
    Rgb Accent, Rgb AccentHover, Rgb OnAccent, Rgb AccentText, Rgb AccentSoft, Rgb Second, Rgb Good, Rgb Warn, Rgb Bad, Rgb WarnSoft)
{
    private static readonly Rgb White = new(255, 255, 255), Ink = new(16, 17, 20);

    /// <summary>Mismo cálculo que en Android (Skin.kt); las pruebas de ambos lo comprueban con todos los temas.</summary>
    public static Palette Create(ThemeTone tone, Swatch swatch)
    {
        var (light, black, a) = (tone == ThemeTone.Light, tone == ThemeTone.Black, swatch.Main);
        var bg = light ? Rgb.Hex(0xF4F5F9).Mix(a, 0.04) : black ? new Rgb(0, 0, 0) : Rgb.Hex(0x14151A).Mix(a, 0.045);
        var surface = light ? White.Mix(a, 0.01) : black ? Rgb.Hex(0x0F1014).Mix(a, 0.03) : Rgb.Hex(0x1C1E26).Mix(a, 0.05);
        var raised = light ? Rgb.Hex(0xE8EAF1).Mix(a, 0.07) : (black ? Rgb.Hex(0x1C1E25) : Rgb.Hex(0x272A36)).Mix(a, 0.06);
        var hover = light ? Rgb.Hex(0xDADDE7).Mix(a, 0.1) : (black ? Rgb.Hex(0x282B35) : Rgb.Hex(0x323646)).Mix(a, 0.08);
        var line = light ? Rgb.Hex(0xD5D8E2) : black ? Rgb.Hex(0x22252E) : Rgb.Hex(0x2E3240);
        var text = light ? Rgb.Hex(0x15171E) : Rgb.Hex(0xF2F3F5);
        var toward = light ? Ink : White;
        Rgb[] behind = [bg, surface, raised];
        Rgb Readable(Rgb c, double min = 4.5) => Reach(c, toward, x => behind.All(b => x.Contrast(b) >= min));

        // Texto blanco sobre el color salvo que sea muy claro (amarillos, verdes lima).
        var (accent, on) = White.Contrast(a) >= 3.6 ? (Reach(a, Ink, x => White.Contrast(x) >= 4.5), White) : (Reach(a, White, x => Ink.Contrast(x) >= 4.5), Ink);
        return new(light, bg, surface, raised, hover, line, text, Readable(light ? Rgb.Hex(0x565B6B) : Rgb.Hex(0xA9AEBD)),
            accent, accent.Mix(on == White ? Ink : White, 0.14), on, Readable(a), surface.Mix(a, light ? 0.14 : 0.2), swatch.Second,
            Readable(light ? Rgb.Hex(0x12803C) : Rgb.Hex(0x3BD16F)), Readable(light ? Rgb.Hex(0x8F5B00) : Rgb.Hex(0xF5B83D)), Readable(light ? Rgb.Hex(0xC2182B) : Rgb.Hex(0xFF6B70)),
            surface.Mix(Rgb.Hex(0xF5B83D), light ? 0.22 : 0.16));
    }

    private static Rgb Reach(Rgb from, Rgb toward, Func<Rgb, bool> ok)
    {
        for (var t = 0.0; t < 1; t += 0.04) if (from.Mix(toward, t) is var c && ok(c)) return c;
        return toward;
    }
}
