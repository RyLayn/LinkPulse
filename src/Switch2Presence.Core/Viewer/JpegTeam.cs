using System.Runtime.InteropServices;
using Switch2Presence.Core.Capture;

namespace Switch2Presence.Core.Viewer;

/// <summary>
/// Reparte las imágenes comprimidas entre varios hilos. Con uno solo, un procesador que baja de velocidad no llega a 120 por segundo aunque le sobren núcleos.
/// </summary>
internal sealed class JpegTeam : IDisposable
{
    private readonly Lock _gate = new();
    private readonly SemaphoreSlim _work = new(0);
    private readonly List<JpegDecoder> _decoders = [];
    private readonly List<Thread> _threads = [];
    private readonly Action<nint, long, bool, long> _done;
    private readonly Action _dropped;
    private (nint Sample, long Arrival, bool Timed, long Order) _next;
    private long _order;
    private volatile bool _stop;

    public JpegDecoder First => _decoders[0];

    /// <param name="done">Recibe la imagen, que debe liberar, su hora, si la hora es la de la capturadora y su número de orden. Puede llegar desde varios hilos y desordenado.</param>
    /// <param name="dropped">Se descartó una por falta de tiempo.</param>
    public JpegTeam(ComPtr input, int size, Action<nint, long, bool, long> done, Action dropped)
    {
        (_done, _dropped) = (done, dropped);
        try { for (var i = 0; i < size; i++) _decoders.Add(new(input)); }
        catch { foreach (var d in _decoders) d.Dispose(); throw; }
        foreach (var d in _decoders)
        {
            var t = new Thread(() => Run(d)) { IsBackground = true, Name = "Descompresión de la consola", Priority = ThreadPriority.AboveNormal };
            _threads.Add(t);
            t.Start();
        }
    }

    public static int Size => Math.Clamp(Environment.ProcessorCount / 2, 2, 6);

    /// <summary>Entrega una imagen comprimida. Si todos están ocupados, solo espera la última.</summary>
    public void Offer(nint sample, long arrival, bool timed)
    {
        nint old;
        lock (_gate)
        {
            if (_stop) return;
            Marshal.AddRef(sample);
            old = _next.Sample;
            _next = (sample, arrival, timed, ++_order);
        }
        if (old == 0) _work.Release();
        else { Marshal.Release(old); _dropped(); }
    }

    private void Run(JpegDecoder decoder)
    {
        while (true)
        {
            _work.Wait();
            if (_stop) return;
            (nint Sample, long Arrival, bool Timed, long Order) job;
            lock (_gate) (job, _next) = (_next, default);
            if (job.Sample == 0) continue;
            using var packed = new ComPtr(job.Sample);
            ComPtr? image;
            try { image = decoder.Decode(packed); }
            catch (Exception ex) when (ex is COMException or OutOfMemoryException) { image = null; } // Sin memoria para esta imagen: se intenta con la siguiente.
            if (image is null) { _dropped(); continue; }
            using (image) { Marshal.AddRef(image.Ptr); _done(image.Ptr, job.Arrival, job.Timed, job.Order); }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _stop = true;
            if (_next.Sample != 0) Marshal.Release(_next.Sample);
            _next = default;
        }
        _work.Release(_threads.Count);
        foreach (var t in _threads) t.Join();
        foreach (var d in _decoders) d.Dispose();
        _work.Dispose();
    }
}
