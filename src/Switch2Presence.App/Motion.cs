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
        f.BeginAnimation(UIElement.OpacityProperty, From(0, 1, 200, Out, delay));
        Transform<TranslateTransform>(f).BeginAnimation(TranslateTransform.YProperty, From(fromY, 0, 260, Out, delay));
    }

    public static void Fade(FrameworkElement f, double from = 0, int ms = 180) { if (Enabled) f.BeginAnimation(UIElement.OpacityProperty, From(from, 1, ms, Out)); }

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

    private static T Transform<T>(FrameworkElement f) where T : Transform, new()
    {
        if (f.RenderTransform is not TransformGroup { IsFrozen: false } g)
        {
            f.RenderTransformOrigin = new Point(0.5, 0.5);
            f.RenderTransform = g = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } };
        }
        return g.Children.OfType<T>().First();
    }

    private static DoubleAnimation To(double to, int ms, IEasingFunction ease) => new(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease };
    // FillBehavior.Stop: al terminar manda el valor normal y no queda ningún reloj vivo.
    private static DoubleAnimation From(double from, double to, int ms, IEasingFunction ease, int delay = 0) =>
        new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(delay), FillBehavior = FillBehavior.Stop };
    private static IEasingFunction Frozen(EasingFunctionBase e) { e.Freeze(); return e; }
}
