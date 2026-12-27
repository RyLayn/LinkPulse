using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.Diagnostics;

/// <summary>
/// Compara el color medio por zonas de cada modo con el de los anteriores y mide qué niveles de negro llegan de verdad.
/// Si la imagen cambia entre un modo y otro, lo dice en vez de culpar al color. No guarda ninguna imagen.
/// </summary>
internal sealed class ColorCheck(ConsoleViewer viewer, SettingsStore settings)
{
    private const int Columns = 32, Rows = 18;
    private readonly List<(string Mode, double[] Zones)> _seen = [];
    /// <summary>Diferencia, de 0 a 255, a partir de la cual se nota a simple vista en el conjunto de la imagen.</summary>
    private const double Visible = 4;

    public async Task<string> StepAsync(string mode)
    {
        try
        {
            var before = Zones(await viewer.ShotAsync(640, 360));
            await Task.Delay(500);
            var now = Zones(await viewer.ShotAsync(640, 360));
            if (now.Max() - now.Min() < 40) return "la imagen es casi toda del mismo color: repite la prueba con un juego en pantalla";
            if (Gap(before, now) > Visible / 2) return "la imagen se mueve y no se puede comparar: repite la prueba con el juego en pausa";
            Set(ColorRange.Full, ColorMatrix.Bt709);
            await Task.Delay(200);
            var levels = Levels(await viewer.ShotAsync(640, 360));
            if (_seen.Count == 0) { _seen.Add((mode, now)); return "es la referencia. " + Explain(levels); }
            var near = _seen.Select(s => (s.Mode, Gap: Gap(now, s.Zones))).MinBy(s => s.Gap);
            if (near.Gap < Visible) return $"igual que {near.Mode} (diferencia {near.Gap:0.0} de 255), con los mismos niveles. Llega de {levels.Dark} a {levels.Light}";

            // Sale distinto: se prueba cada ajuste. Si ninguno lo iguala, lo que ha cambiado es la imagen de la consola.
            var tries = new List<(double Gap, string Text)>();
            foreach (var matrix in new[] { ColorMatrix.Bt709, ColorMatrix.Bt601, ColorMatrix.Hdr10 })
                foreach (var range in new[] { ColorRange.Limited, ColorRange.Full })
                {
                    Set(range, matrix);
                    await Task.Delay(200);
                    var zones = Zones(await viewer.ShotAsync(640, 360));
                    var best = _seen.Select(s => (s.Mode, Gap: Gap(zones, s.Zones))).MinBy(s => s.Gap);
                    tries.Add((best.Gap, $"{matrix switch { ColorMatrix.Bt709 => "BT.709", ColorMatrix.Bt601 => "BT.601", _ => "HDR10" }} con niveles {(range == ColorRange.Full ? "completos" : "limitados")} lo deja como {best.Mode} ({best.Gap:0.0})"));
                }
            var closest = tries.MinBy(t => t.Gap);
            if (closest.Gap < Visible && closest.Gap < near.Gap / 2) return $"DISTINTO de {near.Mode} (diferencia {near.Gap:0.0} de 255). {closest.Text}. Llega de {levels.Dark} a {levels.Light}";
            _seen.Add((mode, now));
            return "la imagen de la consola ha cambiado desde el modo anterior: se toma como referencia nueva. " + Explain(levels);
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or OperationCanceledException) { return "no se pudo leer la imagen: " + ex.Message; }
        finally { Set(ColorRange.Auto, ColorMatrix.Auto); }
    }

    private void Set(ColorRange range, ColorMatrix matrix) { settings.Update(s => (s.ViewerRange, s.ViewerMatrix) = (range, matrix)); viewer.Apply(); }

    /// <summary>La compresión y el escalado crean puntos algo más oscuros y más claros de lo normal: solo se afirma lo que queda claro.</summary>
    private static string Explain((int Dark, int Light) l) => $"Llega de {l.Dark} a {l.Light}: {(l.Dark <= 4 || l.Light >= 251 ? "niveles completos" : l.Dark is >= 13 and < 40 && l.Light is > 200 and <= 238 ? "niveles limitados" : "no basta para saber los niveles")}";

    /// <summary>Con niveles limitados, el negro llega como 16 y el blanco como 235; con completos, como 0 y 255.</summary>
    private static (int Dark, int Light) Levels(Shot shot)
    {
        var count = new int[256];
        for (var i = 0; i < shot.Width * shot.Height; i++) count[(int)Math.Round(0.0722 * shot.Pixels[i * 4] + 0.7152 * shot.Pixels[i * 4 + 1] + 0.2126 * shot.Pixels[i * 4 + 2])]++;
        int At(double part) { long sum = 0, want = (long)(shot.Width * shot.Height * part); for (var v = 0; v < 256; v++) if ((sum += count[v]) > want) return v; return 255; }
        return (At(0.0005), At(0.9995));
    }

    /// <summary>La media de rojo, verde y azul de cada zona: así no importan la resolución ni los detalles finos.</summary>
    private static double[] Zones(Shot shot)
    {
        var (sum, count) = (new double[Columns * Rows * 3], new int[Columns * Rows]);
        for (var y = 0; y < shot.Height; y++)
            for (var x = 0; x < shot.Width; x++)
            {
                var zone = y * Rows / shot.Height * Columns + x * Columns / shot.Width;
                count[zone]++;
                for (var c = 0; c < 3; c++) sum[zone * 3 + c] += shot.Pixels[(y * shot.Width + x) * 4 + c];
            }
        for (var i = 0; i < sum.Length; i++) sum[i] /= Math.Max(1, count[i / 3]);
        return sum;
    }

    private static double Gap(double[] a, double[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Average();
}
