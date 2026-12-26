namespace Switch2Presence.Core.Viewer;

/// <summary>Recompone el estéreo que llega como un solo canal al doble de velocidad: izquierda, derecha, izquierda…</summary>
public sealed class StereoPairs
{
    // Estos aparatos empiezan con una muestra suelta; sin descartarla, los canales quedarían cruzados y descolocados.
    private bool _started, _half;
    private float _left;

    /// <param name="mix">Estéreo con la misma muestra en los dos canales. Se reescribe en el mismo sitio.</param>
    /// <returns>Muestras estéreo que quedan en <paramref name="mix"/>.</returns>
    public int Join(float[] mix, int count)
    {
        var to = 0;
        for (var i = 0; i < count; i++)
        {
            var v = mix[i * 2];
            if (!_started) { _started = true; continue; }
            if (_half) { (mix[to * 2], mix[to * 2 + 1]) = (_left, v); to++; } else _left = v;
            _half = !_half;
        }
        return to;
    }
}
