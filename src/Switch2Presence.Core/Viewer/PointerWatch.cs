namespace Switch2Presence.Core.Viewer;

/// <summary>
/// Decide cuándo se ven la barra y el puntero a pantalla completa. La barra sale solo al llevar el ratón arriba
/// y se va a los dos segundos de no moverlo, aunque quede encima.
/// </summary>
public sealed class PointerWatch
{
    public const int HideMs = 2000;
    private int _x, _y;
    private long _moved;

    public bool Bar { get; private set; }
    public bool Pointer { get; private set; }

    /// <summary>Al entrar, la barra se asoma un momento para saber dónde está.</summary>
    public void Enter(int x, int y, long now) => (_x, _y, _moved, Bar, Pointer) = (x, y, now, true, true);

    /// <param name="top">El puntero está en la franja de arriba.</param>
    /// <param name="pressed">Hay un botón pulsado: puede estar arrastrando el volumen.</param>
    public void Step(int x, int y, bool top, bool pressed, long now)
    {
        // Un temblor de un par de puntos, o los avisos de Windows sin movimiento real, no cuentan.
        if (Math.Abs(x - _x) + Math.Abs(y - _y) >= 3) (_x, _y, _moved, Pointer, Bar) = (x, y, now, true, Bar || top);
        else if (pressed) _moved = now;
        else if (now - _moved >= HideMs) (Bar, Pointer) = (false, false);
    }
}
