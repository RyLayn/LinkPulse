using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.Diagnostics;

/// <summary>Compara el color medio por zonas de cada modo con el del primero. Necesita que la consola esté en una pantalla quieta. No guarda ninguna imagen.</summary>
internal sealed class ColorCheck(ConsoleViewer viewer, SettingsStore settings)
{
    private const int Columns = 32, Rows = 18;
    private double[]? _first;
    /// <summary>Diferencia, de 0 a 255, a partir de la cual se nota a simple vista en el conjunto de la imagen.</summary>
    private const double Visible = 4;

    public async Task<string> StepAsync()
    {
        try
        {
            var now = await ZonesAsync();
            if (_first is null)
            {
                if (now.Max() - now.Min() < 40) return "la imagen es casi toda del mismo color: repite la prueba con un juego en pantalla";
                _first = now;
                return "es la referencia";
            }
            var gap = Gap(now, _first);
            if (gap < Visible) return $"igual que la referencia (diferencia {gap:0.0} de 255)";
            await Task.Delay(700);
            if (Gap(await ZonesAsync(), now) > Visible / 2) return "la imagen se mueve y no se puede comparar: repite la prueba con el juego en pausa";

            // Sale distinto: se prueba cada ajuste para saber cuál lo iguala.
            var tries = new List<(double Gap, string Name)>();
            foreach (var matrix in new[] { ColorMatrix.Bt709, ColorMatrix.Bt601, ColorMatrix.Hdr10 })
                foreach (var range in new[] { ColorRange.Limited, ColorRange.Full })
                {
                    Set(range, matrix);
                    await Task.Delay(200);
                    tries.Add((Gap(await ZonesAsync(), _first), $"{(matrix switch { ColorMatrix.Bt709 => "BT.709", ColorMatrix.Bt601 => "BT.601", _ => "HDR10" })} con niveles {(range == ColorRange.Full ? "completos" : "limitados")}"));
                }
            var best = tries.MinBy(t => t.Gap);
            return $"DISTINTO de la referencia (diferencia {gap:0.0} de 255). Lo más parecido: {best.Name} ({best.Gap:0.0}). Todos: {string.Join("; ", tries.Select(t => $"{t.Name} {t.Gap:0.0}"))}";
        }
        catch (Exception ex) when (ex is TimeoutException or InvalidOperationException or OperationCanceledException) { return "no se pudo leer la imagen: " + ex.Message; }
        finally { Set(ColorRange.Auto, ColorMatrix.Auto); }
    }

    private void Set(ColorRange range, ColorMatrix matrix) { settings.Update(s => (s.ViewerRange, s.ViewerMatrix) = (range, matrix)); viewer.Apply(); }

    /// <summary>La media de rojo, verde y azul de cada zona: así no importan la resolución ni los detalles finos.</summary>
    private async Task<double[]> ZonesAsync()
    {
        var shot = await viewer.ShotAsync(640, 360);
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
