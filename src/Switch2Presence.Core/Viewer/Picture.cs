using Switch2Presence.Core.Capture;

namespace Switch2Presence.Core.Viewer;

/// <summary>Ajustes de imagen, de -100 a 100 salvo la nitidez, de 0 a 100. Con todo a cero la imagen no se altera.</summary>
public sealed record Picture(int Brightness = 0, int Contrast = 0, int Saturation = 0, int Gamma = 0, int Hue = 0, int Sharpness = 0)
{
    public Picture Clean() => new(Fit(Brightness), Fit(Contrast), Fit(Saturation), Fit(Gamma), Fit(Hue), Math.Clamp(Sharpness, 0, 100));
    private static int Fit(int v) => Math.Clamp(v, -100, 100);
}

public enum ColorRange { Auto, Limited, Full }
public enum ColorMatrix { Auto, Bt709, Bt601, Hdr10 }

/// <summary>Cómo están colocados los bytes de un fotograma sin comprimir.</summary>
public enum PixelLayout { Nv12, Yuy2, Bgra, Uyvy, I420, Yv12, P010 }

/// <summary>Elige el formato de vídeo de la capturadora.</summary>
public static class ViewerFormats
{
    /// <summary>Colocación de los bytes de cada formato sin comprimir, o null si hay que convertirlo antes.</summary>
    public static PixelLayout? Layout(string name) => name switch
    {
        "NV12" => PixelLayout.Nv12, "YUY2" => PixelLayout.Yuy2, "RGB32" or "ARGB32" => PixelLayout.Bgra,
        "UYVY" or "HDYC" => PixelLayout.Uyvy, "I420" or "IYUV" => PixelLayout.I420, "YV12" => PixelLayout.Yv12, "P010" => PixelLayout.P010, _ => null
    };

    /// <summary>Los que se pueden mostrar. MJPEG se descomprime con el decodificador de Windows.</summary>
    public static bool Usable(VideoFormat f) => f is { Width: >= 320, Height: >= 200, Fps: >= 20 } && (f.Name == "MJPEG" || Layout(f.Name) is not null);

    /// <summary>Capturadoras que en algunos modos anuncian niveles completos y mandan los mismos limitados que en los demás: con lo que dicen, el negro sale gris.</summary>
    public static bool LimitedOnly(string path) => path.Contains("vid_3188&pid_1000", StringComparison.OrdinalIgnoreCase); // UGREEN 25173, medido el 26-12-2026.

    /// <summary>Clave estable: la posición en la lista puede cambiar entre conexiones.</summary>
    public static string Key(VideoFormat f) => f.ToString();

    /// <summary>A igualdad de tamaño y velocidad, primero lo que cuesta menos mostrar.</summary>
    private static int Rank(VideoFormat f) => Layout(f.Name) switch { PixelLayout.Nv12 => 0, /* Ocupa un 25 % menos que YUY2, así que cruza antes el USB. */ PixelLayout.Yuy2 => 1, PixelLayout.Uyvy => 1, PixelLayout.I420 or PixelLayout.Yv12 => 2, PixelLayout.Bgra => 3, PixelLayout.P010 => 5, _ => 4 };

    public static IReadOnlyList<VideoFormat> List(IEnumerable<VideoFormat> all) =>
        [.. all.Where(Usable).DistinctBy(Key).OrderByDescending(f => (long)f.Width * f.Height).ThenByDescending(f => f.Fps).ThenBy(Rank)];

    /// <summary>Lo que Switch 2 puede enviar desde el dock, según Nintendo: los 120 Hz solo a 1080p y 1440p, y 4K a 60.</summary>
    public static readonly IReadOnlyList<(string Name, int Width, int Height, int Fps)> Dock =
        [("4K", 3840, 2160, 60), ("1440p", 2560, 1440, 120), ("1440p", 2560, 1440, 60), ("1080p", 1920, 1080, 120), ("1080p", 1920, 1080, 60), ("720p", 1280, 720, 60)];

    /// <summary>Una línea de la lista. <c>Format</c> es null si la capturadora no da ese modo; <c>Main</c>, si es de los que usa Switch 2.</summary>
    public readonly record struct Entry(string Name, VideoFormat? Format, bool Main);

    /// <summary>La lista para elegir: primero los modos de Switch 2, también en HDR si los hay, y después lo demás que ofrezca la capturadora.</summary>
    public static IReadOnlyList<Entry> Menu(IReadOnlyList<VideoFormat> formats)
    {
        List<Entry> main = [], hdr = [];
        foreach (var (name, w, h, fps) in Dock)
        {
            var same = formats.Where(f => f.Width == w && f.Height == h && Math.Abs(f.Fps - fps) < 1).ToList();
            var exact = same.Where(f => f.Name != "P010").OrderBy(Rank).FirstOrDefault();
            // Algunas pasan de 60 a 144 Hz: ese modo recoge también los 120 de la consola.
            var above = exact ?? formats.Where(f => f.Width == w && f.Height == h && f.Fps > fps && f.Fps <= fps * 1.25 && f.Name != "P010").OrderBy(f => f.Fps)
                // Por encima de 4K a 60, sin comprimir no cabe por el USB: una UGREEN 25173 da 58 de 144 así y 142 comprimido.
                .ThenByDescending(f => f.Name == "MJPEG" && Load(f) > 3840.0 * 2160 * 60.5).ThenBy(Rank).FirstOrDefault();
            main.Add(new(Tf($"{name} a {fps} Hz") + (exact is null && above is not null ? Tf($" (modo de {above.Fps:0})") : ""), above, true));
            if (same.FirstOrDefault(f => f.Name == "P010") is { } high) hdr.Add(new(Tf($"{name} a {fps} Hz, 10 bits (HDR)"), high, true));
        }
        main.AddRange(hdr);
        var used = main.Select(m => m.Format).ToHashSet();
        return [.. main, .. formats.Where(f => !used.Contains(f)).Select(f => new Entry(Tf($"{Size(f)} a {f.Fps:0.##} Hz, {f.Name switch { "MJPEG" => Tr("comprimida"), "P010" => Tr("10 bits (HDR)"), _ => f.Name }}"), f, false))];
    }

    private static string Size(VideoFormat f) => (f.Width, f.Height) switch { (3840, 2160) => "4K", (2560, 1440) => "1440p", (1920, 1080) => "1080p", (1280, 720) => "720p", var (w, h) => $"{w}×{h}" };

    /// <summary>¿Es el modo pedido? La altura descomprimida puede llevar unas líneas de relleno, y no todos los controladores indican la velocidad.</summary>
    public static bool Same(VideoFormat f, int width, int height, double fps) => Math.Abs(width - f.Width) < 32 && Math.Abs(height - f.Height) < 32 && (fps <= 0 || Math.Abs(fps - f.Fps) < 1);
    /// <summary>El mismo modo sin comprimir, si la capturadora lo ofrece.</summary>
    public static VideoFormat? Direct(VideoFormat f, IEnumerable<VideoFormat> all) => all.Where(x => x.Name != "P010" && Layout(x.Name) is not null && Same(f, x.Width, x.Height, x.Fps)).OrderBy(Rank).FirstOrDefault();
    /// <summary>El mismo modo comprimido, si <paramref name="f"/> va sin comprimir y la capturadora lo ofrece.</summary>
    public static VideoFormat? Compressed(VideoFormat f, IEnumerable<VideoFormat> all) => f.Name == "MJPEG" ? null : all.FirstOrDefault(x => x.Name == "MJPEG" && x.Width == f.Width && x.Height == f.Height && Math.Abs(x.Fps - f.Fps) < 1);

    /// <summary>Valor de ajustes para elegir solo dando prioridad a la resolución. Vacío = prioridad a las imágenes por segundo.</summary>
    public const string Detail = "detalle";
    public static bool Automatic(string? wanted) => string.IsNullOrEmpty(wanted) || wanted == Detail;
    /// <summary>1080p a 60: lo que el procesador descomprime con holgura.</summary>
    public const double SoftwareLimit = 1920.0 * 1080 * 61;
    /// <summary>Puntos por segundo: lo que de verdad cuesta mover un formato.</summary>
    public static double Load(VideoFormat f) => (double)f.Width * f.Height * f.Fps;

    /// <summary>
    /// Lo elegido por el usuario si existe. Si no, lo máximo que da Switch 2 en el dock: hasta 120 imágenes por segundo y, a igualdad, hasta 4K;
    /// con <see cref="Detail"/>, primero la resolución. Sin comprimir si se puede. El HDR solo se usa si se elige, porque no se sabe si la consola lo envía.
    /// </summary>
    /// <param name="limit">Puntos por segundo que aguanta este equipo.</param>
    /// <param name="packed">Lo mismo, pero solo para el vídeo comprimido: sin la gráfica, lo descomprime el procesador.</param>
    public static VideoFormat? Choose(IEnumerable<VideoFormat> all, string? wanted, double limit = double.MaxValue, double packed = double.MaxValue)
    {
        var list = List(all);
        return list.FirstOrDefault(f => Key(f) == wanted)
            ?? list.OrderBy(f => f.Name == "P010").ThenByDescending(f => Load(f) <= (f.Name == "MJPEG" ? Math.Min(limit, packed) : limit)).ThenByDescending(f => f.Fps >= 49)
                .ThenByDescending(f => f is { Width: <= 4096, Height: <= 2304, Fps: <= 121 })
                .ThenByDescending(f => wanted == Detail ? 0 : f.Fps >= 100 ? 1 : 0)
                .ThenByDescending(f => (long)f.Width * f.Height).ThenByDescending(f => f.Fps).ThenBy(Rank).FirstOrDefault();
    }
}
