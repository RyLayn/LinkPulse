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

    public void Restart() { _accumulated = TimeSpan.Zero; _runningSince = time.GetTimestamp(); }
    public void Pause() { _accumulated = Elapsed; _runningSince = null; }
    public void Resume() => _runningSince ??= time.GetTimestamp();

    public static string Format(TimeSpan t) => $"{(long)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}";
}
