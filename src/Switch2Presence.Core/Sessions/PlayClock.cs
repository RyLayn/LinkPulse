namespace Switch2Presence.Core.Sessions;

/// <summary>Cronómetro con pausas. Usa el contador del equipo y no la hora: si Windows corrige el reloj, el tiempo jugado no cambia.</summary>
public sealed class PlayClock(TimeProvider time)
{
    private TimeSpan _accumulated;
    private long? _runningSince;

    public bool IsRunning => _runningSince is not null;
    public TimeSpan Elapsed
    {
        get
        {
            return _accumulated + (_runningSince is { } s ? time.GetElapsedTime(s) : TimeSpan.Zero);
        }
    }
    /// <summary>Hora de inicio equivalente para Discord: descuenta las pausas para que ambos contadores coincidan.</summary>
    public DateTimeOffset VirtualStart => time.GetUtcNow() - Elapsed;

    /// <param name="from">Tiempo que ya llevaba la partida, si viene de otro equipo.</param>
    public void Restart(TimeSpan from = default) { _accumulated = from; _runningSince = time.GetTimestamp(); }
    public void Pause() { _accumulated = Elapsed; _runningSince = null; }
    public void Resume() => _runningSince ??= time.GetTimestamp();

    public static string Format(TimeSpan t) => $"{(long)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
    /// <summary>Para leer de un vistazo: «2 h 5 min», «40 min» o «30 s».</summary>
    public static string Words(TimeSpan t) => t.TotalMinutes < 1 ? $"{t.Seconds} s" : t.TotalHours < 1 ? $"{t.Minutes} min" : t.Minutes == 0 ? $"{(long)t.TotalHours} h" : $"{(long)t.TotalHours} h {t.Minutes} min";
    /// <summary>Una sola unidad, para sitios estrechos.</summary>
    public static string Short(TimeSpan t) => t.TotalMinutes < 1 ? $"{t.Seconds} s" : t.TotalMinutes < 59.5 ? $"{Math.Round(t.TotalMinutes)} min" : t.TotalHours < 10 && Math.Round(t.TotalHours, 1) % 1 != 0 ? $"{t.TotalHours.ToString("0.0", System.Globalization.CultureInfo.GetCultureInfo("es-ES"))} h" : $"{Math.Round(t.TotalHours)} h";
}
