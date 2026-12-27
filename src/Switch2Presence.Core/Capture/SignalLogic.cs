namespace Switch2Presence.Core.Capture;

/// <summary>Interpreta las medidas. Lógica pura, sin hardware, para poder probarla por completo.</summary>
public static class SignalEvaluator
{
    public static SignalState Evaluate(ProbeResult r, SignalProfile? profile)
    {
        switch (r.Outcome)
        {
            case ProbeOutcome.Missing: return SignalState.DeviceDisconnected;
            case ProbeOutcome.InUse: return SignalState.InUse;
            case ProbeOutcome.Error: return SignalState.Error;
        }
        // Algunas capturadoras profesionales informan del enganche de señal directamente.
        if (r.DecoderLocked is { } locked) return locked ? SignalState.Signal : SignalState.NoSignal;
        if (r.Outcome == ProbeOutcome.NoFrames) return SignalState.NoSignal;
        return profile?.Criterion switch
        {
            SignalCriterion.FramesStop => SignalState.Signal,
            SignalCriterion.FormatsChange => r.FormatsHash == profile.NoSignalFormatsHash ? SignalState.NoSignal : SignalState.Signal,
            SignalCriterion.CompressedSize when r.Format?.Name != "MJPEG" => SignalState.Unverified,
            SignalCriterion.CompressedSize => r.MinBytes >= profile.NoSignalMinBytes && r.MaxBytes <= profile.NoSignalMaxBytes ? SignalState.NoSignal : SignalState.Signal,
            SignalCriterion.NotDetectable => SignalState.NotDetectable,
            _ => SignalState.Unverified
        };
    }

    /// <summary>Compara una medida con la consola encendida y otra sin señal, y elige un criterio que las distinga.</summary>
    public static SignalProfile Calibrate(ProbeResult on, ProbeResult off)
    {
        if (on.Outcome != ProbeOutcome.Frames) throw new InvalidOperationException(Tr("Con la consola encendida no se recibió vídeo. Revisa el cable HDMI y que ningún otro programa use la capturadora."));
        if (off.Outcome is not (ProbeOutcome.Frames or ProbeOutcome.NoFrames)) throw new InvalidOperationException(Tr("No se pudo medir el estado sin señal. Mantén la capturadora conectada por USB y repite."));
        var now = DateTime.UtcNow;
        if (off.Outcome == ProbeOutcome.NoFrames) return new(SignalCriterion.FramesStop, CalibratedUtc: now);
        if (on.FormatsHash != off.FormatsHash) return new(SignalCriterion.FormatsChange, NoSignalFormatsHash: off.FormatsHash, CalibratedUtc: now);
        if (on.Format?.Name == "MJPEG" && off.Format?.Name == "MJPEG")
        {
            // Una pantalla fija "sin señal" ocupa siempre casi lo mismo. Margen del 1 % por variaciones del codificador.
            double min = off.MinBytes * 0.99, max = off.MaxBytes * 1.01;
            var steady = off.MaxBytes - off.MinBytes <= off.AverageBytes * 0.05;
            var separate = on.MinBytes > max || on.MaxBytes < min;
            if (steady && separate) return new(SignalCriterion.CompressedSize, min, max, CalibratedUtc: now);
        }
        return new(SignalCriterion.NotDetectable, CalibratedUtc: now);
    }
}

/// <summary>Evita falsos cortes: la pérdida debe mantenerse durante el intervalo configurado.</summary>
public sealed class SignalStateMachine(TimeProvider time)
{
    private DateTimeOffset? _lostSince;
    private DateTimeOffset? _removedSince;
    private bool _confirmedLost;
    private bool _hadSignal;
    private bool _hadDevice;
    /// <summary>Quitar el USB no toca la actividad; solo se espera un poco para no avisar de un reenganche momentáneo.</summary>
    private static readonly TimeSpan RemovalDelay = TimeSpan.FromSeconds(5);

    /// <summary>Hay una posible pérdida pendiente de confirmar; conviene comprobar más a menudo.</summary>
    public bool IsConfirming => _lostSince is not null || _removedSince is not null;

    public SignalTransition Update(SignalState state, TimeSpan delay)
    {
        var now = time.GetUtcNow();
        if (state == SignalState.DeviceDisconnected)
        {
            DeviceChanged();
            if (!_hadDevice) return SignalTransition.None;
            _removedSince ??= now;
            if (now - _removedSince < RemovalDelay) return SignalTransition.None;
            _removedSince = null;
            _hadDevice = false;
            return SignalTransition.DeviceRemoved;
        }
        _removedSince = null;
        if (state is SignalState.Signal or SignalState.NoSignal or SignalState.Viewing or SignalState.Unverified or SignalState.NotDetectable or SignalState.InUse or SignalState.Error) _hadDevice = true;
        switch (state)
        {
            // "Sin verificar" también cuenta como vídeo recibido: si después dejan de llegar fotogramas,
            // la pérdida es real aunque el dispositivo no se haya calibrado.
            case SignalState.Signal or SignalState.Unverified or SignalState.Viewing:
                _lostSince = null;
                var restored = _confirmedLost;
                _confirmedLost = false;
                _hadSignal = true;
                return restored ? SignalTransition.Restored : SignalTransition.None;
            case SignalState.NoSignal:
                // Sin haber visto antes señal no se retira nada: puede que se juegue en modo portátil.
                if (_confirmedLost || !_hadSignal) { _lostSince = null; return SignalTransition.None; }
                _lostSince ??= now;
                if (now - _lostSince < delay) return SignalTransition.None;
                _lostSince = null;
                _confirmedLost = true;
                _hadSignal = false;
                return SignalTransition.Lost;
            default:
                // "En uso" o error no demuestran nada: se reinicia la confirmación.
                _lostSince = null;
                return SignalTransition.None;
        }
    }

    /// <summary>La señal vista antes ya no vale: hay que volver a verla para poder dar por apagada la consola.</summary>
    public void DeviceChanged() => (_lostSince, _hadSignal) = (null, false);

    public void Reset() => (_lostSince, _removedSince, _confirmedLost, _hadSignal, _hadDevice) = (null, null, false, false, false);
}
