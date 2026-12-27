using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App.Controls;

/// <summary>Muestra una portada de la caché, o el nombre del juego si no hay imagen. Decodifica al tamaño que se ve.</summary>
public sealed class CoverImage : Border
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(nameof(Url), typeof(string), typeof(CoverImage), new PropertyMetadata(null, Reload));
    public static readonly DependencyProperty AltUrlProperty = DependencyProperty.Register(nameof(AltUrl), typeof(string), typeof(CoverImage), new PropertyMetadata(null, Reload));
    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.Register(nameof(DecodeWidth), typeof(int), typeof(CoverImage), new PropertyMetadata(240, Reload));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(CoverImage), new PropertyMetadata("", (d, e) => ((CoverImage)d)._fallback.Text = (string?)e.NewValue ?? ""));

    private readonly TextBlock _fallback = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    private volatile int _version;
    private bool _queued;

    public CoverImage()
    {
        SetResourceReference(CornerRadiusProperty, "R8");
        SetResourceReference(BackgroundProperty, "Raised");
        _fallback.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Child = _fallback;
    }

    public string? Url { get => (string?)GetValue(UrlProperty); set => SetValue(UrlProperty, value); }
    public string? AltUrl { get => (string?)GetValue(AltUrlProperty); set => SetValue(AltUrlProperty, value); }
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    /// <summary>Píxeles del lado corto. Al ampliarlo se vuelve a leer del disco.</summary>
    public int DecodeWidth { get => (int)GetValue(DecodeWidthProperty); set => SetValue(DecodeWidthProperty, value); }

    private static void Reload(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (CoverImage)d;
        c._version++;
        if (CoverLoader.Find(c.Url, c.AltUrl, c.DecodeWidth) is { } ready) { c.Show(ready.Image); if (!ready.Alternate) return; } // Ya preparada: sin pasar por el recuadro vacío.
        else if (e.Property != DecodeWidthProperty) c.Show(null);
        if (c._queued) return;
        c._queued = true; // Url y AltUrl cambian una detrás de otra: se pide cuando están las dos.
        c.Dispatcher.BeginInvoke(DispatcherPriority.DataBind, () => { c._queued = false; _ = c.LoadAsync(); });
    }

    private async Task LoadAsync()
    {
        var (version, url, alt, width) = (_version, Url, AltUrl, DecodeWidth);
        try
        {
            if (CoverLoader.Find(url, alt, width) is { } ready) { Show(ready.Image); if (ready.Alternate) await PreferMainAsync(version, url!, alt, width); return; }
            if (string.IsNullOrEmpty(url) && string.IsNullOrEmpty(alt)) { ShowName(); return; }
            var asked = Environment.TickCount64;
            var image = await CoverLoader.LoadAsync(url, alt, width, () => version == _version);
            if (version != _version) return;
            if (image is null)
            {
                ShowName();
                // Primero la principal; la otra, solo si esa no existe.
                foreach (var one in new[] { url, alt })
                {
                    if (string.IsNullOrEmpty(one)) continue;
                    var file = await App.Host.Covers.GetAsync(one);
                    if (version != _version) return;
                    if (file is null) continue;
                    image = await CoverLoader.LoadAsync(url, alt, width, () => version == _version);
                    if (version != _version) return;
                    if (image is not null) break;
                }
                if (image is null) return;
            }
            Show(image.Image);
            if (Environment.TickCount64 - asked > 150) Motion.Fade(this, 0.2); // Lo que llega enseguida no parpadea.
            if (image.Alternate) await PreferMainAsync(version, url!, alt, width);
        }
        catch (Exception ex) { Log.Error("Mostrar portada", ex); }
    }

    /// <summary>Mientras tanto se ve la alternativa, que suele ser apaisada. Si la principal no existe, la caché lo recuerda y no insiste.</summary>
    private async Task PreferMainAsync(int version, string url, string? alt, int width)
    {
        if (await App.Host.Covers.GetAsync(url) is null) return;
        CoverLoader.Forget(url, alt, width);
        if (version == _version && await CoverLoader.LoadAsync(url, alt, width, () => version == _version) is { } main && version == _version) Show(main.Image);
    }

    private void Show(BitmapSource? image)
    {
        Child = null;
        if (image is null) SetResourceReference(BackgroundProperty, "Raised");
        else Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    /// <summary>El nombre del juego en el hueco. Solo si la imagen falta o hay que descargarla: por un instante sería un parpadeo.</summary>
    private void ShowName() { SetResourceReference(BackgroundProperty, "Raised"); Child = _fallback; }
}
