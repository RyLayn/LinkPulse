using System.Collections.Concurrent;
using System.Diagnostics;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Viewer;

/// <summary>
/// Conserva en memoria los últimos segundos de imagen, ya comprimidos, y de sonido. Al disco solo va lo que el usuario guarda.
/// El vídeo se comprime por tramos independientes: así se descartan los viejos y se juntan los demás sin volver a comprimir.
/// </summary>
internal sealed class ClipRecorder : IDisposable
{
    private const int Queue = 24;
    private static readonly long Tick = Stopwatch.Frequency;
    private sealed class Segment { public required ComPtr Memory; public long Start, End; }
    private readonly record struct Item(byte[]? Frame, long Time, TaskCompletionSource<(List<Segment>, long End)>? Cut);

    private readonly BlockingCollection<Item> _items = new(Queue * 4);
    private readonly ConcurrentBag<byte[]> _free = [];
    private readonly Thread _thread;
    private readonly Lock _gate = new();
    private readonly List<Segment> _segments = [];
    private readonly Queue<(long Start, short[] Data)> _sound = new();
    private readonly SemaphoreSlim _saving = new(1);
    private readonly bool _hardware;
    private readonly int _segmentSeconds;
    private volatile bool _stop;
    private int _frames;
    private long _soundEnd;
    /// <summary>Cuánto se va separando el reloj de la capturadora del reloj del PC, suavizado.</summary>
    private double _drift;
    private double _phase;
    private float _lastL, _lastR;

    public int Width { get; }
    public int Height { get; }
    public int MaxFps { get; }
    public volatile int Seconds;
    /// <summary>Lo que se retrasa el sonido a propósito: el clip debe quedar como se oye.</summary>
    public volatile int SoundDelayMs;
    public volatile Exception? Error;
    /// <summary>Fotogramas que no dio tiempo a comprimir.</summary>
    public int Dropped;
    /// <summary>Lo más que se tardó en empezar un tramo nuevo, en milisegundos.</summary>
    public double WorstSwitch { get; private set; }

    /// <param name="size">Tamaño del vídeo. Se guarda como mucho a 1080p.</param>
    public ClipRecorder((int W, int H) size, int seconds, bool? hardware = null, int segmentSeconds = 5)
    {
        (Width, Height) = FrameTap.Fit((size.W & ~1, size.H & ~1), 1920, 1080);
        (Seconds, _segmentSeconds) = (seconds, segmentSeconds);
        _hardware = hardware ?? Mf.HardwareEncoder();
        MaxFps = _hardware ? 60 : 30; // Sin ayuda de la gráfica, 60 por segundo ocuparían medio procesador.
        _thread = new Thread(Run) { IsBackground = true, Name = "Clips de la consola", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    public byte[] Rent() => _free.TryTake(out var b) ? b : new byte[Width * Height * 3 / 2];
    public void Return(byte[] data) => _free.Add(data);

    /// <summary>Desde el hilo de la imagen: nunca espera.</summary>
    public void Add(byte[] frame, long time)
    {
        if (_stop || Error is not null || Volatile.Read(ref _frames) >= Queue || !Offer(new(frame, time, null), 0)) { Interlocked.Increment(ref Dropped); Return(frame); return; }
        Interlocked.Increment(ref _frames);
    }

    /// <summary>Se puede estar cerrando desde otro hilo.</summary>
    private bool Offer(Item item, int wait) { try { return _items.TryAdd(item, wait); } catch (InvalidOperationException) { return false; } }

    /// <summary>Sonido estéreo recién llegado, antes de aplicar el volumen.</summary>
    public void AddSound(ReadOnlySpan<float> stereo, int rate)
    {
        if (_stop || stereo.Length == 0) return;
        var frames = stereo.Length / 2;
        var now = Stopwatch.GetTimestamp();
        var start = now - (long)((double)frames / rate * Tick);
        // Los avisos llegan con algo de irregularidad: mientras no haya un corte de verdad, un bloque sigue al anterior.
        if (Math.Abs(start - _soundEnd) < Tick * 0.06) { _drift += (start - _soundEnd - _drift) * 0.02; start = _soundEnd; }
        else (_phase, _lastL, _lastR, _drift) = (0, 0, 0, 0);
        var data = rate == 48000 ? new short[frames * 2] : Resample(stereo, rate);
        if (rate == 48000) for (var i = 0; i < data.Length; i++) data[i] = Short(stereo[i]);
        // Se corrige poco a poco, una muestra por bloque como mucho: no se oye y el sonido no se separa de la imagen.
        if (_drift > Tick * 0.004) { data = [.. data, data[^2], data[^1]]; _drift -= Tick / 48000.0; }
        else if (_drift < -Tick * 0.004 && data.Length > 4) { data = data[..^2]; _drift += Tick / 48000.0; }
        _soundEnd = start + (long)(data.Length / 2 / 48000.0 * Tick);
        lock (_gate)
        {
            _sound.Enqueue((start, data));
            while (_sound.Count > 0 && now - _sound.Peek().Start > (Seconds + 3 * _segmentSeconds) * Tick) _sound.Dequeue();
        }
    }

    private static short Short(float v) => (short)(Math.Clamp(v, -1, 1) * 32767);

    private short[] Resample(ReadOnlySpan<float> s, int rate)
    {
        var step = rate / 48000.0;
        var frames = s.Length / 2;
        var output = new List<short>((int)(frames / step + 2) * 2);
        // La posición 0 es la última muestra del bloque anterior.
        for (; _phase < frames; _phase += step)
        {
            var i = (int)_phase;
            var f = (float)(_phase - i);
            float l0 = i == 0 ? _lastL : s[i * 2 - 2], r0 = i == 0 ? _lastR : s[i * 2 - 1];
            output.Add(Short(l0 + (s[i * 2] - l0) * f));
            output.Add(Short(r0 + (s[i * 2 + 1] - r0) * f));
        }
        _phase -= frames;
        (_lastL, _lastR) = (s[^2], s[^1]);
        return [.. output];
    }

    private void Run()
    {
        Segment? now = null;
        var last = 0L;
        ComPtr? writer = null;
        uint stream = 0;
        // Abrir el compresor tarda unas décimas: el siguiente se prepara aparte, antes de que haga falta.
        Task<(ComPtr Memory, ComPtr Writer, uint Stream)>? next = null;
        void Open(long time)
        {
            (var memory, writer, stream) = (next ?? Task.Run(Prepare)).GetAwaiter().GetResult();
            next = null;
            now = new() { Memory = memory, Start = time, End = time };
        }
        void Close(long end)
        {
            if (writer is null || now is null) return;
            Mf.Finish(writer);
            writer.Dispose();
            (now.End, last, writer) = (end, end, null);
            lock (_gate)
            {
                _segments.Add(now);
                // Se conserva siempre lo pedido, además del tramo en curso.
                while (_segments.Count > 1 && end - _segments[1].Start >= Seconds * Tick) { _segments[0].Memory.Dispose(); _segments.RemoveAt(0); }
            }
            now = null;
        }
        try
        {
            foreach (var item in _items.GetConsumingEnumerable())
            {
                if (_stop) { item.Cut?.TrySetCanceled(); break; }
                if (item.Cut is { } cut)
                {
                    Close(now is null ? 0 : now.End + Tick / MaxFps);
                    // Cada tramo lleva una referencia propia: puede salir de la lista mientras se escribe el archivo.
                    lock (_gate) cut.TrySetResult(([.. _segments.Select(s => { System.Runtime.InteropServices.Marshal.AddRef(s.Memory.Ptr); return new Segment { Memory = new(s.Memory.Ptr), Start = s.Start, End = s.End }; })], 0));
                    continue;
                }
                Interlocked.Decrement(ref _frames);
                // Sin imagen un buen rato, por ejemplo tras suspender el PC, lo de antes ya no son «los últimos segundos».
                if ((now?.End ?? last) is > 0 and var seen && item.Time - seen > 5 * Tick)
                {
                    if (now is not null) Close(now.End + Tick / MaxFps);
                    lock (_gate) { foreach (var s in _segments) s.Memory.Dispose(); _segments.Clear(); }
                }
                if (now is not null && next is null && item.Time - now.Start >= _segmentSeconds * Tick / 2) next = Task.Run(Prepare);
                if (now is null || item.Time - now.Start >= _segmentSeconds * Tick)
                {
                    var (t, first) = (Stopwatch.GetTimestamp(), WorstSwitch == 0);
                    Close(item.Time);
                    Open(item.Time);
                    WorstSwitch = first ? 0.01 : Math.Max(WorstSwitch, Stopwatch.GetElapsedTime(t).TotalMilliseconds); // El primero no corta nada.
                }
                using (var sample = Mf.CreateSample(item.Frame, Units(item.Time - now!.Start), 10_000_000 / MaxFps)) Mf.Write(writer!, stream, sample);
                now.End = item.Time;
                Return(item.Frame!);
            }
        }
        catch (Exception ex) { Error = ex; Log.Warn($"Clips: 0x{ex.HResult:X8} {ex.Message}"); }
        finally
        {
            _stop = true;
            writer?.Dispose();
            now?.Memory.Dispose();
            try { if (next?.GetAwaiter().GetResult() is { } unused) { unused.Writer.Dispose(); unused.Memory.Dispose(); } } catch (Exception) { } // Ya se avisó del fallo, o se iba a cerrar.
            lock (_gate) { foreach (var s in _segments) s.Memory.Dispose(); _segments.Clear(); _sound.Clear(); }
            while (_items.TryTake(out var left)) left.Cut?.TrySetCanceled();
        }
    }

    private (ComPtr, ComPtr, uint) Prepare()
    {
        var memory = Mf.MemoryStream();
        ComPtr? writer = null;
        try
        {
            writer = Mf.CreateWriter(null, memory, _hardware);
            var stream = Mf.AddVideo(writer, Width, Height, MaxFps, Math.Clamp((int)(Width * Height * (long)MaxFps / 8), 2_000_000, 16_000_000));
            Mf.BeginWriting(writer);
            return (memory, writer, stream);
        }
        catch { writer?.Dispose(); memory.Dispose(); throw; }
    }

    private static long Units(long ticks) => (long)(ticks * (10_000_000.0 / Tick));

    /// <summary>Guarda en un MP4 los últimos segundos. Devuelve lo que dura.</summary>
    public async Task<TimeSpan> SaveAsync(string file)
    {
        await _saving.WaitAsync().ConfigureAwait(false);
        try
        {
            var cut = new TaskCompletionSource<(List<Segment>, long)>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (_stop || !Offer(new(null, 0, cut), 1000)) throw Error ?? new InvalidOperationException(Tr("Los clips no están en marcha."));
            List<Segment> segments;
            try { (segments, _) = await cut.Task.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                _ = cut.Task.ContinueWith(t => { foreach (var s in t.Result.Item1) s.Memory.Dispose(); }, TaskContinuationOptions.OnlyOnRanToCompletion);
                throw new InvalidOperationException(Tr("Los clips no están en marcha."), ex);
            }
            try
            {
                if (segments.Count == 0) throw new InvalidOperationException(Tr("Todavía no hay nada que guardar. Espera unos segundos."));
                (long Start, short[] Data)[] sound;
                var late = SoundDelayMs * Tick / 1000;
                lock (_gate) sound = [.. _sound.Select(s => (s.Start + late, s.Data))];
                return await Task.Run(() => Write(file, segments, sound)).ConfigureAwait(false);
            }
            finally { foreach (var s in segments) s.Memory.Dispose(); }
        }
        finally { _saving.Release(); }
    }

    private static TimeSpan Write(string file, List<Segment> segments, (long Start, short[] Data)[] sound)
    {
        var (start, end) = (segments[0].Start, segments[^1].End);
        var part = file + ".part";
        // Uno a medias solo queda si se apagó el equipo mientras se escribía.
        try { foreach (var old in Directory.EnumerateFiles(Path.GetDirectoryName(file)!, "*.mp4.part")) if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddHours(-1)) File.Delete(old); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        var pcm = Join(sound, start, end);
        try
        {
            using (var writer = Mf.CreateWriter(part, null, false))
            {
                uint video = 0, audio = 0;
                var written = 0;
                // El sonido se escribe a la par de la imagen, para que el archivo se pueda abrir por cualquier punto.
                void Sound(long until)
                {
                    while (written < pcm.Length / 2 && written * 10_000_000L / 48000 <= until)
                    {
                        var n = Math.Min(4800, pcm.Length / 2 - written);
                        using var s = Mf.CreateSample(System.Runtime.InteropServices.MemoryMarshal.AsBytes(pcm.AsSpan(written * 2, n * 2)), written * 10_000_000L / 48000, n * 10_000_000L / 48000);
                        Mf.Write(writer, audio, s);
                        written += n;
                    }
                }
                for (var i = 0; i < segments.Count; i++)
                {
                    using var reader = Mf.OpenMemory(segments[i].Memory);
                    if (i == 0)
                    {
                        using var type = Mf.NativeType(reader, 0);
                        video = Mf.AddStream(writer, type, type);
                        if (pcm.Length > 0) audio = Mf.AddAudio(writer);
                        Mf.BeginWriting(writer);
                    }
                    while (Mf.ReadNext(reader, Units(segments[i].Start - start)) is { } next)
                        using (next.Sample) { Sound(next.Time); Mf.Write(writer, video, next.Sample); }
                }
                Sound(long.MaxValue);
                Mf.Finish(writer);
            }
            File.Move(part, file, overwrite: false);
        }
        finally { try { File.Delete(part); } catch (IOException) { } }
        return TimeSpan.FromSeconds((double)(end - start) / Tick);
    }

    /// <summary>Pone cada bloque en su momento. Donde no llegó sonido queda silencio; sin ningún bloque, el clip va sin sonido.</summary>
    internal static short[] Join((long Start, short[] Data)[] sound, long start, long end)
    {
        if (!sound.Any(s => s.Start < end && s.Start + s.Data.Length / 2 / 48000.0 * Tick > start)) return [];
        var pcm = new short[(int)((double)(end - start) / Tick * 48000) * 2];
        foreach (var (at, data) in sound)
        {
            var to = (long)Math.Round((double)(at - start) / Tick * 48000) * 2;
            var from = to < 0 ? -to : 0;
            to += from;
            var n = Math.Min(data.Length - from, pcm.Length - to);
            if (n > 0) Array.Copy(data, from, pcm, to, n);
        }
        return pcm;
    }

    public void Dispose()
    {
        _stop = true;
        _items.CompleteAdding();
        _thread.Join(5000);
        if (_saving.Wait(10000)) _saving.Release(); // Un clip a medio escribir se termina antes de salir.
    }
}
