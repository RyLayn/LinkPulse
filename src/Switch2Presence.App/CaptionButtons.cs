using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Switch2Presence.App;

/// <summary>Minimizar, maximizar y cerrar, dibujados por LinkPulse para que siempre queden enteros y centrados, también con la ventana maximizada.
/// Lo demás sigue siendo de Windows: arrastrar, doble clic, el menú de la barra y el acoplado al pasar por «maximizar».</summary>
public sealed partial class CaptionButtons : StackPanel
{
    public const double BarHeight = 36;
    private const int HitTest = 0x0084, PointerMove = 0x00A0, ButtonDown = 0x00A1, ButtonUp = 0x00A2, DoubleClick = 0x00A3, PointerLeave = 0x02A2, OnMaximize = 9;

    [StructLayout(LayoutKind.Sequential)] private struct Track { public int Size; public uint Flags; public nint Window; public uint Hover; }
    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static partial bool TrackMouseEvent(ref Track track);
    [LibraryImport("user32.dll")] private static partial int GetSystemMetricsForDpi(int index, uint dpi);

    private readonly Window _window;
    private readonly Button _maximize;
    private bool _hot;

    public CaptionButtons(Window window)
    {
        _window = window;
        (Orientation, HorizontalAlignment, VerticalAlignment) = (Orientation.Horizontal, HorizontalAlignment.Right, VerticalAlignment.Top);
        Add("\uE921", Tr("Minimizar"), () => SystemCommands.MinimizeWindow(window));
        _maximize = Add("\uE922", Tr("Maximizar"), Toggle);
        Add("\uE8BB", Tr("Cerrar"), window.Close, close: true);
        window.Activated += (_, _) => Opacity = 1;
        window.Deactivated += (_, _) => Opacity = 0.55;
        window.StateChanged += (_, _) => Follow();
        window.DpiChanged += (_, _) => Follow();
        window.SourceInitialized += (_, _) => Follow();
        Frame(true);
    }

    private Button Add(string icon, string name, Action run, bool close = false)
    {
        var b = new Button { Content = icon, ToolTip = name, Focusable = false, Style = (Style)Application.Current.FindResource(close ? "CaptionClose" : "Caption") };
        AutomationProperties.SetName(b, name);
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.Click += (_, _) => run();
        Children.Add(b);
        return b;
    }

    private void Toggle() { if (_window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(_window); else SystemCommands.MaximizeWindow(_window); }

    /// <summary>Con la pantalla completa el marco vuelve a ser el de Windows: así ocupa el monitor entero, como siempre.</summary>
    public void Frame(bool own)
    {
        WindowChrome.SetWindowChrome(_window, own ? new WindowChrome { CaptionHeight = BarHeight - 6, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = default, UseAeroCaptionButtons = false } : null);
        Visibility = own ? Visibility.Visible : Visibility.Collapsed;
        if (PresentationSource.FromVisual(_window) is HwndSource source)
        {
            source.RemoveHook(Listen);
            if (own) source.AddHook(Listen);
        }
        else if (own) _window.SourceInitialized += (_, _) => (PresentationSource.FromVisual(_window) as HwndSource)?.AddHook(Listen); // Después del marco: el último en llegar contesta primero.
        _own = own;
        Follow();
    }
    private bool _own;

    private void Follow()
    {
        var big = _window.WindowState == WindowState.Maximized;
        _maximize.Content = big ? "\uE923" : "\uE922";
        _maximize.ToolTip = big ? Tr("Restaurar") : Tr("Maximizar");
        AutomationProperties.SetName(_maximize, (string)_maximize.ToolTip);
        if (_window.Content is not FrameworkElement content) return;
        // Maximizada, Windows deja fuera de la pantalla lo que mide el borde: sin este margen se cortaría la barra.
        var dpi = VisualTreeHelper.GetDpi(_window);
        var edge = (GetSystemMetricsForDpi(32, (uint)dpi.PixelsPerInchX) + GetSystemMetricsForDpi(92, (uint)dpi.PixelsPerInchX)) / dpi.DpiScaleX;
        content.Margin = big && _own ? new Thickness(edge) : default;
    }

    private bool Over(nint at)
    {
        var p = _maximize.PointFromScreen(new Point((short)(at & 0xFFFF), (short)(at >> 16 & 0xFFFF)));
        var top = _window.WindowState == WindowState.Maximized ? 0 : 5; // El borde de arriba sigue sirviendo para estirar la ventana.
        return p.X >= 0 && p.X < _maximize.ActualWidth && p.Y >= top && p.Y < _maximize.ActualHeight;
    }

    private void Hot(bool on)
    {
        if (on == _hot) return;
        _hot = on;
        if (on) _maximize.SetResourceReference(Control.BackgroundProperty, "Hover"); else _maximize.ClearValue(Control.BackgroundProperty);
    }

    /// <summary>Windows 11 enseña sus diseños de acoplado si la ventana dice que ahí está «maximizar». A cambio, ese botón deja de recibir el ratón y se atiende aquí.</summary>
    private nint Listen(nint window, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case HitTest when IsVisible && _maximize.IsLoaded:
                if (!Over(l)) { Hot(false); return 0; }
                handled = true;
                return OnMaximize;
            case PointerMove when w == OnMaximize:
                if (!_hot) { var t = new Track { Size = Marshal.SizeOf<Track>(), Flags = 0x12, Window = window }; TrackMouseEvent(ref t); }
                Hot(true);
                break;
            case PointerLeave: Hot(false); break;
            case ButtonDown or DoubleClick when w == OnMaximize: handled = true; break;
            case ButtonUp when w == OnMaximize: handled = true; Hot(false); Toggle(); break;
        }
        return 0;
    }
}
