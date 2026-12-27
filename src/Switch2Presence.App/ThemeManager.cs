using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;

namespace Switch2Presence.App;

/// <summary>Convierte los ajustes de apariencia en recursos de la interfaz. Se aplican en vivo, sin reiniciar.</summary>
public static class ThemeManager
{
    private static Swatch? _ofGame;
    private static string? _gameCover;
    private static (ThemeTone, Swatch, BackdropStyle, Corners, Glass, TextSize)? _applied;
    /// <summary>Tamaño elegido para el texto y los controles.</summary>
    public static double Zoom { get; private set; } = 1;

    public static Palette Palette { get; private set; } = null!;
    /// <summary>Portada del juego elegido reducida a unos píxeles: ampliada queda desenfocada sin ningún filtro costoso.</summary>
    public static BitmapSource? TinyCover { get; private set; }
    public static event Action? Changed;

    public static void Start()
    {
        Apply();
        App.Host.Settings.Changed += () => Application.Current?.Dispatcher.BeginInvoke(() => { Apply(); _ = FollowGameAsync(); });
        App.Host.Activity.Changed += () => Application.Current?.Dispatcher.BeginInvoke(() => _ = FollowGameAsync());
        SystemEvents.UserPreferenceChanged += (_, e) => { if (e.Category == UserPreferenceCategory.General) Application.Current?.Dispatcher.BeginInvoke(Apply); };
        _ = FollowGameAsync();
    }

    public static Swatch Current(AppSettings s) => s.ThemeColor switch
    {
        Swatch.OfGame => _ofGame ?? Swatch.All[0],
        Swatch.Custom => Swatch.FromHue(s.CustomHue),
        _ => Swatch.Find(s.ThemeColor)
    };

    private static ThemeTone SystemTone() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 0) is 1 ? ThemeTone.Light : ThemeTone.Dark;

    private static void Apply()
    {
        var s = App.Host.Settings.Current;
        var tone = s.Tone == ThemeTone.System ? SystemTone() : s.Tone;
        var swatch = Current(s);
        var chosen = (tone, swatch, s.Backdrop, s.Corners, s.Glass, s.TextSize);
        if (_applied == chosen) return;
        _applied = chosen;
        Zoom = s.TextSize switch { TextSize.Small => 0.9, TextSize.Large => 1.12, TextSize.Huge => 1.25, _ => 1 };
        var p = Palette = Palette.Create(tone, swatch);
        var app = Application.Current;
        var mode = p.IsLight ? ThemeMode.Light : ThemeMode.Dark;
        if (app.ThemeMode != mode) app.ThemeMode = mode;
        void Set(string key, Rgb c, double alpha = 1) => app.Resources[key] = Frozen(new SolidColorBrush(ToColor(c, alpha)));
        Set("Bg", p.Bg); Set("Surface", p.Surface, s.Glass switch { Glass.Soft => 0.72, Glass.Clear => 0.45, _ => 1 }); Set("Raised", p.Raised); Set("Hover", p.Hover); Set("Line", p.Line);
        Set("Text", p.Text); Set("Muted", p.Muted); Set("Accent", p.Accent); Set("AccentHover", p.AccentHover); Set("OnAccent", p.OnAccent);
        Set("AccentText", p.AccentText); Set("AccentSoft", p.AccentSoft); Set("Good", p.Good); Set("Warn", p.Warn); Set("Bad", p.Bad); Set("WarnSoft", p.WarnSoft);
        Set("Sidebar", p.Surface, s.Backdrop == BackdropStyle.Plain ? 1 : s.Glass switch { Glass.Soft => 0.62, Glass.Clear => 0.4, _ => 0.82 });
        foreach (var r in new[] { 8, 10, 12, 14, 18 }) app.Resources["R" + r] = new CornerRadius(Round(r, s.Corners));
        app.Resources["RFocus"] = Round(10, s.Corners);
        // Casillas, deslizadores y listas de Windows usan el mismo color.
        foreach (var key in new[] { SystemColors.AccentColorKey, SystemColors.AccentColorLight1Key, SystemColors.AccentColorLight2Key, SystemColors.AccentColorLight3Key, SystemColors.AccentColorDark1Key, SystemColors.AccentColorDark2Key, SystemColors.AccentColorDark3Key })
            app.Resources[key] = ToColor(p.AccentText);
        // Las casillas ya creadas no siguen a los colores anteriores.
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            Set("CheckBoxCheckBackgroundFillChecked" + state, state == "" ? p.Accent : p.AccentHover);
            Set("CheckBoxCheckBackgroundStrokeChecked" + state, state == "" ? p.Accent : p.AccentHover);
        }
        Set("CheckBoxCheckGlyphForeground", p.OnAccent); Set("CheckBoxCheckGlyphForegroundPressed", p.OnAccent);
        app.Resources["AccentGradient"] = Frozen(new LinearGradientBrush(ToColor(p.Accent), ToColor(p.Second), 0));
        app.Resources["GlowA"] = Glow(p.Accent, new Point(0.85, 0), 0.18);
        app.Resources["GlowB"] = Glow(p.Second, new Point(0.15, 1), 0.13);
        app.Resources["TitleFade"] = TitleBar.Fade(p, s.Backdrop);
        Changed?.Invoke();
    }

    private static double Round(double radius, Corners c) => c switch { Corners.Straight => 2, Corners.Round => Math.Round(radius * 1.7), _ => radius };

    private static Brush Glow(Rgb c, Point center, double alpha) =>
        Frozen(new RadialGradientBrush(ToColor(c, alpha), ToColor(c, 0)) { Center = center, GradientOrigin = center, RadiusX = 0.75, RadiusY = 0.75 });

    public static Color ToColor(Rgb c, double alpha = 1) => Color.FromArgb((byte)(alpha * 255), c.R, c.G, c.B);
    private static T Frozen<T>(T f) where T : Freezable { f.Freeze(); return f; }

    /// <summary>Lee la portada solo cuando cambia de juego: Inicio la usa siempre; los colores y el fondo, según los ajustes.</summary>
    private static async Task FollowGameAsync()
    {
        try
        {
            var game = App.Host.Activity.Game;
            var url = App.Host.Activity.PublishedCover ?? game?.CoverUrl;
            if (url == _gameCover) return;
            _gameCover = url;
            var file = await App.Host.Covers.GetAsync(url);
            if (url != _gameCover) return;
            var (tiny, swatch) = file is null ? (null, null) : await Task.Run(() => TryRead(file));
            if (url != _gameCover) return;
            if (file is null) _gameCover = null; // Quizá aún no hay red: se reintenta con el próximo cambio.
            (TinyCover, _ofGame) = (tiny, swatch);
            if (App.Host.Settings.Current.ThemeColor == Swatch.OfGame) Apply();
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Warn("Color del juego: " + ex.Message); }
    }

    /// <summary>Si Windows no puede leerla, mejor sin portada que con la del juego anterior.</summary>
    private static (BitmapSource?, Swatch?) TryRead(string file)
    {
        try { return Read(file); }
        catch (Exception ex) { Log.Warn("Color del juego: " + ex.Message); return (null, null); }
    }

    private static (BitmapSource, Swatch?) Read(string file)
    {
        var b = new BitmapImage();
        b.BeginInit();
        b.CacheOption = BitmapCacheOption.OnLoad;
        b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
        b.DecodePixelWidth = 32;
        b.UriSource = new Uri(file);
        b.EndInit();
        var flat = new FormatConvertedBitmap(b, PixelFormats.Bgr32, null, 0);
        flat.Freeze();
        var data = new byte[flat.PixelWidth * flat.PixelHeight * 4];
        flat.CopyPixels(data, flat.PixelWidth * 4, 0);
        var swatch = Swatch.FromPixels(Enumerable.Range(0, data.Length / 4).Select(i => new Rgb(data[i * 4 + 2], data[i * 4 + 1], data[i * 4])));
        var (w, h) = (flat.PixelWidth, flat.PixelHeight);
        for (var pass = 0; pass < 3; pass++) data = Soften(data, w, h);
        var soft = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, data, w * 4);
        soft.Freeze();
        return (soft, swatch);
    }

    /// <summary>Media de cada píxel con sus vecinos. Son mil píxeles: cuesta microsegundos y se hace una vez por juego.</summary>
    private static byte[] Soften(byte[] from, int w, int h)
    {
        var to = new byte[from.Length];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                for (var c = 0; c < 3; c++)
                {
                    var (sum, n) = (0, 0);
                    for (var j = Math.Max(0, y - 2); j <= Math.Min(h - 1, y + 2); j++)
                        for (var i = Math.Max(0, x - 2); i <= Math.Min(w - 1, x + 2); i++) { sum += from[(j * w + i) * 4 + c]; n++; }
                    to[(y * w + x) * 4 + c] = (byte)(sum / n);
                }
        return to;
    }
}
