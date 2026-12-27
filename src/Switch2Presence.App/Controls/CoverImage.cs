using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App.Controls;

/// <summary>Muestra una portada de la caché, o el nombre del juego si no hay imagen. Decodifica al tamaño que se ve.</summary>
public sealed class CoverImage : Border
{
    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(nameof(Url), typeof(string), typeof(CoverImage), new PropertyMetadata(null, Reload));
    public static readonly DependencyProperty AltUrlProperty = DependencyProperty.Register(nameof(AltUrl), typeof(string), typeof(CoverImage), new PropertyMetadata(null, Reload));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(CoverImage), new PropertyMetadata("", (d, e) => ((CoverImage)d)._fallback.Text = (string?)e.NewValue ?? ""));

    // Referencias débiles: acelera el desplazamiento sin retener memoria cuando la ventana se cierra.
    private static readonly Dictionary<string, WeakReference<BitmapSource>> Decoded = [];
    private readonly TextBlock _fallback = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10), FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis };
    private int _version;
    private bool _queued;

    public CoverImage()
    {
        CornerRadius = new CornerRadius(8);
        SetResourceReference(BackgroundProperty, "Raised");
        _fallback.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Child = _fallback;
    }

    public string? Url { get => (string?)GetValue(UrlProperty); set => SetValue(UrlProperty, value); }
    public string? AltUrl { get => (string?)GetValue(AltUrlProperty); set => SetValue(AltUrlProperty, value); }
    public string? Title { get => (string?)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public int DecodeWidth { get; set; } = 240;

    private static void Reload(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var c = (CoverImage)d;
        c._version++;
        if (c.Url is { } url && Decoded.TryGetValue($"{c.DecodeWidth}|{url}", out var weak) && weak.TryGetTarget(out var ready)) { c.Show(ready); return; } // Ya preparada: sin pasar por el recuadro vacío.
        c.Show(null);
        if (c._queued) return;
        // Agrupa los cambios de Url y AltUrl y da prioridad al desplazamiento.
        c._queued = true;
        c.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, async () => { c._queued = false; await c.LoadAsync(); });
    }

    private async Task LoadAsync()
    {
        var version = _version;
        try
        {
            foreach (var url in new[] { Url, AltUrl })
            {
                if (string.IsNullOrEmpty(url)) continue;
                var key = $"{DecodeWidth}|{url}";
                if (Decoded.TryGetValue(key, out var weak) && weak.TryGetTarget(out var ready)) { if (version == _version) Show(ready); return; }
                var file = await App.Host.Covers.GetAsync(url);
                if (version != _version) return;
                if (file is null) continue;
                var width = DecodeWidth;
                var image = await Task.Run(() => Decode(file, width));
                if (version != _version) return;
                if (image is null) continue;
                if (Decoded.Count > 600)
                    foreach (var dead in Decoded.Where(p => !p.Value.TryGetTarget(out _)).Select(p => p.Key).ToList()) Decoded.Remove(dead);
                Decoded[key] = new(image);
                Show(image);
                Motion.Fade(this, 0.2);
                return;
            }
        }
        catch (Exception ex) { Log.Error("Mostrar portada", ex); }
    }

    private void Show(BitmapSource? image)
    {
        Child = image is null ? _fallback : null;
        if (image is null) SetResourceReference(BackgroundProperty, "Raised");
        else Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
    }

    private static BitmapSource? Decode(string file, int width)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            b.DecodePixelWidth = width;
            b.UriSource = new Uri(file);
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            Log.Warn($"Windows no puede mostrar {Path.GetFileName(file)}: {ex.Message}");
            return null;
        }
    }
}
