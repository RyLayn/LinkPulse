using System.Runtime.InteropServices;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Capture;

/// <summary>
/// Abre la capturadora un instante, cuenta los fotogramas y anota su tamaño en bytes, y la cierra.
/// Los fotogramas se descartan sin decodificarlos ni leer su contenido.
/// </summary>
public static class SignalProbe
{
    private const int DeviceInvalidated = unchecked((int)0xC00D3EA2), NotFound = unchecked((int)0xC00D36D5), FileNotFound = unchecked((int)0x80070002), PathNotFound = unchecked((int)0x80070003),
        HardwareBusy = unchecked((int)0xC00D3704), InUseShared = unchecked((int)0xC00D3E85), SharingViolation = unchecked((int)0x80070020),
        Busy = unchecked((int)0x800700AA), Preempted = unchecked((int)0xC00D3EA3), DeviceNotConnected = unchecked((int)0x8007048F), GenFailure = unchecked((int)0x8007001F);

    /// <summary>Formatos que ofrece el dispositivo. Lo abre, pero no inicia la captura.</summary>
    public static IReadOnlyList<VideoFormat> GetFormats(string path)
    {
        using var source = Mf.OpenDevice(path);
        try { using var reader = Mf.CreateReader(source, new Counter()); return Mf.NativeFormats(reader); }
        finally { Mf.ShutdownSource(source); }
    }

    /// <summary>La configuración más ligera. Se prefiere MJPEG porque su tamaño permite distinguir estados sin ver la imagen.</summary>
    public static VideoFormat? ChooseLightest(IReadOnlyList<VideoFormat> formats)
    {
        var usable = formats.Where(f => f is { Width: > 0, Height: > 0, Fps: >= 5 }).ToList();
        if (usable.Count == 0) return formats.Count > 0 ? formats[0] : null;
        return usable.Where(f => f.Name == "MJPEG").DefaultIfEmpty().MinBy(f => f?.Cost) ?? usable.MinBy(f => f.Cost);
    }

    public static async Task<ProbeResult> RunAsync(string path, TimeSpan duration, CancellationToken ct = default)
    {
        ComPtr? source = null, reader = null;
        try
        {
            var locked = AnalogDecoder.IsLocked(path);
            source = Mf.OpenDevice(path);
            var counter = new Counter();
            reader = Mf.CreateReader(source, counter);
            var formats = Mf.NativeFormats(reader);
            if (ChooseLightest(formats) is not { } format) return new(ProbeOutcome.Error);
            Mf.SelectFormat(reader, format.Index);
            var result = await MeasureAsync(reader, counter, Mf.FirstVideoStream, duration, ct);
            return result with { Format = format, FormatsHash = HashOf(formats), DecoderLocked = locked };
        }
        catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            return FromHResult(ex.HResult);
        }
        finally
        {
            // Shutdown cancela también las lecturas pendientes de capturadoras que dejan de responder.
            if (source is not null) Mf.ShutdownSource(source);
            reader?.Dispose();
            source?.Dispose();
        }
    }

    /// <summary>Mide un archivo local con el mismo lector asíncrono; lo usan las pruebas automáticas.</summary>
    public static async Task<ProbeResult> RunFileAsync(string file, TimeSpan duration)
    {
        var counter = new Counter();
        using var reader = Mf.CreateFileReader(file, counter);
        return await MeasureAsync(reader, counter, Mf.AnyStream, duration, default);
    }

    private static async Task<ProbeResult> MeasureAsync(ComPtr reader, Counter counter, uint stream, TimeSpan duration, CancellationToken ct)
    {
        // Los primeros fotogramas pueden tardar: se espera al primero hasta 4 s y después se mide "duration".
        var start = counter.Begin(reader, stream);
        if (start < 0) return FromHResult(start);
        try
        {
            try { await counter.First.WaitAsync(TimeSpan.FromSeconds(4), ct); }
            catch (TimeoutException) { }
            if (counter.First.IsCompleted) await Task.Delay(duration, ct);
        }
        finally { counter.End(); }
        if (counter.Failure < 0) return FromHResult(counter.Failure);
        return counter.Frames == 0
            ? new(ProbeOutcome.NoFrames, FormatChanged: counter.FormatChanged)
            : new(ProbeOutcome.Frames, null, counter.Frames, counter.Min, counter.Max, (double)counter.Total / counter.Frames, FormatChanged: counter.FormatChanged);
    }

    public static ProbeResult FromHResult(int hr) => new(hr switch
    {
        DeviceInvalidated or NotFound or FileNotFound or PathNotFound or DeviceNotConnected => ProbeOutcome.Missing,
        HardwareBusy or InUseShared or SharingViolation or Busy or Preempted => ProbeOutcome.InUse,
        _ => ProbeOutcome.Error
    }, HResult: hr);

    /// <summary>Texto útil para el usuario a partir del código de Windows.</summary>
    public static string Explain(int hr) => hr switch
    {
        unchecked((int)0x80070005) => Tr("Windows bloquea el acceso a la cámara. Actívalo en Configuración > Privacidad y seguridad > Cámara, incluido el acceso de aplicaciones de escritorio."),
        GenFailure => Tr("El dispositivo no responde. Desconéctalo y vuelve a conectarlo."),
        0 => Tr("No ofrece ningún formato de vídeo."),
        _ => Tf($"Error de Windows 0x{hr:X8}.")
    };

    private static int HashOf(IReadOnlyList<VideoFormat> formats)
    {
        // Hash estable entre ejecuciones (HashCode de .NET no lo es) porque se guarda en la calibración.
        var h = 17;
        foreach (var ch in string.Join('|', formats.Select(f => f.ToString()).Order(StringComparer.Ordinal))) h = unchecked(h * 31 + ch);
        return h;
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Counter : IMFSourceReaderCallback
    {
        private readonly Lock _gate = new();
        private readonly TaskCompletionSource _first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private ComPtr? _reader;
        private uint _stream;

        public Task First => _first.Task;
        public int Frames { get; private set; }
        public int Min { get; private set; } = int.MaxValue;
        public int Max { get; private set; }
        public long Total { get; private set; }
        public int Failure { get; private set; }
        public bool FormatChanged { get; private set; }

        public int Begin(ComPtr reader, uint stream)
        {
            lock (_gate) (_reader, _stream) = (reader, stream);
            return Mf.RequestSample(reader, stream);
        }

        public void End() { lock (_gate) _reader = null; }

        public int OnReadSample(int status, uint streamIndex, uint flags, long timestamp, nint sample)
        {
            lock (_gate)
            {
                if (_reader is null) return 0;
                if (status < 0 || (flags & (Mf.FlagError | Mf.FlagEndOfStream)) != 0)
                {
                    Failure = status < 0 ? status : 0;
                    _reader = null;
                    _first.TrySetResult();
                    return 0;
                }
                FormatChanged |= (flags & (Mf.FlagCurrentTypeChanged | Mf.FlagNativeTypeChanged)) != 0;
                if (sample != 0)
                {
                    var size = Mf.SampleLength(sample);
                    Frames++;
                    Total += size;
                    Min = Math.Min(Min, size);
                    Max = Math.Max(Max, size);
                    _first.TrySetResult();
                }
                var hr = Mf.RequestSample(_reader, _stream);
                if (hr < 0) { Failure = hr; _reader = null; _first.TrySetResult(); }
            }
            return 0;
        }

        public int OnFlush(uint streamIndex) => 0;
        public int OnEvent(uint streamIndex, nint mediaEvent) => 0;
    }
}
