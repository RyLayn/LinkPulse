using System.Diagnostics;
using System.Runtime.InteropServices;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Viewer;

public enum ViewerState { Closed, Opening, Open, Failed }

/// <summary>Medidas de la aplicación. No incluyen lo que tarden la capturadora, el monitor ni los auriculares.</summary>
/// <param name="Timed">El retraso de la imagen cuenta desde que la capturadora la entregó, descompresión incluida.</param>
public readonly record struct ViewerStats(double Fps, double VideoMs, double VideoWorstMs, double AudioMs, long Skipped, int AudioCuts, bool Timed);

/// <summary>
/// Muestra y hace sonar la consola dentro de LinkPulse. La imagen y el sonido van directos a la pantalla y a los altavoces:
/// no salen del equipo y solo se guardan si el usuario hace una foto o un clip.
/// </summary>
public sealed class ConsoleViewer : IAsyncDisposable
{
    private readonly SettingsStore _settings;
    private readonly CaptureMonitor _monitor;
    private readonly SemaphoreSlim _gate = new(1);
    private readonly Timer _timer;
    private nint _window;
    private bool _wanted;
    private IDisposable? _hold;
    private VideoStream? _stream;
    private VideoWindow? _video;
    private AudioLink? _audio;
    private ClipRecorder? _clips;
    private bool _clipsFailed, _clipsSoftware;
    /// <summary>Reintentos seguidos tras un error sin causa conocida.</summary>
    private int _errors;
    private long _lastShown, _lastTime, _audioRetry, _reopenAt, _openedAt;
    private double _fps;
    /// <summary>La tarjeta gráfica no pudo con el vídeo de esta capturadora: se usa el procesador hasta cerrar LinkPulse.</summary>
    private bool _software;
    /// <summary>Se pasó al procesador solo porque no llegaba imagen. Puede que la consola estuviera apagada: al llegar la primera, se vuelve a probar la gráfica una vez.</summary>
    private bool _guess, _retried;
    private bool _stallTried;
    /// <summary>Tras un fallo, volverá a intentarlo sola.</summary>
    public bool Retrying => State == ViewerState.Failed && Interlocked.Read(ref _reopenAt) != 0;
    /// <summary>Puntos por segundo que aguanta este equipo. Se aprende si no da abasto y solo cuenta al elegir el formato solo.</summary>
    private double _limit = double.MaxValue;
    private LoadGuard _load = new();
    private int _audioLogged;
    /// <summary>ERROR_GEN_FAILURE. Muchos controladores lo dan cuando otro programa ya usa la capturadora.</summary>
    private const int NotAnswering = unchecked((int)0x8007001F);

    internal Func<string, string?, bool, double, VideoStream> OpenVideo { get; set; } = VideoStream.Open;
    internal Func<IReadOnlyList<CaptureDevice>> Enumerate { get; set; } = CaptureEnumerator.Enumerate;

    /// <summary>Usa un vídeo en lugar de la capturadora, para medir un equipo que no la tiene conectada.</summary>
    public void UseFile(string file) => (OpenVideo, Enumerate) = ((_, _, hardware, _) => VideoStream.OpenFile(file, hardware), () => [new("", "Vídeo de prueba", null, null, null, null, null, 100, [])]);

    /// <summary>Tarjetas gráficas de este equipo. La primera es la que dibuja la consola.</summary>
    public static IReadOnlyList<string> Graphics()
    {
        var names = new List<string>();
        using var factory = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            using (adapter) if ((adapter.Description1.Flags & Vortice.DXGI.AdapterFlags.Software) == 0) names.Add(adapter.Description1.Description);
        return names;
    }

    public ConsoleViewer(SettingsStore settings, CaptureMonitor monitor)
    {
        (_settings, _monitor) = (settings, monitor);
        _timer = new Timer(_ => _ = TickAsync());
    }

    public ViewerState State { get; private set; }
    /// <summary>Por qué no se ve la consola, con lo que hay que hacer.</summary>
    public string? Problem { get; private set; }
    /// <summary>Por qué no se oye, aunque se vea.</summary>
    public string? AudioProblem { get; private set; }
    public CaptureDevice? Device { get; private set; }
    public VideoFormat? Format => _stream?.Format;
    public IReadOnlyList<VideoFormat> Formats { get; private set; } = [];
    /// <summary>Lo que hay conectado ahora, sin abrirlo.</summary>
    public IReadOnlyList<CaptureDevice> Devices() => Enumerate();
    /// <summary>Cómo llega la imagen y quién la descomprime, para diagnosticar colores y rendimiento.</summary>
    public string? Detail => _stream is { } s ? $"{s.Info.Layout} {s.Info.CropWidth}x{s.Info.CropHeight}, {(s.Info.FullRange ? Tr("niveles completos") : Tr("niveles limitados"))}, {(s.Info.Hdr ? "HDR10" : s.Info.Bt709 ? "BT.709" : "BT.601")}, {(s.Format is { Name: not "MJPEG" } ? Tr("sin comprimir") : s.Hardware ? Tr("descomprime la gráfica") : s.Workers > 0 ? Tf($"descomprime el procesador con {s.Workers} hilos") : Tr("descomprime el procesador"))}" : null;
    /// <summary>Para el diagnóstico: qué dice el controlador de la capturadora sobre el color.</summary>
    public string? Declared => _stream is { } s ? $"matriz {s.Declared.Matrix}, niveles {s.Declared.Range}, curva {s.Declared.Transfer}" : null;
    /// <summary>La imagen se está tratando como HDR10, porque lo indica la capturadora o porque se ha elegido.</summary>
    public bool Hdr => _settings.Current.ViewerMatrix switch { ColorMatrix.Hdr10 => true, ColorMatrix.Auto => _stream?.Info.Hdr == true, _ => false };
    public string? AudioDetail => _audio?.Path;
    public string? OutputName => _audio?.OutputName;
    public bool OutputIsBluetooth => _audio?.Bluetooth == true;
    /// <summary>Se bajó la calidad porque el equipo no podía con la máxima.</summary>
    public bool Reduced => _limit < double.MaxValue && Automatic;
    /// <summary>El formato se elige solo, porque así se pidió o porque esta capturadora no ofrece el que está guardado.</summary>
    private bool Automatic => ViewerFormats.Automatic(_settings.Current.ViewerFormat) || Formats.Count > 0 && Formats.All(f => ViewerFormats.Key(f) != _settings.Current.ViewerFormat);
    /// <summary>Hay imagen de la capturadora ahora mismo.</summary>
    public bool Receiving => _stream is { } s && s.Received > 0 && Stopwatch.GetElapsedTime(s.LastArrival) < TimeSpan.FromSeconds(2);
    /// <summary>Puede llegar desde cualquier hilo.</summary>
    public event Action? Changed;

    public ViewerStats Stats
    {
        get { var d = _video?.Delay ?? default; return new(_fps, d.Median, d.Worst, _audio?.LatencyMs ?? 0, _stream?.Skipped ?? 0, _audio?.Underruns ?? 0, _stream?.Timed ?? false); }
    }

    /// <summary>Empieza a mostrar la consola en una ventana de Windows.</summary>
    public async Task OpenAsync(nint window)
    {
        await _gate.WaitAsync();
        try { (_window, _wanted, _stallTried, _limit) = (window, true, false, double.MaxValue); Forgive(); await StartAsync(); }
        finally { _gate.Release(); }
    }

    public async Task CloseAsync()
    {
        await _gate.WaitAsync();
        try { _wanted = false; await StopAsync(); Set(ViewerState.Closed, null); }
        finally { _gate.Release(); }
    }

    /// <summary>Se eligió otra capturadora u otro formato.</summary>
    public async Task RestartAsync()
    {
        await _gate.WaitAsync();
        try { if (_wanted) { await StopAsync(keepHold: true); _monitor.ViewingAgain(); _limit = double.MaxValue; Forgive(); await StartAsync(); } } // Pudo ser algo pasajero: se vuelve a probar el máximo.
        finally { _gate.Release(); }
    }

    /// <summary>Lo pide el usuario: lo que falló pudo ser pasajero, también la tarjeta gráfica.</summary>
    private void Forgive() => (_software, _guess, _retried, _clipsFailed, _clipsSoftware, _errors) = (false, false, false, false, false, 0);

    /// <summary>Se eligió otra entrada o salida de sonido.</summary>
    public async Task RestartAudioAsync()
    {
        await _gate.WaitAsync();
        try { if (State == ViewerState.Open) { AudioProblem = null; await Task.Run(StartAudio); } }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Aplica imagen y volumen al momento, sin cortar nada.</summary>
    public void Apply()
    {
        var s = _settings.Current;
        _video?.Set(s.ViewerPicture, s.ViewerRange, s.ViewerMatrix);
        if (_audio is { } a) (a.Volume, a.DelayMs) = (Gain(s), s.ViewerAudioDelay);
        if (_clips is { } c) c.SoundDelayMs = s.ViewerAudioDelay;
    }

    // Fotos y clips

    /// <summary>Se están conservando los últimos segundos.</summary>
    public bool ClipsReady => _clips is { Error: null };
    /// <summary>Este equipo no pudo comprimir vídeo.</summary>
    public bool ClipsFailed => _clipsFailed;

    /// <summary>La imagen que se está viendo, a su tamaño o reducida.</summary>
    public Task<Shot> ShotAsync(int maxWidth = int.MaxValue, int maxHeight = int.MaxValue) =>
        State == ViewerState.Open && Receiving && _video is { } v ? v.ShotAsync(maxWidth, maxHeight) : Task.FromException<Shot>(new InvalidOperationException(Tr("No llega imagen de la consola.")));

    /// <summary>Guarda los últimos segundos en un MP4.</summary>
    public Task<TimeSpan> SaveClipAsync(string file) => _clips is { } c ? c.SaveAsync(file) : Task.FromException<TimeSpan>(new InvalidOperationException(Tr("Los clips no están en marcha.")));

    /// <summary>Se activaron o desactivaron los clips, o cambió su duración.</summary>
    public async Task ApplyClipsAsync()
    {
        await _gate.WaitAsync();
        try { (_clipsFailed, _clipsSoftware) = (false, false); await Task.Run(StartClips); }
        finally { _gate.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Con el candado puesto.</summary>
    private void StartClips()
    {
        var on = _settings.Current.ClipsEnabled && !_clipsFailed && _stream is not null;
        if (on && _clips is { Error: null } same) { same.Seconds = _settings.Current.ClipSeconds; Share(); return; }
        StopClips();
        if (!on) return;
        try { _clips = new ClipRecorder((_stream!.Info.CropWidth, _stream.Info.CropHeight), _settings.Current.ClipSeconds, _clipsSoftware ? false : null) { SoundDelayMs = _settings.Current.ViewerAudioDelay }; Share(); }
        catch (Exception ex) { _clipsFailed = true; Log.Warn("Clips: " + ex.Message); }
    }

    private void Share() { if (_video is { } v) v.Clips = _clips; if (_audio is { } a) a.Clips = _clips; }

    private void StopClips()
    {
        var clips = _clips;
        _clips = null;
        Share();
        clips?.Dispose();
    }

    public void Redraw() => _video?.Redraw();

    /// <summary>El oído percibe el volumen de forma no lineal; con el cuadrado, la mitad del mando suena a la mitad.</summary>
    private static float Gain(AppSettings s) => s.ViewerMuted ? 0 : MathF.Pow(s.ViewerVolume / 100f, 2);

    /// <param name="quiet">Reintento automático: no cambia el mensaje en pantalla hasta saber si funcionó.</param>
    private async Task StartAsync(bool quiet = false)
    {
        if (State == ViewerState.Open) return;
        if (!quiet) Set(ViewerState.Opening, null);
        try
        {
            var s = _settings.Current;
            var devices = await Task.Run(Enumerate);
            var before = Device?.Path;
            Device = CaptureEnumerator.Choose(devices, s.CaptureDevicePath);
            // Lo aprendido de un dispositivo no vale para otro: una cámara lenta no debe limitar a la capturadora.
            if (Device is not null && Device.Path != before) (_software, _guess, _retried, _stallTried, _limit) = (false, false, false, false, double.MaxValue);
            if (Device is null)
            {
                Free();
                _reopenAt = Environment.TickCount64 + 3000;
                Set(ViewerState.Failed, devices.Count == 0 ? Tr("No se encuentra ninguna capturadora. Conéctala por USB y se abrirá sola.")
                    : Tr("No se reconoce cuál es tu capturadora. Conéctala por USB o, si ya lo está, elígela arriba, en «Dispositivo»."));
                _timer.Change(1000, 1000);
                return;
            }
            // La vigilancia deja de abrir la capturadora mientras se está viendo.
            if (_hold is null)
            {
                _hold = await _monitor.HoldAsync(() => Receiving);
                PowerUse.KeepFast(true);
            }
            var device = Device;
            await Task.Run(() =>
            {
                try { _stream = OpenVideo(device.Path, s.ViewerFormat, !_software, _limit); }
                catch (Exception ex) when (!_software && SignalProbe.FromHResult(ex.HResult).Outcome == ProbeOutcome.Error && ex is not UnauthorizedAccessException && ex.HResult != NotAnswering)
                {
                    Log.Warn("La tarjeta gráfica no descomprime este vídeo; se usa el procesador: " + ex.Message);
                    _software = true;
                    _stream = OpenVideo(device.Path, s.ViewerFormat, false, _limit);
                }
                Formats = ViewerFormats.List(_stream.Formats);
                _video = new VideoWindow(_window, _stream, s.ViewerPicture, s.ViewerRange, s.ViewerMatrix);
                StartAudio();
                StartClips();
            });
            _load = new();
            (_lastShown, _lastTime, _openedAt) = (0, Stopwatch.GetTimestamp(), Environment.TickCount64);
            Log.Info($"Consola abierta: {device.DisplayName}, {Format}");
            Set(ViewerState.Open, null);
        }
        catch (Exception ex)
        {
            if (!quiet) Log.Warn($"No se pudo ver la consola: {ex.Message}");
            await StopAsync();
            Fail(ex.HResult, ex);
        }
        _timer.Change(1000, 1000);
    }

    private void Fail(int hr, Exception? ex)
    {
        _timer.Change(1000, 1000); // Al cerrar se para; sin él, nadie volvería a abrirla.
        var outcome = SignalProbe.FromHResult(hr).Outcome;
        if (hr == NotAnswering)
        {
            _reopenAt = Environment.TickCount64 + 3000;
            Set(ViewerState.Failed, Tr("La capturadora no responde. Cierra OBS o cualquier programa que la use y se abrirá sola. Si sigue igual, desconéctala y vuelve a conectarla."));
            return;
        }
        // Sin causa conocida puede ser pasajero, por ejemplo justo al volver a enchufarla: se insiste unas pocas veces, cada vez con más espera.
        var again = outcome == ProbeOutcome.Error && hr != unchecked((int)0x80070005) && ex is not NotSupportedException && _errors < 5;
        _reopenAt = outcome is ProbeOutcome.Missing or ProbeOutcome.InUse ? Environment.TickCount64 + 3000 : again ? Environment.TickCount64 + (3000 << _errors++) : 0;
        Set(ViewerState.Failed, outcome switch
        {
            ProbeOutcome.InUse => Tr("Otro programa está usando la capturadora. Cierra OBS o el que la tenga abierta y se abrirá sola."),
            ProbeOutcome.Missing => Tr("La capturadora se desconectó. Vuelve a conectarla y se abrirá sola."),
            _ => ex is NotSupportedException ? ex.Message : SignalProbe.Explain(hr)
        });
    }

    private void StartAudio()
    {
        _audio?.Dispose();
        _audio = null; // El aviso anterior se mantiene hasta que suene: borrarlo en cada reintento lo haría parpadear.
        var s = _settings.Current;
        try
        {
            // Nunca se usa un micrófono por su cuenta: o es el sonido de la capturadora o el que elija el usuario.
            var inputs = AudioDevices.Inputs();
            var own = AudioDevices.ForCard(Device!.Path) ?? (Device.IsCaptureCard ? AudioDevices.ByName(Device.Name, inputs) : null);
            var input = s.ViewerInput.Length > 0 ? inputs.FirstOrDefault(i => i.Id == s.ViewerInput) : own;
            if (input is null) { AudioProblem = Tr("No se reconoce la entrada de sonido de la capturadora. Elígela en «Entrada»."); return; }
            var output = s.ViewerOutput.Length > 0 && AudioDevices.Outputs().Any(o => o.Id == s.ViewerOutput) ? s.ViewerOutput : null;
            _audio = new AudioLink(input.Id, output, Gain(s), paired: input.Id == own?.Id && AudioDevices.PairsStereo(Device.Vid, Device.Pid), own: input.Id == own?.Id) { DelayMs = s.ViewerAudioDelay, Clips = _clips };
        }
        catch (Exception ex) { AudioFailed(ex); }
    }

    private void AudioFailed(Exception ex)
    {
        AudioProblem = Explain(ex);
        if (_audioLogged != ex.HResult) Log.Warn($"Sonido de la consola: {ex.Message}"); // Se reintenta cada poco: basta con anotarlo una vez.
        _audioLogged = ex.HResult;
    }

    private static string Explain(Exception ex) => ex.HResult switch
    {
        unchecked((int)0x80070005) => Tr("Windows bloquea el sonido de la capturadora. Actívalo en Configuración > Privacidad y seguridad > Micrófono, incluido el acceso de aplicaciones de escritorio."),
        unchecked((int)0x8889000A) => Tr("Otro programa usa en exclusiva la entrada o la salida de audio. Ciérralo o elige otra."),
        unchecked((int)0x88890004) => Tr("El equipo de audio se desconectó."),
        unchecked((int)0x80070490) => Tr("No hay ninguna salida de audio conectada."),
        _ => Tf($"No se pudo abrir el sonido (0x{ex.HResult:X8}).")
    };

    private async Task TickAsync()
    {
        if (!await _gate.WaitAsync(0)) return;
        try
        {
            if (!_wanted) return;
            if (State == ViewerState.Failed)
            {
                if (_reopenAt == 0 || Environment.TickCount64 < _reopenAt) return;
                _reopenAt = Environment.TickCount64 + 3000;
                if (await Task.Run(() => CaptureEnumerator.Choose(Enumerate(), _settings.Current.CaptureDevicePath)) is not null) await StartAsync(quiet: true);
                return;
            }
            if (_stream is not { } stream || _video is not { } video) return;
            var (shown, now) = (stream.Received, Stopwatch.GetTimestamp());
            _fps = (shown - _lastShown) / Stopwatch.GetElapsedTime(_lastTime, now).TotalSeconds;
            (_lastShown, _lastTime) = (shown, now);
            if (Receiving) (_stallTried, _errors) = (false, 0);
            if (Receiving && _guess)
            {
                Log.Info("Ya llega imagen; se vuelve a probar la tarjeta gráfica.");
                (_software, _guess, _retried) = (false, false, true);
                await StopAsync(keepHold: true);
                _monitor.ViewingAgain();
                await StartAsync(quiet: true);
                return;
            }
            var silent = Stopwatch.GetElapsedTime(stream.Received > 0 ? stream.LastArrival : stream.Opened).TotalSeconds;
            // Descomprimir con la tarjeta gráfica falla en algún equipo o capturadora: se repite con el procesador.
            if (stream.Hardware && !_software && !_stallTried && Format?.Name == "MJPEG" && stream.Failure != NotAnswering && (stream.Failure != 0 && SignalProbe.FromHResult(stream.Failure).Outcome == ProbeOutcome.Error || stream.Received == 0 && silent > 4))
            {
                Log.Warn($"Sin imagen con la tarjeta gráfica (0x{stream.Failure:X8}); se prueba con el procesador.");
                (_software, _guess) = (true, stream.Failure == 0 && !_retried);
                await StopAsync(keepHold: true);
                await StartAsync();
                return;
            }
            if (stream.Failure == 0 && silent > 6 && !_stallTried)
            {
                // Al desenchufarla o volver de una suspensión, algunas dejan de enviar imagen sin avisar. Se reabre una sola vez.
                _stallTried = true;
                await StopAsync(keepHold: true);
                await StartAsync();
                return;
            }
            if (stream.Failure != 0 || video.Error is not null)
            {
                var (hr, error) = (stream.Failure != 0 ? stream.Failure : video.Error!.HResult, video.Error);
                Log.Warn($"La consola dejó de verse: 0x{hr:X8} {error?.Message}");
                await StopAsync();
                Fail(hr, null);
                if (stream.Failure == 0) Set(ViewerState.Failed, Tf($"Windows no pudo dibujar la imagen (0x{hr:X8}). Pulsa «Reintentar» y, si sigue igual, actualiza el controlador de tu tarjeta gráfica."));
                // Un reinicio del controlador gráfico se resuelve abriendo de nuevo, pero sin insistir si vuelve a fallar.
                if (error is not null && stream.Failure == 0) _reopenAt = Environment.TickCount64 - _openedAt > 10000 ? Environment.TickCount64 : 0;
                return;
            }
            if (Overloaded(stream, video) && Format is { } heavy)
            {
                // Más vale un poco menos de calidad que una imagen a tirones o con retraso.
                _limit = ViewerFormats.Load(heavy) * 0.99;
                Log.Warn($"Este equipo no da abasto con {heavy}; se baja la calidad.");
                await StopAsync(keepHold: true);
                _monitor.ViewingAgain();
                await StartAsync(quiet: true);
                return;
            }
            await CheckAudioAsync();
            if (_clips?.Error is { } failed) { Log.Warn("Clips detenidos: " + failed.Message); (_clipsFailed, _clipsSoftware) = (_clipsSoftware, true); await Task.Run(StartClips); } // Primero se prueba sin la tarjeta gráfica.
            Changed?.Invoke();
        }
        catch (Exception ex) { Log.Error("Visor", ex); }
        finally { _gate.Release(); }
    }

    private bool Overloaded(VideoStream stream, VideoWindow video)
    {
        if (!_load.Step(stream.Skipped, video.Shown, stream.Timed ? video.Delay.Median : 0) || !Automatic || Format is not { } now) return false;
        return Formats.Any(f => f.Name != "P010" && f.Fps >= 49 && ViewerFormats.Load(f) < ViewerFormats.Load(now) * 0.99);
    }

    /// <summary>Sigue a la salida predeterminada de Windows y se recupera si se desconecta un equipo de audio.</summary>
    private async Task CheckAudioAsync()
    {
        if (_audio is null || _audio.Error is not null)
        {
            // Incluye el caso de que Windows tarde más en reconocer el sonido de la capturadora que su imagen.
            if (_audio?.Error is { } error) AudioFailed(error);
            if (Environment.TickCount64 < _audioRetry) return;
            _audioRetry = Environment.TickCount64 + 3000;
            await Task.Run(StartAudio);
        }
        else if (_audio is { Running: true, OutputId: { } current })
        {
            (AudioProblem, _audioLogged) = (null, 0);
            var wanted = _settings.Current.ViewerOutput;
            var target = await Task.Run(() => wanted.Length > 0 && AudioDevices.IsActive(wanted) ? wanted : AudioDevices.DefaultOutput());
            if (target is not null && target != current) await Task.Run(StartAudio);
        }
    }

    /// <param name="keepHold">Se va a abrir otra vez enseguida: si se soltara la reserva, la vigilancia podría adelantarse y abrir la capturadora.</param>
    private async Task StopAsync(bool keepHold = false)
    {
        _timer.Change(Timeout.Infinite, Timeout.Infinite);
        var (audio, video, stream) = (_audio, _video, _stream);
        var clips = _clips;
        (_audio, _video, _stream, _fps, AudioProblem, _clips) = (null, null, null, 0, null, null);
        if (State == ViewerState.Open) State = keepHold ? ViewerState.Opening : ViewerState.Closed;
        await Task.Run(() => { audio?.Dispose(); video?.Dispose(); stream?.Dispose(); clips?.Dispose(); });
        if (!keepHold) Free();
    }

    private void Free()
    {
        if (_hold is not null) PowerUse.KeepFast(false);
        _hold?.Dispose();
        _hold = null;
    }

    private void Set(ViewerState state, string? problem)
    {
        (State, Problem) = (state, problem);
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        await CloseAsync();
        await _timer.DisposeAsync();
    }
}
