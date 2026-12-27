using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Switch2Presence.App;

public static class DialogFit
{
    /// <summary>En pantallas pequeñas o con mucha escala, el diálogo no pasa de la zona útil y su contenido se desplaza.</summary>
    public static void FitToScreen(this Window w)
    {
        w.MaxHeight = SystemParameters.WorkArea.Height - 12;
        w.MaxWidth = SystemParameters.WorkArea.Width - 12;
        // El diálogo crece con el tamaño de texto elegido.
        if (ThemeManager.Zoom != 1 && w.Content is FrameworkElement inside)
        {
            if (!double.IsNaN(w.Width)) w.Width = Math.Min(w.Width * ThemeManager.Zoom, w.MaxWidth);
            inside.LayoutTransform = new ScaleTransform(ThemeManager.Zoom, ThemeManager.Zoom);
        }
        var content = (UIElement)w.Content;
        w.Content = null;
        w.Content = new System.Windows.Controls.ScrollViewer { VerticalScrollBarVisibility = System.Windows.Controls.ScrollBarVisibility.Auto, Focusable = false, Content = content };
    }
}

/// <summary>Animaciones cortas de posición, tamaño y opacidad: las resuelve la tarjeta gráfica. Se apagan en Configuración o si Windows las tiene desactivadas.</summary>
public static class Motion
{
    private static readonly IEasingFunction Out = Frozen(new CubicEase { EasingMode = EasingMode.EaseOut });
    private static readonly IEasingFunction Back = Frozen(new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 });

    public static bool Enabled => App.Host.Settings.Current.Animations && SystemParameters.ClientAreaAnimation && RenderCapability.Tier > 0;

    /// <summary>Ritmo elegido: alarga o acorta todas las animaciones por igual.</summary>
    private static TimeSpan Ms(double ms) => TimeSpan.FromMilliseconds(ms * (App.Host.Settings.Current.Pace switch { Core.Appearance.Pace.Calm => 1.6, Core.Appearance.Pace.Fast => 0.6, _ => 1 }));

    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached("Lift", typeof(double), typeof(Motion), new PropertyMetadata(0.0, OnLift));
    public static void SetLift(DependencyObject o, double value) => o.SetValue(LiftProperty, value);
    public static double GetLift(DependencyObject o) => (double)o.GetValue(LiftProperty);

    /// <summary>El control crece un poco al señalarlo y se hunde al pulsarlo.</summary>
    private static void OnLift(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not FrameworkElement f || (double)e.OldValue != 0) return;
        f.MouseEnter += (_, _) => Scale(f, GetLift(f), 140);
        f.MouseLeave += (_, _) => Scale(f, 1, 160);
        f.PreviewMouseLeftButtonDown += (_, _) => Scale(f, 0.97, 80);
        f.PreviewMouseLeftButtonUp += (_, _) => Scale(f, f.IsMouseOver ? GetLift(f) : 1, 140);
    }

    private static void Scale(FrameworkElement f, double to, int ms)
    {
        var t = Transform<ScaleTransform>(f);
        if (!Enabled) { t.BeginAnimation(ScaleTransform.ScaleXProperty, null); t.BeginAnimation(ScaleTransform.ScaleYProperty, null); return; }
        var a = To(to, ms, Out);
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>Aparece desplazándose unos píxeles.</summary>
    public static void Enter(FrameworkElement f, double fromY = 14, int delay = 0)
    {
        if (!Enabled) return;
        f.BeginAnimation(UIElement.OpacityProperty, Late(0, 1, 200, delay));
        Transform<TranslateTransform>(f).BeginAnimation(TranslateTransform.YProperty, Late(fromY, 0, 260, delay));
    }

    /// <summary>Los elementos de una lista entran uno tras otro.</summary>
    public static void Cascade(System.Windows.Controls.ItemsControl list, double fromY = 18, int delay = 0, int step = 28, int from = 0, int count = int.MaxValue)
    {
        if (!Enabled) return;
        void Start()
        {
            for (int i = from, n = 0; i < list.Items.Count && i - from < count && n < 24; i++)
                if (list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement f) Enter(f, fromY, delay + step * n++);
        }
        // Ya a la vista: se prepara antes de pintarla, para que no asome un instante.
        if (list.IsLoaded) { list.UpdateLayout(); Start(); }
        else list.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, Start);
    }

    public static void Fade(FrameworkElement f, double from = 0, int ms = 180) { if (Enabled) f.BeginAnimation(UIElement.OpacityProperty, From(from, 1, ms, Out)); }

    /// <summary>Se apaga justo antes de quitarlo de una lista.</summary>
    public static void Leave(FrameworkElement f) { if (Enabled) f.BeginAnimation(UIElement.OpacityProperty, From(1, 0, 160, Out)); }

    /// <summary>Gira de un ángulo a otro. El final ya lo pone el enlace de datos.</summary>
    public static void Turn(FrameworkElement f, double from, double to) { if (Enabled && f.RenderTransform is RotateTransform { IsFrozen: false } t) t.BeginAnimation(RotateTransform.AngleProperty, From(from, to, 220, Out)); }

    /// <summary>Salto suave para lo que acaba de cambiar.</summary>
    public static void Pop(FrameworkElement f)
    {
        if (!Enabled) return;
        var t = Transform<ScaleTransform>(f);
        var a = From(0.9, 1, 380, Back);
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
        f.BeginAnimation(UIElement.OpacityProperty, From(0.3, 1, 220, Out));
    }

    /// <summary>Se acomoda en su sitio sin apagarse: lo nuevo se ve desde el primer momento.</summary>
    public static void Settle(FrameworkElement f)
    {
        if (!Enabled) return;
        var t = Transform<ScaleTransform>(f);
        var a = From(0.97, 1, 260, Out);
        t.BeginAnimation(ScaleTransform.ScaleXProperty, a);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, a);
    }

    /// <summary>Una barra crece desde su base.</summary>
    public static void Grow(FrameworkElement f, int delay)
    {
        if (!Enabled) return;
        var t = Transform<ScaleTransform>(f);
        f.RenderTransformOrigin = new Point(0.5, 1);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, Late(0, 1, 320, delay));
    }

    /// <summary>Una barra de progreso avanza sin saltos.</summary>
    public static void Fill(ScaleTransform bar, double to)
    {
        if (Enabled && to > bar.ScaleX) { bar.BeginAnimation(ScaleTransform.ScaleXProperty, To(to, 300, Out)); return; }
        bar.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        bar.ScaleX = to;
    }

    public static void SlideTo(FrameworkElement f, double y)
    {
        var t = Transform<TranslateTransform>(f);
        if (Enabled && f.Opacity > 0) { t.BeginAnimation(TranslateTransform.YProperty, To(y, 240, Out)); return; }
        t.BeginAnimation(TranslateTransform.YProperty, null);
        t.Y = y;
        f.Opacity = 1;
    }

    /// <summary>Latido único del punto «jugando». Lo lanza el reloj cada dos segundos; no hay animaciones permanentes.</summary>
    public static void Beat(FrameworkElement ring)
    {
        if (!Enabled) { ring.Opacity = 0; return; }
        var t = Transform<ScaleTransform>(ring);
        var grow = From(1, 2.6, 900, Out);
        Timeline.SetDesiredFrameRate(grow, 30);
        var fade = From(0.7, 0, 900, Out);
        Timeline.SetDesiredFrameRate(fade, 30);
        t.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        t.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        ring.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    public static readonly DependencyProperty ShineProperty = DependencyProperty.RegisterAttached("Shine", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnShine));
    public static void SetShine(DependencyObject o, bool value) => o.SetValue(ShineProperty, value);
    public static bool GetShine(DependencyObject o) => (bool)o.GetValue(ShineProperty);

    /// <summary>Un destello cruza el botón al señalarlo.</summary>
    private static void OnShine(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not System.Windows.Controls.Button b) return;
        b.MouseEnter += (_, _) =>
        {
            if (Enabled && b.Template?.FindName("shine", b) is FrameworkElement shine) Transform<TranslateTransform>(shine).BeginAnimation(TranslateTransform.XProperty, From(0, b.ActualWidth + 140, 700, Out));
        };
    }

    /// <summary>Se enciende y se apaga unas pocas veces, como una señal que viaja.</summary>
    public static void Wave(FrameworkElement f, int delay, int times)
    {
        if (!Enabled) { f.Opacity = 1; return; }
        f.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.35, 1, Ms(420)) { AutoReverse = true, RepeatBehavior = new RepeatBehavior(times), BeginTime = Ms(delay) });
    }

    /// <summary>Dibuja una línea de principio a fin.</summary>
    public static void Draw(System.Windows.Shapes.Path p, double length, int delay)
    {
        if (!Enabled) return;
        var units = length / p.StrokeThickness;
        p.StrokeDashArray = [units, units];
        p.BeginAnimation(System.Windows.Shapes.Shape.StrokeDashOffsetProperty, new DoubleAnimation(units, 0, Ms(420)) { EasingFunction = Out, BeginTime = Ms(delay), FillBehavior = FillBehavior.HoldEnd });
        p.StrokeDashOffset = units;
    }

    /// <summary>Barra de carga: se desliza mientras se espera y desaparece al terminar.</summary>
    public static void Slide(FrameworkElement bar, bool on, double width)
    {
        bar.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        Transform<TranslateTransform>(bar).BeginAnimation(TranslateTransform.XProperty,
            on && Enabled ? new DoubleAnimation(-180, width, Ms(1300)) { RepeatBehavior = RepeatBehavior.Forever } : null);
    }

    private static T Transform<T>(FrameworkElement f) where T : Transform, new()
    {
        if (f.RenderTransform is not TransformGroup { IsFrozen: false } g)
        {
            f.RenderTransformOrigin = new Point(0.5, 0.5);
            f.RenderTransform = g = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        }
        return g.Children.OfType<T>().First();
    }

    private static DoubleAnimation To(double to, int ms, IEasingFunction ease) => new(to, Ms(ms)) { EasingFunction = ease };
    // FillBehavior.Stop: al terminar manda el valor normal y no queda ningún reloj vivo.
    private static DoubleAnimation From(double from, double to, int ms, IEasingFunction ease) =>
        new(from, to, Ms(ms)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
    /// <summary>Durante la espera mantiene el valor inicial: con BeginTime se vería el elemento, desaparecería y volvería a entrar.</summary>
    private static DoubleAnimationUsingKeyFrames Late(double from, double to, int ms, int delay) => new()
    {
        FillBehavior = FillBehavior.Stop,
        KeyFrames = { new DiscreteDoubleKeyFrame(from, TimeSpan.Zero), new DiscreteDoubleKeyFrame(from, Ms(delay)), new EasingDoubleKeyFrame(to, Ms(delay + ms), Out) }
    };
    private static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }
}
