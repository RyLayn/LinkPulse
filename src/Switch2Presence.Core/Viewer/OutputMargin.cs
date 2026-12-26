namespace Switch2Presence.Core.Viewer;

/// <summary>
/// Cuántos bloques de sonido se dejan preparados en la salida. Con bloques de 10 ms basta uno, salvo que el equipo vaya justo: dos retrasos en un
/// minuto suben a dos bloques, y tras un rato sin ninguno se vuelve a uno. Cada subida alarga la espera, para no ir y venir.
/// </summary>
public sealed class OutputMargin(double periodMs)
{
    private double _lastLate = double.NegativeInfinity, _calm = 120;
    public int Periods { get; private set; } = periodMs >= 8 ? 1 : 2;

    /// <summary>Se llama en cada aviso de la salida.</summary>
    /// <param name="gapMs">Tiempo desde el aviso anterior.</param>
    /// <param name="seconds">Tiempo desde que se abrió.</param>
    /// <returns>True si cambió.</returns>
    public bool Step(double gapMs, double seconds)
    {
        if (periodMs < 8 || seconds < 1) return false;
        var before = Periods;
        if (gapMs > periodMs * 1.7)
        {
            if (Periods == 1 && seconds - _lastLate < 60) (Periods, _calm) = (2, Math.Min(_calm * 2, 1800));
            _lastLate = seconds;
        }
        else if (Periods == 2 && seconds - _lastLate > _calm) (Periods, _lastLate) = (1, double.NegativeInfinity);
        return Periods != before;
    }
}
