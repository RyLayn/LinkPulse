using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Switch2Presence.Core.Viewer;

[StructLayout(LayoutKind.Sequential)]
internal struct AudioClientProperties { public uint Size; public int Offload, Category; public uint Options; }

[ComImport, Guid("7ED4EE07-8E67-4CD4-8C1A-2B7A5987AD42"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IAudioClient3
{
    [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, nint format, nint session);
    void GetBufferSize(out uint frames);
    void GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int mode, nint format, nint closest);
    void GetMixFormat(out nint format);
    void GetDevicePeriod(out long normal, out long minimum);
    void Start();
    [PreserveSig] int Stop();
    void Reset();
    void SetEventHandle(nint handle);
    void GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    void IsOffloadCapable(int category, out int capable);
    [PreserveSig] int SetClientProperties(in AudioClientProperties properties);
    void GetBufferSizeLimits(nint format, int events, out long min, out long max);
    [PreserveSig] int GetSharedModeEnginePeriod(nint format, out uint normal, out uint fundamental, out uint min, out uint max);
    [PreserveSig] int GetCurrentSharedModeEnginePeriod(out nint format, out uint period);
    [PreserveSig] int InitializeSharedAudioStream(uint flags, uint period, nint format, nint session);
}

[ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal unsafe interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out byte* data, out uint frames, out uint flags, long* devicePosition, long* clock);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal unsafe interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint frames, out byte* data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
}

/// <summary>Lleva el sonido de la capturadora a los altavoces elegidos con el menor retraso que permite el modo compartido de Windows.</summary>
internal sealed unsafe partial class AudioLink : IDisposable
{
    private const int InUse = unchecked((int)0x8889000A); // AUDCLNT_E_DEVICE_IN_USE
    private const uint EventCallback = 0x40000, Loopback = 0x20000, Silent = 2;
    private readonly Thread _thread;
    private readonly EventWaitHandle _stop = new(false, EventResetMode.ManualReset), _captured = new(false, EventResetMode.AutoReset), _wanted = new(false, EventResetMode.AutoReset);
    private readonly string _input;
    private readonly string? _output;
    private readonly bool _loopback, _paired, _own;
    private AudioBuffer? _buffer;

    public volatile float Volume;
    /// <summary>Recibe también el sonido, sin volumen, para los clips. El retraso elegido lo aplican al guardar.</summary>
    public volatile ClipRecorder? Clips;
    /// <summary>Milisegundos que se retrasa el sonido a propósito.</summary>
    public volatile int DelayMs;
    /// <summary>Salida en uso; con «predeterminada» puede cambiar en Windows y hay que volver a abrir.</summary>
    public volatile string? OutputId;
    public volatile string? OutputName;
    public volatile bool Bluetooth, Running;
    public volatile Exception? Error;
    public long Captured, Played;
    private double _outMs;
    private long _lastPacket;
    /// <summary>Cómo se recibe y se entrega el sonido, para el diagnóstico.</summary>
    public volatile string Path = "";
    /// <summary>Retraso medio que añade la aplicación, desde que entra el sonido hasta que se entrega a Windows y este lo recoge. No incluye el del altavoz.</summary>
    public double LatencyMs => Running && _buffer is { } b ? b.AverageMs + _outMs : 0;
    public int Underruns => _buffer?.Underruns ?? 0;
    public int Trims => _buffer?.Trims ?? 0;

    [LibraryImport("avrt.dll", StringMarshalling = StringMarshalling.Utf16)] internal static partial nint AvSetMmThreadCharacteristicsW(string task, ref uint index);
    [LibraryImport("avrt.dll")] internal static partial int AvRevertMmThreadCharacteristics(nint handle);

    /// <param name="output">Null: la predeterminada de Windows.</param>
    /// <param name="loopback">Solo para pruebas: escucha lo que suena por una salida en vez de una entrada.</param>
    /// <param name="paired">La capturadora anuncia un canal a 96 kHz, pero manda dos a 48 kHz (<see cref="AudioDevices.PairsStereo"/>).</param>
    /// <param name="own">Es el sonido de la capturadora: se puede reservar. Un micrófono elegido a mano no, porque Discord se quedaría sin él.</param>
    public AudioLink(string input, string? output, float volume, bool loopback = false, bool paired = false, bool own = false)
    {
        (_input, _output, Volume, _loopback, _paired, _own) = (input, output, volume, loopback, paired, own);
        _thread = new Thread(Run) { IsBackground = true, Name = "Sonido de la consola" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
    }

    private void Run()
    {
        uint index = 0;
        var priority = AvSetMmThreadCharacteristicsW("Pro Audio", ref index);
        try
        {
            // La entrada de la capturadora se pide en exclusiva: Windows deja de juntar bloques de 10 ms. Si no puede ser, compartida.
            for (var attempt = 0; ; attempt++)
            {
                try { if (!_own || _loopback || _paired || !Play(exclusive: true)) Play(exclusive: false); break; }
                // Al cambiar de modo, el controlador puede tardar un instante en soltar la entrada anterior.
                catch (COMException ex) when (ex.HResult == InUse && attempt < 6) { if (_stop.WaitOne(150)) break; }
            }
        }
        catch (Exception ex) { Error = ex; }
        finally { if (priority != 0) AvRevertMmThreadCharacteristics(priority); }
    }

    /// <returns>False si la entrada en exclusiva no se pudo abrir o no trae sonido.</returns>
    private bool Play(bool exclusive)
    {
        Stream? input = null, output = null;
        try
        {
            var devices = AudioDevices.Enumerator();
            Marshal.ThrowExceptionForHR(devices.GetDevice(_input, out var from));
            if (_output is null || devices.GetDevice(_output, out var to) < 0) Marshal.ThrowExceptionForHR(devices.GetDefaultAudioEndpoint(0, 0, out to));
            var info = AudioDevices.Describe(to);
            (OutputId, OutputName, Bluetooth) = (info.Id, info.Name, info.Bluetooth);
            if (_loopback) input = new Stream(from, _captured, Loopback, raw: false);
            else if (exclusive)
            {
                try { input = new Stream(from, _captured); }
                catch (Exception ex) when (ex is COMException or ArgumentException or NotSupportedException or UnauthorizedAccessException) { return false; }
            }
            else
            {
                try { input = new Stream(from, _captured, 0, raw: true); }
                catch (Exception ex) when (ex is COMException or ArgumentException) { input = new Stream(from, _captured, 0, raw: false); } // Hay controladores que no lo admiten.
            }
            output = new Stream(to, _wanted, 0, raw: false);
            var capture = (IAudioCaptureClient)input.Service(typeof(IAudioCaptureClient).GUID);
            var render = (IAudioRenderClient)output.Service(typeof(IAudioRenderClient).GUID);
            var pairs = _paired && input is { Channels: 1, Rate: 96000 } ? new StereoPairs() : null;
            _buffer = new AudioBuffer(pairs is null ? input.Rate : 48000, output.Rate, input.PeriodMs + output.PeriodMs + 3); // Aguanta un paquete que llegue justo tarde.
            // Con bloques de 10 ms hay tiempo de sobra para rellenar uno tras cada aviso; con los cortos se guardan dos.
            var margin = new OutputMargin(output.PeriodMs);
            uint Keep() => (uint)Math.Min(output.BufferFrames, output.PeriodFrames * margin.Periods);
            void Describe() => (_outMs, Path) = (1000.0 * Keep() / output.Rate, $"entrada {(exclusive ? "exclusiva" : "compartida")} de {input.PeriodMs:0.#} ms, salida de {output.PeriodMs:0.#} ms x{margin.Periods}");
            Describe();
            var mix = new float[input.Rate * 2];
            var play = new float[output.BufferFrames * 2];
            Fill(output, render, Keep(), play, input.PeriodMs);
            input.Client.Start();
            output.Client.Start();
            Running = true;
            var (opened, filled) = (Stopwatch.GetTimestamp(), Stopwatch.GetTimestamp());
            WaitHandle[] waits = [_stop, _captured, _wanted];
            while (true)
            {
                switch (WaitHandle.WaitAny(waits, 2000))
                {
                    case 0: return true;
                    case 1: Drain(input, capture, mix, pairs, exclusive); break;
                    case 2:
                        if (!exclusive) Drain(input, capture, mix, pairs, false);
                        var gap = Stopwatch.GetElapsedTime(filled).TotalMilliseconds;
                        filled = Stopwatch.GetTimestamp();
                        if (margin.Step(gap, Stopwatch.GetElapsedTime(opened).TotalSeconds)) Describe();
                        Fill(output, render, Keep(), play, input.PeriodMs);
                        break;
                }
                // Si cambia el formato de los altavoces o se desconectan, dejan de pedir sonido sin avisar: se abre todo de nuevo.
                if (Stopwatch.GetElapsedTime(filled).TotalSeconds > 2)
                {
                    Marshal.ThrowExceptionForHR(output.Client.GetCurrentPadding(out _));
                    throw new COMException(Tr("La salida de audio dejó de responder."), unchecked((int)0x88890004));
                }
                // En exclusiva solo se sabe que algo va mal porque dejan de llegar bloques. Si se desconectó, esto lo dice; si no, se sigue en compartida.
                if (exclusive && Stopwatch.GetElapsedTime(_lastPacket == 0 ? opened : _lastPacket).TotalSeconds > (_lastPacket == 0 ? 1 : 3))
                {
                    Marshal.ThrowExceptionForHR(input.Client.GetCurrentPadding(out _));
                    return false;
                }
            }
        }
        finally
        {
            Running = false;
            input?.Dispose();
            output?.Dispose();
        }
    }

    private void Drain(Stream s, IAudioCaptureClient capture, float[] mix, StereoPairs? pairs, bool exclusive)
    {
        while (true)
        {
            uint frames = 0;
            // En exclusiva hay un bloque por aviso, y Windows no permite preguntar cuánto queda.
            if (!exclusive) { Marshal.ThrowExceptionForHR(capture.GetNextPacketSize(out frames)); if (frames == 0) return; }
            Marshal.ThrowExceptionForHR(capture.GetBuffer(out var data, out frames, out var flags, null, null));
            if (frames == 0) return;
            var count = Math.Min((int)frames, mix.Length / 2);
            if ((flags & Silent) != 0) Array.Clear(mix, 0, count * 2); else s.ToStereo(data, count, mix);
            capture.ReleaseBuffer(frames);
            if (pairs is not null) count = pairs.Join(mix, count);
            _buffer!.Write(mix.AsSpan(0, count * 2));
            Clips?.AddSound(mix.AsSpan(0, count * 2), pairs is null ? s.Rate : 48000);
            Captured += count;
            _lastPacket = Stopwatch.GetTimestamp();
            if (exclusive) return;
        }
    }

    private void Fill(Stream s, IAudioRenderClient render, uint keep, float[] play, double packetMs)
    {
        Marshal.ThrowExceptionForHR(s.Client.GetCurrentPadding(out var padding));
        if (padding >= keep) return;
        var frames = keep - padding;
        Marshal.ThrowExceptionForHR(render.GetBuffer(frames, out var data));
        var span = play.AsSpan(0, (int)frames * 2);
        _buffer!.DelayMs = DelayMs;
        _buffer.Read(span, Volume, _lastPacket == 0 ? 0 : Math.Min(Stopwatch.GetElapsedTime(_lastPacket).TotalMilliseconds, packetMs));
        s.FromStereo(span, data);
        render.ReleaseBuffer(frames, 0);
        Played += frames;
    }

    public void Dispose()
    {
        _stop.Set();
        if (_thread.Join(3000)) { _stop.Dispose(); _captured.Dispose(); _wanted.Dispose(); }
    }

    /// <summary>Una entrada o salida abierta en el formato propio de Windows, con el periodo más corto que admita.</summary>
    private sealed class Stream : IDisposable
    {
        private enum Kind { Float32, Int16, Int32 }
        private readonly Kind _kind;
        private readonly int _channels;
        public IAudioClient3 Client { get; }
        public int Channels => _channels;
        public int Rate { get; }
        public int PeriodFrames { get; }
        public int BufferFrames { get; }
        public double PeriodMs => 1000.0 * PeriodFrames / Rate;

        public Stream(IMMDevice device, EventWaitHandle signal, uint flags, bool raw)
        {
            device.Activate(typeof(IAudioClient3).GUID, 1, 0, out var client);
            Client = (IAudioClient3)client;
            nint format = 0;
            try
            {
                if (raw) Raw(Client);
                Client.GetMixFormat(out format);
                var p = (byte*)format; // WAVEFORMATEX, con el subformato en el byte 24 si es extensible.
                int tag = *(ushort*)p, bits = *(ushort*)(p + 14);
                if (tag == 0xFFFE) tag = *(ushort*)(p + 24);
                (_channels, Rate) = (*(ushort*)(p + 2), *(int*)(p + 4));
                _kind = (tag, bits) switch { (3, 32) => Kind.Float32, (1, 16) => Kind.Int16, (1, 32) => Kind.Int32, _ => throw new NotSupportedException(Tf($"Formato de sonido no compatible ({tag}, {bits} bits).")) };
                // El periodo corto no existe al escuchar una salida, y algunos controladores lo rechazan: entonces, el normal.
                if (flags == 0 && Client.GetSharedModeEnginePeriod(format, out _, out _, out var min, out _) >= 0 && Client.InitializeSharedAudioStream(EventCallback, min, format, 0) >= 0) PeriodFrames = (int)min;
                else
                {
                    if (flags == 0) { Marshal.FinalReleaseComObject(Client); device.Activate(typeof(IAudioClient3).GUID, 1, 0, out client); Client = (IAudioClient3)client; if (raw) Raw(Client); }
                    Marshal.ThrowExceptionForHR(Client.Initialize(0, EventCallback | flags, 0, 0, format, 0));
                    Client.GetDevicePeriod(out var normal, out _);
                    PeriodFrames = (int)(normal * Rate / 10_000_000);
                }
            }
            catch { Marshal.FinalReleaseComObject(Client); throw; }
            finally { Marshal.FreeCoTaskMem(format); }
            Client.GetBufferSize(out var frames);
            BufferFrames = (int)frames;
            Client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
        }

        /// <summary>Entrada en exclusiva, en estéreo de 16 bits y con bloques de unos 3 ms.</summary>
        public Stream(IMMDevice device, EventWaitHandle signal)
        {
            const uint Exclusive = 1;
            const int NotAligned = unchecked((int)0x88890019);
            device.Activate(typeof(IAudioClient3).GUID, 1, 0, out var client);
            Client = (IAudioClient3)client;
            Client.GetMixFormat(out var mix);
            Rate = *(int*)((byte*)mix + 4);
            Marshal.FreeCoTaskMem(mix);
            (_channels, _kind) = (2, Kind.Int16);
            var format = stackalloc byte[18]; // WAVEFORMATEX
            new Span<byte>(format, 18).Clear();
            (*(ushort*)format, *(ushort*)(format + 2), *(int*)(format + 4), *(int*)(format + 8), *(ushort*)(format + 12), *(ushort*)(format + 14)) = (1, 2, Rate, Rate * 4, 4, 16);
            Client.GetDevicePeriod(out _, out var min);
            var period = Math.Max(min, 30_000);
            var hr = Client.Initialize((int)Exclusive, EventCallback, period, period, (nint)format, 0);
            uint frames;
            if (hr == NotAligned)
            {
                Client.GetBufferSize(out frames);
                period = (long)(10_000_000.0 * frames / Rate + 0.5);
                Marshal.ReleaseComObject(Client);
                device.Activate(typeof(IAudioClient3).GUID, 1, 0, out client);
                Client = (IAudioClient3)client;
                hr = Client.Initialize((int)Exclusive, EventCallback, period, period, (nint)format, 0);
            }
            if (hr < 0) { Marshal.ReleaseComObject(Client); Marshal.ThrowExceptionForHR(hr); }
            Client.GetBufferSize(out frames);
            BufferFrames = PeriodFrames = (int)frames;
            Client.SetEventHandle(signal.SafeWaitHandle.DangerousGetHandle());
        }

        /// <summary>Pide el sonido tal cual. Windows trata las entradas como micrófonos y podría aplicarles supresión de ruido, que estropea la música y añade retraso.</summary>
        private static unsafe void Raw(IAudioClient3 client) => client.SetClientProperties(new AudioClientProperties { Size = (uint)sizeof(AudioClientProperties), Options = 1 });

        private object? _service;
        public object Service(Guid iid) { Client.GetService(iid, out var s); return _service = s; }

        public void ToStereo(byte* data, int frames, float[] to)
        {
            var second = _channels > 1 ? 1 : 0;
            for (var i = 0; i < frames; i++)
            {
                to[i * 2] = Sample(data, i * _channels);
                to[i * 2 + 1] = Sample(data, i * _channels + second);
            }
        }

        private float Sample(byte* data, int i) => _kind switch { Kind.Float32 => ((float*)data)[i], Kind.Int16 => ((short*)data)[i] / 32768f, _ => ((int*)data)[i] / 2147483648f };

        public void FromStereo(ReadOnlySpan<float> from, byte* data)
        {
            for (var i = 0; i < from.Length / 2; i++)
                for (var c = 0; c < _channels; c++)
                {
                    var v = _channels == 1 ? (from[i * 2] + from[i * 2 + 1]) / 2 : c < 2 ? from[i * 2 + c] : 0;
                    v = Math.Clamp(v, -1, 1);
                    var at = i * _channels + c;
                    switch (_kind) { case Kind.Float32: ((float*)data)[at] = v; break; case Kind.Int16: ((short*)data)[at] = (short)(v * 32767); break; default: ((int*)data)[at] = (int)(v * 2147483000.0); break; }
                }
        }

        /// <summary>También hay que soltar el servicio: mientras quede uno, Windows mantiene el equipo ocupado y en exclusiva nadie más puede abrirlo, ni LinkPulse.</summary>
        public void Dispose()
        {
            Client.Stop();
            if (_service is not null) Marshal.FinalReleaseComObject(_service);
            Marshal.FinalReleaseComObject(Client);
        }
    }
}
