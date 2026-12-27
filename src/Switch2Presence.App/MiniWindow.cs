using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Switch2Presence.Core.Appearance;

namespace Switch2Presence.App;

/// <summary>La consola en pequeño y siempre a la vista. Se arrastra por la imagen y se agranda por los bordes sin perder la proporción.</summary>
public sealed partial class MiniWindow : Window
{
    [StructLayout(LayoutKind.Sequential)] private struct Box { public int Left, Top, Right, Bottom; }

    private readonly Popup _bar;
    private readonly DispatcherTimer _hover = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly double _ratio;
    private readonly TextBlock _message = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
    private DateTime _seen;
    private Point _last;

    /// <param name="buttons">Icono, nombre y acción.</param>
    public MiniWindow(FrameworkElement video, double ratio, IEnumerable<(string Icon, string Name, Action Run)> buttons, Action back)
    {
        _ratio = ratio;
        (Title, WindowStyle, ResizeMode, Topmost, Background, WindowStartupLocation, MinWidth, MinHeight) = ("LinkPulse", WindowStyle.None, ResizeMode.CanResize, true, Brushes.Black, WindowStartupLocation.Manual, 240, 100);
        Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/Assets/app.ico"));
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 0, ResizeBorderThickness = new Thickness(7), GlassFrameThickness = new Thickness(0), CornerRadius = default, UseAeroCaptionButtons = false });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (icon, name, run) in buttons)
        {
            var b = new Button { Content = icon, Style = (Style)Application.Current.FindResource("BtnGhost"), Foreground = Brushes.White, Tag = "#33FFFFFF", FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), FontSize = 16, Padding = new Thickness(8, 6, 8, 6), ToolTip = name };
            AutomationProperties.SetName(b, name);
            b.Click += (_, _) => run();
            row.Children.Add(b);
        }
        _bar = new Popup { PlacementTarget = this, Placement = PlacementMode.Relative, AllowsTransparency = true, StaysOpen = true, Child = new Border { Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x10, 0x10, 0x14)), CornerRadius = new CornerRadius(0, 0, 10, 10), Padding = new Thickness(8, 2, 8, 2), Child = row } };
        var stage = new Grid { Background = Brushes.Black };
        stage.Children.Add(_message);
        stage.Children.Add(video);
        stage.Children.Add(_bar);
        Content = stage;
        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) back(); else if (e.ButtonState == MouseButtonState.Pressed) { _bar.IsOpen = false; DragMove(); } };
        SourceInitialized += (_, _) => (PresentationSource.FromVisual(this) as HwndSource)?.AddHook(Keep);
        _hover.Tick += (_, _) => Hover();
        Loaded += (_, _) => _hover.Start();
        Closed += (_, _) => { _hover.Stop(); _bar.IsOpen = false; };
    }

    /// <summary>Deja libre la imagen para devolverla a su página.</summary>
    public void Release() => ((Grid)Content).Children.RemoveAt(1);

    /// <summary>Se ve cuando no hay imagen.</summary>
    public void Say(string text) => _message.Text = text;

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Box box);

    /// <summary>Sitio de una ventana en unidades del monitor principal, las mismas con las que se coloca. Left y Top usan las del monitor donde está, que puede tener otra escala.</summary>
    internal static Area Spot(Window w)
    {
        var scale = System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Width / SystemParameters.PrimaryScreenWidth;
        return GetWindowRect(new WindowInteropHelper(w).Handle, out var r) ? new(r.Left / scale, r.Top / scale, w.ActualWidth, w.ActualHeight) : new(w.Left, w.Top, w.ActualWidth, w.ActualHeight);
    }

    public void Place(Area? saved)
    {
        var primary = System.Windows.Forms.Screen.PrimaryScreen!;
        var scale = primary.Bounds.Width / SystemParameters.PrimaryScreenWidth;
        var screens = System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary).Select(s => new Area(s.WorkingArea.X / scale, s.WorkingArea.Y / scale, s.WorkingArea.Width / scale, s.WorkingArea.Height / scale)).ToList();
        var main = screens[0];
        var width = Math.Clamp(saved?.Width ?? 480, MinWidth, main.Width);
        var height = width / _ratio;
        // Donde se dejó, si ese sitio sigue existiendo; si no, abajo a la derecha.
        var at = saved is { } s && screens.Any(a => s.X >= a.X - 1 && s.Y >= a.Y - 1 && s.X + width <= a.X + a.Width + 1 && s.Y + height <= a.Y + a.Height + 1) ? (s.X, s.Y) : (main.X + main.Width - width - 24, main.Y + main.Height - height - 24);
        (Left, Top, Width, Height) = (at.Item1, at.Item2, width, height);
    }

    /// <summary>Se mira dónde está el puntero: la imagen es una ventana de Windows y no avisa.</summary>
    private void Hover()
    {
        var p = Mouse.GetPosition(this);
        var over = p.X >= 0 && p.Y >= 0 && p.X < ActualWidth && p.Y < ActualHeight && (IsMouseOver || _bar.IsMouseOver);
        if (over && p != _last) _seen = DateTime.UtcNow;
        _last = p;
        var show = (over || _bar.IsMouseOver) && DateTime.UtcNow - _seen < TimeSpan.FromSeconds(2) && Mouse.LeftButton == MouseButtonState.Released;
        if (show == _bar.IsOpen) return;
        _bar.IsOpen = show;
        if (!show) return;
        _bar.Child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        (_bar.HorizontalOffset, _bar.VerticalOffset) = ((ActualWidth - _bar.Child.DesiredSize.Width) / 2, 0);
    }

    /// <summary>WM_SIZING: al estirar un lado, el otro lo sigue.</summary>
    private unsafe nint Keep(nint window, int message, nint side, nint data, ref bool handled)
    {
        if (message != 0x0214) return 0;
        ref var r = ref *(Box*)data;
        var (w, h) = (r.Right - r.Left, r.Bottom - r.Top);
        if (side is 3 or 6) r.Right = r.Left + (int)(h * _ratio); // Arriba o abajo.
        else if (side is 4 or 5) r.Top = r.Bottom - (int)(w / _ratio); // Esquinas de arriba.
        else r.Bottom = r.Top + (int)(w / _ratio);
        handled = true;
        return 1;
    }
}
