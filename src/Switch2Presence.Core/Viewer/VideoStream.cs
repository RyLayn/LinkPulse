using System.Diagnostics;
using System.Runtime.InteropServices;
using Switch2Presence.Core.Capture;

namespace Switch2Presence.Core.Viewer;

/// <summary>Características de los fotogramas que entrega el lector.</summary>
public readonly record struct FrameInfo(PixelLayout Layout, int Width, int Height, int CropWidth, int CropHeight, bool FullRange, bool Bt709, bool BottomUp, bool Hdr = false);

/// <summary>Recibe vídeo de la capturadora y conserva solo el último fotograma: si la pantalla se retrasa, se saltan los viejos en vez de hacer cola.</summary>
internal sealed class VideoStream : IDisposable
{
    private readonly ComPtr? _source;
    private readonly ComPtr _reader;
    private readonly Receiver _receiver;
    /// <summary>Descomprime con varios hilos. Null si no hace falta o lo hace la gráfica.</summary>
    private JpegTeam? _team;
    /// <summary>Hilos que descomprimen; 0 si no lo hace LinkPulse.</summary>
    public int Workers { get; private set; }
    public AutoResetEvent Arrived { get; }
    public FrameInfo Info { get; private set; }
    /// <summary>Lo que dice el controlador sobre el color, tal cual (valores de Media Foundation; 0 = no lo dice).</summary>
    public (uint Matrix, uint Range, uint Transfer) Declared { get; private set; }
    public VideoFormat? Format { get; private set; }
    /// <summary>Se pidió descomprimir con la tarjeta gráfica.</summary>
    public bool Hardware { get; }
    public IReadOnlyList<VideoFormat> Formats { get; }
    public long Opened { get; } = Stopwatch.GetTimestamp();
    public int Failure => _receiver.Failure;
    /// <summary>Solo para pruebas: como si se desenchufara.</summary>
    internal void Fail(int hr) => _receiver.Failure = hr;
    /// <summary>Solo para pruebas: abierta, pero sin que llegue nada, como con la consola apagada.</summary>
    internal VideoStream Silence(VideoFormat format) { Format = format; _receiver.Mute(); return this; }
    public long Received => _receiver.Received;
    public long Skipped => _receiver.Skipped;
    /// <summary>Momento del último fotograma, en unidades de Stopwatch.</summary>
    public long LastArrival => _receiver.LastArrival;
    /// <summary>El controlador indica cuándo capturó cada imagen, así que el retraso medido incluye la descompresión.</summary>
    public bool Timed => _receiver.Timed;

    /// <summary>La capturadora dice que manda niveles completos, pero son limitados.</summary>
    private readonly bool _limited;

    private VideoStream(ComPtr? source, ComPtr reader, Receiver receiver, AutoResetEvent arrived, string? wanted, bool device, bool hardware, double limit = double.MaxValue, bool limited = false)
    {
        (_source, _reader, _receiver, Arrived, Hardware, _limited) = (source, reader, receiver, arrived, hardware, limited);
        try
        {
            Formats = Mf.NativeFormats(reader);
            var native = "";
            if (device)
            {
                Format = ViewerFormats.Choose(Formats, wanted, limit, hardware ? double.MaxValue : ViewerFormats.SoftwareLimit) ?? throw new NotSupportedException(Tr("La capturadora no ofrece ningún formato de vídeo compatible."));
                Mf.SelectFormat(reader, Format.Index);
                native = Format.Name;
            }
            else
            {
                Mf.SelectVideoOnly(reader);
                receiver.Paced = true;
                if (Formats.Count > 0 && ViewerFormats.Layout(Formats[0].Name) is not null) native = Formats[0].Name;
            }
            if (!hardware && (device ? Format : Formats.FirstOrDefault()) is { Name: "MJPEG" } jpeg && StartTeam(jpeg)) { Info = Read(_team!.First.Type, "MJPEG", _limited); Declared = (_team.First.Type.Matrix, _team.First.Type.Range, _team.First.Type.Transfer); receiver.Begin(reader); return; }
            if (ViewerFormats.Layout(native) is null) Mf.DecodeTo(reader, device
                // Primero lo que la capturadora no da por sí misma en este modo: así Windows tiene que descomprimir, en vez de cambiar a su versión sin comprimir.
                ? [.. new[] { "NV12", "YUY2" }.OrderBy(n => Formats.Any(f => f.Name == n && ViewerFormats.Same(Format!, f.Width, f.Height, f.Fps)))]
                : ["NV12", "YUY2", "RGB32"], Format?.Index ?? 0);
            if (Format is { Name: "MJPEG" } packed && Mf.WireFormat(reader) is { } wire && wire != "MJPEG") (Format, native) = (packed with { Name = wire }, wire); // Windows prefirió la versión sin comprimir, que usa otros colores.
            if (Format is { } asked && Mf.CurrentMode(reader) is var real && !ViewerFormats.Same(asked, real.Width, real.Height, real.Fps))
            {
                Infrastructure.Log.Warn($"Se pidió {asked} y Windows dejó {real.Width}×{real.Height} @ {real.Fps:0.##} Hz.");
                // El mismo modo sin comprimir se fija directamente, sin que Windows tenga que elegir. Si no lo hay, al menos se muestra el real.
                if (asked.Name == "MJPEG" && ViewerFormats.Direct(asked, Formats) is { } direct) { Mf.SelectFormat(reader, direct.Index); (Format, native) = (direct, direct.Name); }
                else Format = asked with { Width = real.Width, Height = real.Height, Fps = real.Fps > 0 ? real.Fps : asked.Fps };
            }
            ReadInfo(native);
        }
        catch { Dispose(); throw; }
        receiver.Begin(reader);
    }

    /// <summary>La capturadora entrega las imágenes comprimidas y aquí se reparten. Si algo no encaja, lo hace el lector de Windows con un solo hilo, como siempre.</summary>
    private bool StartTeam(VideoFormat jpeg)
    {
        try
        {
            using var type = Mf.NativeType(_reader, jpeg.Index);
            _team = new(type, JpegTeam.Size, _receiver.Deliver, _receiver.Drop);
            Mf.SelectFormat(_reader, jpeg.Index);
            (_receiver.Team, Workers) = (_team, JpegTeam.Size);
            return true;
        }
        catch (Exception ex) when (ex is COMException or NotSupportedException or ArgumentException)
        {
            Infrastructure.Log.Warn("No se puede repartir la descompresión: " + ex.Message);
            _team?.Dispose();
            _team = null;
            return false;
        }
    }

    public static VideoStream Open(string path, string? wanted, bool hardware, double limit)
    {
        var source = Mf.OpenDevice(path);
        var arrived = new AutoResetEvent(false);
        var receiver = new Receiver(arrived);
        ComPtr reader;
        try { reader = Mf.CreateViewReader(source, receiver, hardware); }
        catch { Mf.ShutdownSource(source); source.Dispose(); throw; }
        return new(source, reader, receiver, arrived, wanted, device: true, hardware, limit, ViewerFormats.LimitedOnly(path));
    }

    /// <summary>Un archivo de vídeo en lugar de la capturadora, para las pruebas.</summary>
    internal static VideoStream OpenFile(string file, bool hardware = true)
    {
        var arrived = new AutoResetEvent(false);
        var receiver = new Receiver(arrived);
        return new(null, Mf.CreateViewFileReader(file, receiver, hardware), receiver, arrived, null, device: false, hardware);
    }

    private void ReadInfo(string native)
    {
        var type = Mf.CurrentVideoType(_reader);
        (Info, Declared) = (Read(type, native, _limited), (type.Matrix, type.Range, type.Transfer));
    }

    private static FrameInfo Read((string Subtype, int Width, int Height, int CropWidth, int CropHeight, int Stride, uint Matrix, uint Range, uint Transfer) t, string native, bool limited)
    {
        var layout = ViewerFormats.Layout(t.Subtype) ?? throw new NotSupportedException(Tf($"Formato de vídeo no compatible: {t.Subtype}."));
        // Si el dispositivo no lo indica: MJPEG usa el rango completo y la matriz BT.601; el HD sin comprimir, el limitado y BT.709.
        var jpeg = native == "MJPEG";
        var full = !limited && t.Range switch { 1 => true, 2 => false, _ => jpeg };
        var bt709 = t.Matrix switch { 1 => true, 2 => false, _ => native == "HDYC" || !jpeg && t.Height >= 720 };
        // Los 10 bits no implican HDR: muchas capturadoras mandan por ahí la imagen normal. Solo es HDR10 si lo indican.
        return new(layout, t.Width, t.Height, t.CropWidth, t.CropHeight, full, bt709, layout == PixelLayout.Bgra && t.Stride <= 0, layout == PixelLayout.P010 && t.Transfer == 15);
    }

    /// <summary>Quien lo pide debe liberarlo. Null si no hay ninguno nuevo.</summary>
    public (ComPtr Sample, long Arrival)? Take()
    {
        if (_receiver.TypeChanged) { _receiver.TypeChanged = false; ReadInfo(Format?.Name ?? ""); }
        return _receiver.Take();
    }

    public void Dispose()
    {
        _receiver.End();
        _team?.Dispose();
        if (_source is not null) Mf.ShutdownSource(_source);
        _reader.Dispose();
        _source?.Dispose();
    }

    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Receiver(AutoResetEvent arrived) : IMFSourceReaderCallback
    {
        private readonly Lock _gate = new();
        private ComPtr? _reader;
        private nint _latest;
        private long _arrival, _order;
        public JpegTeam? Team;
        public volatile int Failure;
        public volatile bool TypeChanged, Timed;
        public long Received, Skipped, LastArrival;
        /// <summary>Un archivo se lee tan rápido como permita el disco: se respeta su ritmo para que se parezca a una capturadora.</summary>
        public bool Paced;
        private readonly long _start = Stopwatch.GetTimestamp();

        public void Begin(ComPtr reader)
        {
            lock (_gate) _reader = reader;
            if (Mf.RequestSample(reader, Mf.FirstVideoStream) is < 0 and var hr) { Failure = hr; arrived.Set(); }
        }

        public void End()
        {
            lock (_gate) { _reader = null; if (_latest != 0) Marshal.Release(_latest); _latest = 0; }
        }

        public (ComPtr, long)? Take()
        {
            lock (_gate)
            {
                if (_latest == 0) return null;
                var s = new ComPtr(_latest);
                _latest = 0;
                return (s, _arrival);
            }
        }

        public void Mute() { lock (_gate) { _reader = null; (Received, LastArrival) = (0, 0); } }

        public int OnReadSample(int status, uint streamIndex, uint flags, long timestamp, nint sample)
        {
            if (Paced && TimeSpan.FromTicks(timestamp) - Stopwatch.GetElapsedTime(_start) is { Ticks: > 0 } early) Thread.Sleep(early);
            lock (_gate)
            {
                if (_reader is null) return 0;
                if (status < 0 || (flags & (Mf.FlagError | Mf.FlagEndOfStream)) != 0)
                {
                    // Una capturadora no tiene final: si lo anuncia es que se desconectó (MF_E_VIDEO_RECORDING_DEVICE_INVALIDATED). En un archivo sí es el final (MF_E_END_OF_STREAM).
                    Failure = status < 0 ? status : unchecked((int)(!Paced && (flags & Mf.FlagEndOfStream) != 0 ? 0xC00D3EA2 : 0xC00D3E84));
                    _reader = null;
                    arrived.Set();
                    return 0;
                }
                if ((flags & Mf.FlagCurrentTypeChanged) != 0 && Team is null) TypeChanged = true;
                if (sample != 0)
                {
                    var now = Stopwatch.GetTimestamp();
                    // Solo se cree la hora del controlador si es verosímil; algunos la dan en otro reloj o siempre a cero.
                    var captured = (long)(Mf.DeviceTime(sample) * (Stopwatch.Frequency / 1e7));
                    var timed = captured > 0 && now - captured is var age && age >= 0 && age < Stopwatch.Frequency / 4;
                    if (Team is { } team) team.Offer(sample, timed ? captured : now, timed);
                    else { Marshal.AddRef(sample); Keep(sample, timed ? captured : now, timed); }
                }
                if (Mf.RequestSample(_reader, Mf.FirstVideoStream) is < 0 and var hr) { Failure = hr; _reader = null; arrived.Set(); }
            }
            return 0;
        }

        /// <summary>Con el candado puesto.</summary>
        private void Keep(nint sample, long arrival, bool timed)
        {
            if (_latest != 0) { Marshal.Release(_latest); Interlocked.Increment(ref Skipped); }
            (_latest, _arrival, Timed, LastArrival) = (sample, arrival, timed, Stopwatch.GetTimestamp());
            Received++;
            arrived.Set();
        }

        /// <summary>Una imagen recién descomprimida. Si ya hay otra posterior, llega tarde y se descarta.</summary>
        public void Deliver(nint sample, long arrival, bool timed, long order)
        {
            lock (_gate)
            {
                if (_reader is not null && order > _order) { _order = order; Keep(sample, arrival, timed); return; }
                if (_reader is not null) Interlocked.Increment(ref Skipped);
            }
            Marshal.Release(sample);
        }

        public void Drop() => Interlocked.Increment(ref Skipped);

        public int OnFlush(uint streamIndex) => 0;
        public int OnEvent(uint streamIndex, nint mediaEvent) => 0;
    }
}
