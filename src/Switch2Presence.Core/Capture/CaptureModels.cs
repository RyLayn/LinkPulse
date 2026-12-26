namespace Switch2Presence.Core.Capture;

public sealed record VideoFormat(string Name, int Width, int Height, double Fps, int Index)
{
    /// <summary>Coste relativo de recibir el formato; MJPEG viaja comprimido y no se descomprime nunca.</summary>
    public double Cost => (double)Width * Height * Fps * (Name switch { "MJPEG" => 0.2, "NV12" or "I420" or "YV12" => 1.5, "YUY2" or "UYVY" => 2, "P010" or "RGB24" => 3, _ => 4 });
    /// <summary>También es la clave con la que se guarda: no depende del formato regional de Windows.</summary>
    public override string ToString() => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Name} {Width}×{Height} @ {Fps:0.##} Hz");
}

public sealed record CaptureDevice(string Path, string Name, string? Manufacturer, string? Model, string? InstanceId, string? Vid, string? Pid,
    int CaptureScore, IReadOnlyList<string> Evidence)
{
    /// <summary>Umbral a partir del cual se considera capturadora y puede elegirse sola. Las demás solo a mano.</summary>
    public bool IsCaptureCard => CaptureScore >= 50;
    /// <summary>Su nombre indica que es una cámara. Puede elegirse, pero se avisa.</summary>
    public bool IsCamera => CaptureScore < 0;
    public string DisplayName => Model is not null && !Model.Equals(Name, StringComparison.OrdinalIgnoreCase) ? $"{Name} ({Model})" : Name;
}

public enum SignalState
{
    Disabled, NoDevice, ChoiceRequired, DeviceDisconnected, Checking,
    /// <summary>Señal confirmada por un criterio válido para este dispositivo.</summary>
    Signal,
    NoSignal,
    /// <summary>El dispositivo entrega vídeo, pero sin calibrar no se sabe si procede de la consola.</summary>
    Unverified,
    /// <summary>La calibración demostró que este dispositivo se comporta igual con y sin señal.</summary>
    NotDetectable,
    InUse, Error,
    /// <summary>La consola se está viendo en LinkPulse: la imagen llega y la vigilancia no abre la capturadora.</summary>
    Viewing
}

/// <summary>Modo de funcionamiento. En los tres se puede publicar; solo cambia quién vigila la consola.</summary>
public enum OperatingMode { WithCard, WithoutCard, Manual }

public enum SignalTransition { None, Lost, Restored, DeviceRemoved }
public enum ProbeOutcome { Frames, NoFrames, InUse, Missing, Error }

/// <summary>Medidas externas de una apertura breve. No incluye ni examina el contenido de la imagen.</summary>
public sealed record ProbeResult(ProbeOutcome Outcome, VideoFormat? Format = null, int Frames = 0, int MinBytes = 0, int MaxBytes = 0,
    double AverageBytes = 0, int FormatsHash = 0, bool? DecoderLocked = null, bool FormatChanged = false, int HResult = 0);

public enum SignalCriterion { FramesStop, FormatsChange, CompressedSize, NotDetectable }

/// <summary>Criterio aprendido en la calibración de un dispositivo concreto.</summary>
public sealed record SignalProfile(SignalCriterion Criterion, double NoSignalMinBytes = 0, double NoSignalMaxBytes = 0, int NoSignalFormatsHash = 0, DateTime CalibratedUtc = default);
