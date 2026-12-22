using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;

namespace Switch2Presence.Core.Sessions;

public enum ActivityStatus { Stopped, Playing, Paused }

/// <summary>Coordina juego seleccionado, cronómetro, historial y Discord. Es el único que decide cuándo publicar.</summary>
public sealed class ActivityController : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly HistoryRepository _history;
    private readonly Action<Presence?> _publish;
    private readonly CoverCache? _covers;
    private readonly TimeProvider _time;
    private readonly PlayClock _clock;
    private readonly Lock _gate = new();
    private readonly ITimer _autosave;
    private long? _session;
    private bool _stoppedBySignal;
    private bool _pausedBySleep;

    public ActivityController(SettingsStore settings, HistoryRepository history, Action<Presence?> publish, CoverCache? covers = null, TimeProvider? time = null)
    {
        (_settings, _history, _publish, _covers, _time) = (settings, history, publish, covers, time ?? TimeProvider.System);
        _clock = new PlayClock(_time);
        _autosave = _time.CreateTimer(_ => SaveProgress(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Último juego elegido; se conserva al detener para poder volver a publicarlo.</summary>
    public Game? Game { get; private set; }
    public ActivityStatus Status { get; private set; }
    public TimeSpan Elapsed { get { lock (_gate) return Status == ActivityStatus.Stopped ? TimeSpan.Zero : _clock.Elapsed; } }
    /// <summary>Portada enviada a Discord (puede ser la alternativa si la principal ya no existe).</summary>
    public string? PublishedCover { get; private set; }
    /// <summary>Sesión en modo portátil, iniciada desde el móvil: la falta de señal HDMI es normal y no la detiene.</summary>
    public bool Handheld { get; private set; }
    public event Action? Changed;

    /// <summary>Selecciona y publica al instante. Si había otro juego, guarda antes su sesión.</summary>
    public void Play(Game game, bool handheld = false)
    {
        lock (_gate)
        {
            var same = Status == ActivityStatus.Playing && Game?.Id == game.Id;
            if (same && Handheld == handheld) return;
            Handheld = handheld;
            if (!same) Begin(game);
        }
        _settings.Update(s => s.LastGameId = game.Id);
        Changed?.Invoke();
        if (_covers is not null) _ = VerifyCoverAsync(game);
    }

    private void Begin(Game game)
    {
        CloseSession();
        Game = game;
        PublishedCover = game.CoverUrl ?? game.AltCoverUrl;
        _stoppedBySignal = false;
        _clock.Restart();
        _session = _history.Begin(game, _time.GetUtcNow());
        Status = ActivityStatus.Playing;
        _autosave.Change(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Publish();
    }

    public void Stop() => Stop(bySignal: false);

    /// <summary>El tiempo con el PC suspendido no cuenta como tiempo de juego.</summary>
    public void OnSystemSleep()
    {
        if (Status != ActivityStatus.Playing) return;
        Pause();
        _pausedBySleep = true;
    }

    public void OnSystemWake()
    {
        if (_pausedBySleep && Status == ActivityStatus.Paused) Resume();
        _pausedBySleep = false;
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (Status != ActivityStatus.Playing) return;
            _clock.Pause();
            Status = ActivityStatus.Paused;
            SaveProgress();
            _publish(null);
        }
        Changed?.Invoke();
    }

    /// <summary>Reanuda tras una pausa o vuelve a publicar el último juego si estaba detenido.</summary>
    public void Resume(bool? handheld = null)
    {
        Game? restart = null;
        lock (_gate)
        {
            if (handheld is { } h && Status == ActivityStatus.Paused) Handheld = h;
            if (Status == ActivityStatus.Paused)
            {
                _clock.Resume();
                Status = ActivityStatus.Playing;
                Publish();
            }
            else if (Status == ActivityStatus.Stopped) restart = Game;
        }
        if (restart is not null) Play(restart, handheld ?? false); else Changed?.Invoke();
    }

    /// <summary>Recuerda un juego sin publicarlo, para ofrecer "volver a publicar" al abrir la aplicación.</summary>
    public void Preselect(Game game)
    {
        lock (_gate) { if (Status != ActivityStatus.Stopped) return; Game = game; PublishedCover = game.CoverUrl; }
        Changed?.Invoke();
    }

    /// <summary>Aplica cambios de la ficha del juego o de las preferencias sin reiniciar el cronómetro.</summary>
    public void Refresh(GameLibrary library)
    {
        var changed = false;
        lock (_gate)
        {
            if (Game is null) return;
            var latest = library.Find(Game.Id) ?? Game;
            var cover = latest.CoverUrl == Game.CoverUrl ? PublishedCover : latest.CoverUrl;
            changed = !ReferenceEquals(latest, Game) || cover != PublishedCover;
            Game = latest;
            PublishedCover = cover;
            if (Status == ActivityStatus.Playing) Publish();
        }
        if (changed) Changed?.Invoke();
    }

    /// <summary>La detección HDMI solo puede detener o recuperar la actividad; nunca cambia el juego.
    /// Desconectar la capturadora no hace nada: no demuestra que la consola se haya apagado.</summary>
    public void OnSignal(SignalTransition transition)
    {
        var s = _settings.Current;
        switch (transition)
        {
            case SignalTransition.Lost when s.StopOnSignalLost && !Handheld:
                if (Status != ActivityStatus.Stopped) Stop(bySignal: true);
                break;
            case SignalTransition.Restored when Handheld && Status != ActivityStatus.Stopped:
                Handheld = false; // La consola ha vuelto al dock: la señal vuelve a contar.
                Changed?.Invoke();
                break;
            case SignalTransition.Restored when _stoppedBySignal && s.OnSignalReturn == SignalReturnAction.ResumeAutomatically:
                Resume();
                break;
        }
    }

    private void Stop(bool bySignal)
    {
        lock (_gate)
        {
            _stoppedBySignal = bySignal && Status == ActivityStatus.Playing;
            CloseSession();
            Status = ActivityStatus.Stopped;
            _publish(null);
        }
        Changed?.Invoke();
    }

    private async Task VerifyCoverAsync(Game game)
    {
        try
        {
            if (game.CoverUrl is null || game.AltCoverUrl is null || await _covers!.IsAvailableAsync(game.CoverUrl) != false) return;
            lock (_gate)
            {
                if (!ReferenceEquals(Game, game) || Status != ActivityStatus.Playing) return;
                Log.Warn($"La portada de {game.Title} ya no existe; se publica la imagen oficial alternativa.");
                PublishedCover = game.AltCoverUrl;
                Publish();
            }
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("Comprobación de portada", ex); }
    }

    private void Publish()
    {
        var p = Presence.For(Game!, _settings.Current, _clock.VirtualStart);
        _publish(p with { CoverUrl = CoverCache.ValidateUrl(PublishedCover).Ok ? PublishedCover : null });
    }

    private void SaveProgress()
    {
        try { lock (_gate) if (_session is { } id) _history.Save(id, _time.GetUtcNow(), _clock.Elapsed, closed: false); }
        catch (Exception ex) { Log.Error("No se pudo guardar el progreso de la sesión", ex); }
    }

    private void CloseSession()
    {
        if (_session is not { } id) return;
        _clock.Pause();
        _history.Save(id, _time.GetUtcNow(), _clock.Elapsed, closed: true);
        _session = null;
        _autosave.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        Stop();
        _autosave.Dispose();
    }
}
