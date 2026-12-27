using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;

namespace Switch2Presence.Core.Sessions;

public enum ActivityStatus { Stopped, Playing, Paused }

/// <summary>Coordina juego seleccionado, cronómetro, historial y Discord. Es el único que decide cuándo publicar.</summary>
public sealed class ActivityController : IDisposable
{
    private readonly SettingsStore _settings;
    private readonly HistoryRepository _history;
    private readonly Action<Presence?> _publish;
    private readonly CoverCache? _covers;
    private readonly PersonalStore? _personal;
    private readonly TimeProvider _time;
    private readonly PlayClock _clock;
    private readonly Lock _gate = new();
    private readonly ITimer _autosave;
    private long? _session;
    private bool _stoppedBySignal;
    private bool _pausedBySleep;
    /// <summary>Tiempo jugado cuando el usuario tocó la partida por última vez.</summary>
    private TimeSpan _touched;
    /// <summary>Tiempo que la partida ya llevaba en el móvil. Se ve en el cronómetro, pero el historial lo cuenta en la sesión del móvil.</summary>
    private TimeSpan _carried;
    private TimeSpan Own => _clock.Elapsed - _carried;

    public ActivityController(SettingsStore settings, HistoryRepository history, Action<Presence?> publish, CoverCache? covers = null, TimeProvider? time = null, PersonalStore? personal = null)
    {
        (_settings, _history, _publish, _covers, _time, _personal) = (settings, history, publish, covers, time ?? TimeProvider.System, personal);
        _clock = new PlayClock(_time);
        Detail = new PlayDetail(settings.Current.ConsoleMode);
        _autosave = _time.CreateTimer(_ => Minute(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Último juego elegido; se conserva al detener para poder volver a publicarlo.</summary>
    public Game? Game { get; private set; }
    public ActivityStatus Status { get; private set; }
    public TimeSpan Elapsed { get { lock (_gate) return Status == ActivityStatus.Stopped ? TimeSpan.Zero : _clock.Elapsed; } }
    /// <summary>Portada enviada a Discord (puede ser la alternativa si la principal ya no existe).</summary>
    public string? PublishedCover { get; private set; }
    /// <summary>Sesión en modo portátil, iniciada desde el móvil: la falta de señal HDMI es normal y no la detiene.</summary>
    public bool Handheld { get; private set; }
    /// <summary>Modo de consola, jugadores y mensaje de la partida. El modo se recuerda; lo demás es de cada juego.</summary>
    public PlayDetail Detail { get; private set; }
    public event Action? Changed;
    /// <summary>Se detuvo sola por llevar demasiadas horas seguidas.</summary>
    public event Action<Game, TimeSpan>? AutoStopped;

    /// <summary>Selecciona y publica al instante. Si había otro juego, guarda antes su sesión.</summary>
    /// <param name="carried">Lo que ya llevaba jugado, si la partida pasa del móvil a este PC.</param>
    public void Play(Game game, bool handheld = false, TimeSpan carried = default)
    {
        lock (_gate)
        {
            var same = Status == ActivityStatus.Playing && Game?.Id == game.Id;
            if (!same) _hint = _seen;
            if (Game?.Id != game.Id) Adopt(game);
            handheld = Portable(handheld);
            if (same && Handheld == handheld) return;
            var before = DetailText;
            Handheld = handheld;
            if (!same) Begin(game, carried); else if (DetailText != before) Publish();
        }
        _settings.Update(s => s.LastGameId = game.Id);
        Changed?.Invoke();
        if (_covers is not null) _ = VerifyCoverAsync(game);
    }

    private void Begin(Game game, TimeSpan carried)
    {
        CloseSession();
        Game = game;
        _played = Played(game);
        PublishedCover = game.CoverUrl ?? game.AltCoverUrl;
        _stoppedBySignal = false;
        _clock.Restart(carried);
        (_touched, _carried) = (carried, carried);
        // Sin sitio en el disco se pierde el historial de esta partida, no la actividad de Discord.
        try { _session = _history.Begin(game, _time.GetUtcNow()); }
        catch (Exception ex) { Log.Error("No se pudo empezar la sesión en el historial", ex); }
        Status = ActivityStatus.Playing;
        _autosave.Change(TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        Publish();
    }

    private PersonalData Personal => _personal?.Data ?? PersonalData.Default;
    /// <summary>Lo propio de este juego que ya está en <see cref="Detail"/>.</summary>
    private OwnGame _own = OwnGame.None;
    /// <summary>Tiempo de las sesiones anteriores. No se mueve durante la partida: así no obliga a publicar cada poco.</summary>
    private TimeSpan _played;

    /// <summary>Los jugadores y el mensaje empiezan de cero con cada juego; el modo es el del juego o, si no tiene, el de siempre.</summary>
    private void Adopt(Game game)
    {
        _own = Personal.Own(game.Id);
        Detail = new PlayDetail(_own.Mode ?? _settings.Current.ConsoleMode, 1, _own.Note);
    }

    private TimeSpan Played(Game game)
    {
        try { return _history.StatsFor(game.Id).Total; }
        catch (Exception ex) { Log.Error("No se pudieron leer las horas jugadas", ex); return TimeSpan.Zero; }
    }

    /// <summary>Cambió un perfil, el código de amigo o lo propio de un juego.</summary>
    public void OnPersonal()
    {
        lock (_gate)
        {
            if (Game is null) return;
            var own = Personal.Own(Game.Id);
            var detail = Detail;
            if (own.Mode != _own.Mode) detail = detail with { Mode = own.Mode ?? _settings.Current.ConsoleMode };
            if (own.Note != _own.Note) detail = detail with { Note = own.Note };
            _own = own;
            if (detail.Mode != Detail.Mode) { Detail = detail; Handheld = Portable(Handheld); } else Detail = detail;
            if (Status == ActivityStatus.Playing) Publish(); // Si no cambia nada de lo que se ve, el servicio de Discord no lo repite.
        }
        Changed?.Invoke();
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
        var touched = _touched; // Despertar el PC no es volver a la partida.
        if (_pausedBySleep && Status == ActivityStatus.Paused) { Resume(); _touched = touched; }
        _pausedBySleep = false;
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (Status != ActivityStatus.Playing) return;
            _clock.Pause();
            Status = ActivityStatus.Paused;
            _publish(null);
        }
        SaveProgress(); // Fuera del candado: la base puede estar ocupada.
        Changed?.Invoke();
    }

    /// <summary>Reanuda tras una pausa o vuelve a publicar el último juego si estaba detenido.</summary>
    public void Resume(bool? handheld = null)
    {
        Game? restart = null;
        lock (_gate)
        {
            if (handheld is { } h && Status == ActivityStatus.Paused) Handheld = Portable(h);
            if (Status == ActivityStatus.Paused)
            {
                _clock.Resume();
                _touched = _clock.Elapsed;
                Status = ActivityStatus.Playing;
                Publish();
            }
            else if (Status == ActivityStatus.Stopped) restart = Game;
        }
        if (restart is not null) Play(restart, handheld ?? false); else Changed?.Invoke();
    }

    /// <summary>Si el usuario indicó el modo, manda sobre lo que suponga quien inició la partida.</summary>
    private bool Portable(bool guess) => Detail.Mode switch { ConsoleMode.Dock => false, ConsoleMode.Handheld => true, _ => guess && _hint != DockHint.Signal };

    /// <summary>Lo que cuenta para la partida, y lo último que dijo la capturadora.</summary>
    private DockHint _hint, _seen;
    /// <summary>La consola parece estar en el dock: llega señal HDMI o, si no se puede confirmar, hay capturadora y la partida no viene del móvil.</summary>
    public bool Docked => _hint == DockHint.Signal || (_hint == DockHint.Card && !Handheld);
    /// <summary>Cómo se publica la partida actual.</summary>
    public PresenceProfile Profile => Personal.ProfileFor(Game?.Id);
    /// <summary>Las dos líneas que ve Discord bajo el nombre del juego.</summary>
    public (string First, string Second) Lines => LinesOf(Profile);
    public (string First, string Second) LinesOf(PresenceProfile p) => PresenceLines.Of(p, Game?.Title ?? "", Game?.Platform ?? GamePlatform.Switch2, Detail, Docked, _played, Personal.Friend.Published);
    public string? DetailText => Lines.Second is { Length: > 0 } text ? text : null;

    /// <summary>Lo que cuenta la capturadora. Un corte breve de señal no cambia nada: eso lo confirma <see cref="OnSignal"/>.
    /// Desconectarla a media partida tampoco: no demuestra que la consola haya salido del dock.</summary>
    /// <param name="proven">Con esta capturadora, recibir imagen demuestra que la consola está en el dock.</param>
    public void OnCapture(SignalState state, bool withCard, bool proven = false)
    {
        if (state == SignalState.Checking) return;
        if (!withCard)
        {
            lock (_gate) { _seen = DockHint.None; if (Status != ActivityStatus.Stopped) return; }
            Hint(DockHint.None);
        }
        else if (state == SignalState.Signal || state == SignalState.Viewing && proven) Hint(DockHint.Signal);
        else if (state != SignalState.NoSignal) Hint(DockHint.Card);
        else if (_hint != DockHint.Signal) Hint(DockHint.None);
    }

    private void Hint(DockHint hint)
    {
        lock (_gate)
        {
            _seen = hint;
            if (hint == _hint) return;
            var before = DetailText;
            _hint = hint;
            if (hint == DockHint.Signal) Handheld = Portable(Handheld);
            if (DetailText == before) return;
            if (Status == ActivityStatus.Playing) Publish();
        }
        Changed?.Invoke();
    }

    /// <summary>Cambia los detalles sin tocar el cronómetro.</summary>
    public void SetDetail(PlayDetail detail)
    {
        lock (_gate)
        {
            if (detail == Detail) return;
            var moved = detail.Mode != Detail.Mode;
            Detail = detail;
            if (moved) Handheld = Portable(Handheld);
            if (Status == ActivityStatus.Playing) Publish();
        }
        // Si el juego tiene su propio modo, lo que se cambie en su partida no es el modo de siempre.
        if (_own.Mode is null && _settings.Current.ConsoleMode != detail.Mode) _settings.Update(s => s.ConsoleMode = detail.Mode);
        Changed?.Invoke();
    }

    /// <summary>Recuerda un juego sin publicarlo, para ofrecer "volver a publicar" al abrir la aplicación.</summary>
    public void Preselect(Game game)
    {
        lock (_gate) { if (Status != ActivityStatus.Stopped) return; Adopt(game); (Game, _played) = (game, Played(game)); PublishedCover = game.CoverUrl; }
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
        if (transition == SignalTransition.Restored) Hint(DockHint.Signal);
        switch (transition)
        {
            case SignalTransition.Lost when s.StopOnSignalLost && !Handheld:
                if (Status != ActivityStatus.Stopped) Stop(bySignal: true);
                break;
            case SignalTransition.Restored when Handheld && Status != ActivityStatus.Stopped:
                Handheld = false; // La consola ha vuelto al dock: la señal vuelve a contar.
                if (Detail.Mode == ConsoleMode.Handheld) SetDetail(Detail with { Mode = ConsoleMode.Auto }); else Changed?.Invoke();
                break;
            case SignalTransition.Restored when _stoppedBySignal && s.OnSignalReturn == SignalReturnAction.ResumeAutomatically:
                Resume();
                break;
        }
        if (transition == SignalTransition.Lost) Hint(DockHint.None); // Después de detener, para no publicar un cambio que dura un instante.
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
        var profile = Profile;
        var (first, second) = LinesOf(profile);
        _publish(p with { PlatformText = first, Detail = second.Length > 0 ? second : null, ShowTime = profile.ShowTime, LinkButton = profile.LinkButton, CoverUrl = CoverCache.ValidateUrl(PublishedCover).Ok ? PublishedCover : null });
    }

    /// <summary>Cada minuto: guarda el progreso y detiene la partida si parece olvidada.</summary>
    public void Minute()
    {
        SaveProgress();
        try
        {
            var hours = _settings.Current.AutoStopHours;
            Game game;
            TimeSpan length;
            lock (_gate)
            {
                if (hours <= 0 || Status != ActivityStatus.Playing || _clock.Elapsed - _touched < TimeSpan.FromHours(hours)) return;
                (game, length) = (Game!, _clock.Elapsed);
            }
            Stop(bySignal: false);
            Log.Info($"{game.Title}: detenido solo tras {hours} horas seguidas");
            AutoStopped?.Invoke(game, length);
        }
        catch (Exception ex) { Log.Error("No se pudo detener la partida olvidada", ex); }
    }

    private void SaveProgress()
    {
        try
        {
            long id;
            TimeSpan own;
            lock (_gate)
            {
                if (_session is not { } open) return;
                (id, own) = (open, Own);
            }
            _history.Save(id, _time.GetUtcNow(), own, closed: false); // Fuera del candado: si la base está ocupada, la ventana no debe esperar.
        }
        catch (Exception ex) { Log.Error("No se pudo guardar el progreso de la sesión", ex); }
    }

    private void CloseSession()
    {
        if (_session is not { } id) return;
        _clock.Pause();
        // Un disco lleno no debe impedir detener la partida ni retirarla de Discord.
        try { _history.Save(id, _time.GetUtcNow(), Own, closed: true); }
        catch (Exception ex) { Log.Error("No se pudo guardar la sesión", ex); }
        _session = null;
        _autosave.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Dispose()
    {
        Stop();
        _autosave.Dispose();
    }
}
