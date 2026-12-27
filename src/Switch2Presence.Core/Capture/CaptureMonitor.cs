using System.Runtime.InteropServices;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Capture;

/// <summary>Vigila la capturadora con comprobaciones breves y espaciadas. No mantiene el vídeo abierto.</summary>
public sealed class CaptureMonitor : IAsyncDisposable
{
    private static readonly TimeSpan ProbeDuration = TimeSpan.FromMilliseconds(600);
    private readonly SettingsStore _settings;
    private readonly Func<IReadOnlyList<CaptureDevice>> _enumerate;
    private readonly Func<string, CancellationToken, Task<ProbeResult>> _probe;
    private readonly SignalStateMachine _machine;
    private readonly CancellationTokenSource _stop = new();
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly SemaphoreSlim _device = new(1);
    private volatile Func<bool>? _viewing;
    private readonly TimeProvider _time;
    private long _viewingSince;
    private volatile bool _viewingSeen;
    /// <summary>Lo que tarda en abrirse la capturadora; hasta entonces, que no haya imagen no significa nada.</summary>
    private static readonly TimeSpan OpeningTime = TimeSpan.FromSeconds(8);
    private int _formatsHash;
    private bool _refreshDevices = true;
    private bool _hadCard;
    /// <summary>Último modo avisado; null hasta la primera comprobación, que no genera aviso.</summary>
    private bool? _cardAnnounced;
    private Task? _loop;

    public CaptureMonitor(SettingsStore settings, Func<IReadOnlyList<CaptureDevice>>? enumerate = null,
        Func<string, CancellationToken, Task<ProbeResult>>? probe = null, TimeProvider? time = null)
    {
        _settings = settings;
        _enumerate = enumerate ?? CaptureEnumerator.Enumerate;
        _probe = probe ?? ((path, ct) => SignalProbe.RunAsync(path, ProbeDuration, ct));
        _time = time ?? TimeProvider.System;
        _machine = new SignalStateMachine(_time);
    }

    public IReadOnlyList<CaptureDevice> Devices { get; private set; } = [];
    public CaptureDevice? Selected { get; private set; }
    public SignalState State { get; private set; } = SignalState.Checking;
    /// <summary>Según la calibración, esta capturadora solo envía imagen si la consola está encendida en el dock.</summary>
    public bool FramesProveSignal => Selected is { } d && ProfileFor(d)?.Criterion == SignalCriterion.FramesStop;
    public ProbeResult? LastProbe { get; private set; }
    public DateTime? LastFormatChange { get; private set; }
    public event Action? Changed;
    public event Action<SignalTransition>? Transition;
    /// <summary>La capturadora se conectó (true) o se desconectó (false) con la aplicación en marcha.</summary>
    public event Action<bool>? CardChanged;

    public OperatingMode Mode => State == SignalState.Disabled ? OperatingMode.Manual
        : Selected is null || State is SignalState.Checking or SignalState.DeviceDisconnected ? OperatingMode.WithoutCard : OperatingMode.WithCard;

    public void Start() => _loop ??= Task.Run(() => RunAsync(_stop.Token));

    /// <summary>Windows avisó de un cambio de hardware.</summary>
    public void NotifyDevicesChanged() { _refreshDevices = true; Wake(); }
    public void CheckNow() => Wake();

    public void Select(CaptureDevice device)
    {
        _settings.Update(s => s.CaptureDevicePath = device.Path);
        _machine.Reset();
        NotifyDevicesChanged();
    }

    /// <summary>Olvida el dispositivo elegido y vuelve a buscar la capturadora.</summary>
    public void SelectAutomatically()
    {
        _settings.Update(s => s.CaptureDevicePath = null);
        _machine.Reset();
        NotifyDevicesChanged();
    }

    /// <summary>Una vuelta completa: dispositivos, medida, estado y transición. Público para poder probarlo.</summary>
    public async Task StepAsync(CancellationToken ct)
    {
        var s = _settings.Current;
        if (!s.CaptureEnabled) { (_hadCard, _cardAnnounced) = (false, null); _machine.Reset(); Set(SignalState.Disabled, null); return; }

        if (_refreshDevices || Selected is null)
        {
            _refreshDevices = false;
            Devices = _enumerate();
            var chosen = CaptureEnumerator.Choose(Devices, s.CaptureDevicePath);
            if (chosen is not null && !chosen.Path.Equals(s.CaptureDevicePath, StringComparison.OrdinalIgnoreCase))
            {
                Log.Info($"Capturadora seleccionada: {chosen.DisplayName} [{chosen.Vid}:{chosen.Pid}]");
                _settings.Update(x => x.CaptureDevicePath = chosen.Path);
                _machine.DeviceChanged();
            }
            Selected = chosen;
        }

        SignalState state;
        SignalState? judged = null;
        if (Selected is not null && _viewing is { } receiving)
        {
            _hadCard = true;
            var frames = receiving();
            if (frames) _viewingSeen = true;
            else if (!_viewingSeen && _time.GetElapsedTime(_viewingSince) < OpeningTime) return;
            // Si el corte de imagen no demuestra nada en este modelo, tampoco se usa aquí para dar la consola por apagada.
            var criterion = ProfileFor(Selected)?.Criterion;
            var proof = criterion is null or SignalCriterion.FramesStop;
            state = frames ? SignalState.Viewing : proof ? SignalState.NoSignal : SignalState.InUse;
            // Sin haber visto ninguna imagen puede ser la resolución elegida, y no la consola: no se detiene la partida por eso.
            if (!proof || !frames && !_viewingSeen && criterion is null) judged = SignalState.InUse;
        }
        else if (Selected is null)
        {
            LastProbe = null;
            // Arrancar sin la capturadora de otro día es normal; solo es una desconexión si estaba conectada.
            state = _hadCard ? SignalState.DeviceDisconnected
                : Devices.Any(d => d.IsCaptureCard) ? SignalState.ChoiceRequired : SignalState.NoDevice;
        }
        else
        {
            _hadCard = true;
            var profile = ProfileFor(Selected);
            if (profile?.Criterion == SignalCriterion.NotDetectable) state = SignalState.NotDetectable; // Abrirla no aportaría nada.
            else
            {
                if (!await _device.WaitAsync(TimeSpan.FromSeconds(6), ct)) return; // La está usando el visor o una calibración.
                try { LastProbe = await _probe(Selected.Path, ct); }
                finally { _device.Release(); }
                if (!s.CaptureEnabled) return; // Se pasó a manual durante la medida: ya no cuenta.
                state = SignalEvaluator.Evaluate(LastProbe, profile);
                if (LastProbe.FormatsHash != 0)
                {
                    if (LastProbe.FormatChanged || (_formatsHash != 0 && _formatsHash != LastProbe.FormatsHash)) { LastFormatChange = DateTime.Now; Log.Info("La capturadora cambió de formato o resolución."); }
                    _formatsHash = LastProbe.FormatsHash;
                }
            }
            if (state is SignalState.DeviceDisconnected or SignalState.Error) _refreshDevices = true;
        }

        var transition = _machine.Update(judged ?? state, TimeSpan.FromSeconds(s.SignalLostDelaySeconds));
        Set(state, Selected);
        if (transition == SignalTransition.DeviceRemoved) _hadCard = false;
        var card = Mode == OperatingMode.WithCard;
        if (_cardAnnounced is null) _cardAnnounced = card;
        else if (transition == SignalTransition.DeviceRemoved || (card && _cardAnnounced == false))
        {
            _cardAnnounced = card;
            CardChanged?.Invoke(card);
        }
        if (transition != SignalTransition.None)
        {
            Log.Info($"Señal HDMI: {transition}");
            Transition?.Invoke(transition);
        }
    }

    /// <summary>
    /// Reserva la capturadora para verla en LinkPulse. Hasta que se libere no se hacen comprobaciones: el estado sale de si llegan imágenes.
    /// </summary>
    public async Task<IDisposable> HoldAsync(Func<bool> receiving)
    {
        await _device.WaitAsync();
        (_viewingSince, _viewingSeen) = (_time.GetTimestamp(), false);
        _viewing = receiving;
        Wake();
        return new Held(this);
    }

    /// <summary>El visor se reabre con otro formato: se vuelve a esperar a la primera imagen antes de sacar conclusiones.</summary>
    public void ViewingAgain() => (_viewingSince, _viewingSeen) = (_time.GetTimestamp(), false);

    private sealed class Held(CaptureMonitor owner) : IDisposable
    {
        private CaptureMonitor? _owner = owner;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is not { } m) return;
            m._viewing = null;
            m._device.Release();
            m.NotifyDevicesChanged();
        }
    }

    /// <summary>Medida larga para calibrar.</summary>
    public async Task<ProbeResult> MeasureAsync(CancellationToken ct = default)
    {
        var device = Selected ?? throw new InvalidOperationException(Tr("No hay ninguna capturadora seleccionada."));
        if (_viewing is not null) throw new InvalidOperationException(Tr("La consola se está viendo en LinkPulse. Ciérrala en la página «Consola» antes de calibrar."));
        await _device.WaitAsync(ct);
        try { return await SignalProbe.RunAsync(device.Path, TimeSpan.FromSeconds(4), ct); }
        finally { _device.Release(); }
    }

    public SignalProfile Calibrate(ProbeResult on, ProbeResult off)
    {
        var profile = SignalEvaluator.Calibrate(on, off);
        var key = ProfileKey(Selected ?? throw new InvalidOperationException(Tr("No hay ninguna capturadora seleccionada.")));
        _settings.Update(s => s.SignalProfiles = new(s.SignalProfiles) { [key] = profile });
        Log.Info($"Calibración de {key}: {profile.Criterion}");
        _machine.Reset();
        Wake();
        return profile;
    }

    public void ForgetCalibration()
    {
        if (Selected is null) return;
        var key = ProfileKey(Selected);
        _settings.Update(s => s.SignalProfiles = s.SignalProfiles.Where(p => p.Key != key).ToDictionary());
        _machine.Reset();
        Wake();
    }

    public SignalProfile? ProfileFor(CaptureDevice d) => _settings.Current.SignalProfiles.GetValueOrDefault(ProfileKey(d));
    private static string ProfileKey(CaptureDevice d) => d.Vid is null ? d.Path : $"{d.Vid}:{d.Pid}";

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var retry = false;
            try { await StepAsync(ct); }
            catch (OperationCanceledException) { break; }
            catch (Exception ex)
            {
                // La captura es un complemento: ningún fallo suyo (ni la falta de Media Foundation en Windows N) afecta al resto.
                Log.Error("Comprobación de la capturadora", ex);
                _refreshDevices = true;
                retry = ex is not (DllNotFoundException or EntryPointNotFoundException);
                Set(Selected is null ? SignalState.NoDevice : SignalState.Error, Selected);
            }
            var idle = _viewing is null && (!_machine.IsConfirming && State is SignalState.Disabled or SignalState.NoDevice or SignalState.ChoiceRequired or SignalState.NotDetectable
                || !_machine.IsConfirming && State == SignalState.DeviceDisconnected && Selected is null);
            // Sin nada que medir se espera al aviso de Windows; mientras se confirma una pérdida se comprueba más a menudo.
            var wait = idle ? retry ? TimeSpan.FromMinutes(1) : Timeout.InfiniteTimeSpan : _viewing is not null && !_viewingSeen ? TimeSpan.FromSeconds(1) : TimeSpan.FromSeconds(_machine.IsConfirming ? Math.Min(5, _settings.Current.ProbeIntervalSeconds) : _settings.Current.ProbeIntervalSeconds);
            try { await _wake.WaitAsync(wait, ct); }
            catch (OperationCanceledException) { break; }
        }
    }

    private void Set(SignalState state, CaptureDevice? selected)
    {
        Selected = selected;
        if (State != state) Log.Info($"Estado de captura: {State} -> {state}");
        State = state;
        Changed?.Invoke();
    }

    private void Wake()
    {
        try { _wake.Release(); }
        catch (SemaphoreFullException) { }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        if (_loop is not null) await _loop;
        _stop.Dispose();
    }
}
