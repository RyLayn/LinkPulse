namespace Switch2Presence.Core.Viewer;

/// <summary>Detecta que el equipo no da abasto: cinco segundos seguidos perdiendo fotogramas o acumulando retraso. Que lleguen menos no cuenta, porque puede ser la consola.</summary>
public sealed class LoadGuard
{
    private long _skipped, _drawn;
    private int _slow;

    /// <summary>Se llama una vez por segundo con los totales.</summary>
    /// <param name="delayMs">Retraso de la imagen, o 0 si la capturadora no permite medirlo.</param>
    public bool Step(long skipped, long drawn, double delayMs)
    {
        var (lost, shown) = (skipped - _skipped, drawn - _drawn);
        (_skipped, _drawn) = (skipped, drawn);
        // Sin dibujar nada, la página está oculta: no dice nada del equipo.
        _slow = shown > 0 && (lost > (lost + shown) * 0.25 || delayMs > 40) ? _slow + 1 : 0;
        if (_slow < 5) return false;
        _slow = 0;
        return true;
    }
}
