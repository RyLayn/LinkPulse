using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Switch2Presence.Core.Appearance;

namespace Switch2Presence.App;

/// <summary>Pinta la barra de título de Windows con los colores del tema. Los botones, el arrastre y el acoplado siguen siendo los de Windows.</summary>
public static partial class TitleBar
{
    private const int BorderColor = 34, CaptionColor = 35, TextColor = 36, Default = -1; // DWMWA_*, desde Windows 11.

    [LibraryImport("dwmapi.dll")] private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    /// <summary>Con el fondo liso va del color de la barra lateral; si no, con un toque del color elegido.</summary>
    public static Rgb Color(Palette p, BackdropStyle style) => style == BackdropStyle.Plain ? p.Surface : p.AccentSoft;

    /// <summary>Todas las ventanas, también los diálogos, la siguen desde que se abren.</summary>
    public static void Start()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => Paint((Window)s)));
        ThemeManager.Changed += () => { foreach (Window w in Application.Current.Windows) Paint(w); };
    }

    private static void Paint(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        var p = ThemeManager.Palette;
        var back = Color(p, App.Host.Settings.Current.Backdrop);
        // En contraste alto mandan los colores que el usuario eligió en Windows.
        void Set(int attribute, Rgb c) => DwmSetWindowAttribute(handle, attribute, SystemParameters.HighContrast ? Default : c.R | c.G << 8 | c.B << 16, sizeof(int));
        Set(CaptionColor, back);
        Set(TextColor, p.Text);
        Set(BorderColor, back.Mix(p.Accent, 0.25));
    }

    /// <summary>Une la barra de título con el fondo de la ventana, sin un corte entre las dos.</summary>
    public static Brush Fade(Palette p, BackdropStyle style)
    {
        if (style == BackdropStyle.Plain || SystemParameters.HighContrast) return Brushes.Transparent;
        var c = Color(p, style);
        var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, alpha) in new[] { (0.0, 1.0), (0.25, 0.7), (0.6, 0.22), (1.0, 0.0) }) b.GradientStops.Add(new GradientStop(ThemeManager.ToColor(c, alpha), at));
        b.Freeze();
        return b;
    }
}
