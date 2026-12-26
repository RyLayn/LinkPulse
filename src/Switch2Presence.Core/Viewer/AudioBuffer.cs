namespace Switch2Presence.Core.Viewer;

/// <summary>
/// Une dos relojes que nunca van exactamente igual: el de la capturadora y el de los altavoces. Guarda lo justo y
/// acelera o frena la reproducción hasta un 0,5 %, algo que no se oye, para no acumular retraso ni quedarse sin sonido.
/// </summary>
public sealed class AudioBuffer
{
    private const double MaxDrift = 0.005;
    private readonly float[] _ring; // Estéreo intercalado.
    private readonly int _capacity, _inRate;
    private readonly double _ratio;
    private long _write;
    private double _read;
    private double _base, _average, _target, _calm, _extra;
    private long _sinceCut;
    private float _gain = -1;
    private bool _primed;

    public int Underruns { get; private set; }
    public int Trims { get; private set; }
    /// <summary>Sonido guardado ahora mismo, en milisegundos.</summary>
    public double FillMs => 1000.0 * (_write - _read) / _inRate;
    /// <summary>Lo que tarda de media el sonido en pasar por aquí, contando lo que ya esperó en el paquete de la capturadora.</summary>
    public double AverageMs => 1000.0 * _average / _inRate;
    public double TargetMs => 1000.0 * _target / _inRate;
    /// <summary>Retraso añadido a propósito, para capturadoras cuyo sonido llega antes que la imagen.</summary>
    public volatile int DelayMs;

    public AudioBuffer(int inRate, int outRate, double targetMs)
    {
        (_inRate, _ratio, _capacity) = (inRate, (double)inRate / outRate, inRate); // Un segundo.
        _ring = new float[_capacity * 2];
        _target = targetMs * inRate / 1000;
        _base = _average = _target;
        _calm = inRate * 30.0;
    }

    /// <summary>Añade muestras estéreo intercaladas.</summary>
    public void Write(ReadOnlySpan<float> stereo)
    {
        for (var i = 0; i + 1 < stereo.Length; i += 2, _write++)
        {
            var at = (int)(_write % _capacity) * 2;
            (_ring[at], _ring[at + 1]) = (stereo[i], stereo[i + 1]);
        }
        // Un parón (equipo ocupado, suspensión) no debe dejar retraso para siempre.
        if (_write - _read > (_target - _extra) * 3 + _extra + _inRate * 0.03) { _read = _write - _target; _average = _target; Trims++; }
    }

    /// <summary>Rellena muestras estéreo. Si falta sonido, silencio y un margen algo mayor a partir de ahí.</summary>
    /// <param name="ageMs">Tiempo desde el último paquete recibido. Sin contarlo, el nivel parece bajar justo antes de cada paquete y se guardaría de más.</param>
    public void Read(Span<float> stereo, float volume, double ageMs = 0)
    {
        var age = ageMs * _inRate / 1000;
        stereo.Clear();
        if (DelayMs * _inRate / 1000.0 is var extra && extra != _extra)
        {
            // Se vuelve a llenar hasta la nueva cantidad: un breve silencio, solo al mover el mando.
            (_target, _base, _extra, _primed) = (_target + extra - _extra, _base + extra - _extra, extra, false);
            if (_gain >= 0) _gain = 0; // Vuelve con suavidad.
        }
        if (!_primed) { if (_write - _read + age < _target) return; _primed = true; _read = _write - (_target - age); _average = _target; }
        // Tras un corte se guarda algo más; si todo va bien se recupera poco a poco el retraso mínimo. Cada corte alarga la espera.
        _sinceCut += stereo.Length / 2;
        if (_target > _base && _sinceCut > _calm) _target = Math.Max(_base, _target - stereo.Length * 0.00025);
        // El volumen cambia de forma gradual: un salto brusco se oye como un chasquido.
        if (_gain < 0) _gain = volume;
        var slide = (volume - _gain) / (stereo.Length / 2);
        _average += (_write - _read + age - _average) * 0.02;
        var step = _ratio * (1 + Math.Clamp((_average - _target) / (_target - _extra) * 0.01, -MaxDrift, MaxDrift));
        for (var i = 0; i + 1 < stereo.Length; i += 2)
        {
            var at = (long)_read;
            if (at + 2 >= _write)
            {
                (_primed, _gain) = (false, 0);
                Underruns++;
                (_sinceCut, _calm) = (0, Math.Min(_calm * 2, _inRate * 1800.0));
                _target = Math.Min(_target + _inRate * 0.004, _extra + _inRate * 0.08);
                return;
            }
            var t = (float)(_read - at);
            _gain += slide;
            stereo[i] = Cubic(at, 0, t) * _gain;
            stereo[i + 1] = Cubic(at, 1, t) * _gain;
            _read += step;
        }
    }

    private float Cubic(long at, int channel, float t)
    {
        float Y(long i) => _ring[(int)(Math.Max(i, 0) % _capacity) * 2 + channel];
        var (a, b, c, d) = (Y(at - 1), Y(at), Y(at + 1), Y(at + 2));
        return b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
    }
}
