using System.Diagnostics;
using System.Runtime.InteropServices;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using static Vortice.Direct3D11.D3D11;

namespace Switch2Presence.Core.Viewer;

/// <summary>Dibuja el vídeo en una ventana de Windows desde su propio hilo, en cuanto llega cada fotograma y sin esperar al refresco.</summary>
internal sealed unsafe partial class VideoWindow : IDisposable
{
    private readonly nint _window;
    private readonly VideoStream _stream;
    private readonly Thread _thread;
    private readonly double[] _delays = new double[120];
    private int _delayCount;
    private volatile bool _stop;
    private volatile Picture _picture;
    private volatile int _range, _matrix;

    private readonly System.Collections.Concurrent.ConcurrentQueue<FrameTap.Request> _requests = new();
    /// <summary>Si no es null, recibe las imágenes para poder guardar los últimos segundos.</summary>
    public volatile ClipRecorder? Clips;

    public volatile Exception? Error;
    public long Shown;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] private static partial int IsIconic(nint window);
    [LibraryImport("user32.dll")] private static partial nint GetAncestor(nint window, uint flags);
    [LibraryImport("user32.dll")] private static partial int GetClientRect(nint window, out Rect rect);

    public VideoWindow(nint window, VideoStream stream, Picture picture, ColorRange range, ColorMatrix matrix)
    {
        (_window, _stream, _picture, _range, _matrix) = (window, stream, picture, (int)range, (int)matrix);
        _thread = new Thread(Run) { IsBackground = true, Name = "Imagen de la consola", Priority = ThreadPriority.Highest /* Sin clase multimedia (MMCSS): Windows puede bajar la frecuencia del procesador a esos hilos. */ };
        _thread.Start();
    }

    public void Set(Picture picture, ColorRange range, ColorMatrix matrix) { (_picture, _range, _matrix) = (picture, (int)range, (int)matrix); _stream.Arrived.Set(); }
    /// <summary>La ventana cambió de tamaño.</summary>
    public void Redraw() => _stream.Arrived.Set();

    /// <summary>La imagen que se está viendo, con sus ajustes y sin agrandarla.</summary>
    public Task<Shot> ShotAsync(int maxWidth = int.MaxValue, int maxHeight = int.MaxValue)
    {
        var done = new TaskCompletionSource<Shot>(TaskCreationOptions.RunContinuationsAsynchronously);
        _requests.Enqueue(new(maxWidth, maxHeight, done));
        return done.Task.WaitAsync(TimeSpan.FromSeconds(3));
    }

    /// <summary>Milisegundos desde que Windows entrega el fotograma hasta que se manda a la pantalla: mediana y peor caso reciente.</summary>
    public (double Median, double Worst) Delay
    {
        get
        {
            lock (_delays)
            {
                var n = Math.Min(_delayCount, _delays.Length);
                if (n == 0) return default;
                var sorted = _delays[..n];
                Array.Sort(sorted);
                return (sorted[n / 2], sorted[(int)(n * 0.99)]);
            }
        }
    }

    private void Run()
    {
        try
        {
            using var d = new Surface(_window);
            using var painter = new FramePainter(d.Device, d.Context);
            using var tap = new FrameTap(d.Device, d.Context, painter);
            var info = _stream.Info;
            while (true)
            {
                _stream.Arrived.WaitOne(1000);
                if (_stop) return;
                var taken = _stream.Take();
                // En otra página o minimizada se sigue oyendo, pero no se gasta nada en dibujar, salvo que haya que guardar un clip.
                var visible = IsWindowVisible(_window) != 0 && IsIconic(GetAncestor(_window, 2 /* GA_ROOT */)) == 0;
                if (!visible && Clips is null && _requests.IsEmpty && !tap.HasPending) { taken?.Sample.Dispose(); continue; }
                if (taken is { } f)
                {
                    info = _stream.Info;
                    using (f.Sample) Capture.Mf.WithBytes(f.Sample, (data, length) => painter.Upload(info, data, length));
                }
                GetClientRect(_window, out var r);
                if (visible && r.Right > 0 && r.Bottom > 0)
                {
                    d.Resize(r.Right, r.Bottom);
                    painter.Draw(d.Target, r.Right, r.Bottom, _picture, (ColorRange)_range, (ColorMatrix)_matrix);
                    d.Present();
                    if (taken is not null)
                    {
                        Shown++;
                        lock (_delays) _delays[_delayCount++ % _delays.Length] = Stopwatch.GetElapsedTime(taken.Value.Arrival).TotalMilliseconds;
                    }
                }
                if (taken is not null) tap.Step(_requests, Clips, taken.Value.Arrival, _picture, (ColorRange)_range, (ColorMatrix)_matrix);
            }
        }
        catch (Exception ex) { Error = ex; }
        finally { while (_requests.TryDequeue(out var r)) r.Done.TrySetCanceled(); }
    }

    public void Dispose()
    {
        _stop = true;
        _stream.Arrived.Set();
        _thread.Join(3000);
    }

    /// <summary>Dispositivo gráfico e intercambio de imágenes de una ventana.</summary>
    private sealed class Surface : IDisposable
    {
        private readonly IDXGISwapChain1 _chain;
        private ID3D11RenderTargetView? _target;
        private int _width = 1, _height = 1;
        public ID3D11Device Device { get; }
        public ID3D11DeviceContext Context { get; }
        public ID3D11RenderTargetView Target => _target!;

        public Surface(nint window)
        {
            (Device, Context) = CreateDevice(false);
            using var dxgi = Device.QueryInterface<IDXGIDevice1>();
            dxgi.MaximumFrameLatency = 1;
            using var adapter = dxgi.GetAdapter();
            using var factory = adapter.GetParent<IDXGIFactory2>();
            _chain = factory.CreateSwapChainForHwnd(Device, window, new SwapChainDescription1
            {
                Width = 1, Height = 1, Format = Format.B8G8R8A8_UNorm, BufferCount = 3 /* Con dos, dibujar tendría que esperar a que la pantalla suelte uno. */, BufferUsage = Usage.RenderTargetOutput,
                SwapEffect = SwapEffect.FlipDiscard, Scaling = Scaling.None, SampleDescription = new SampleDescription(1, 0), AlphaMode = AlphaMode.Ignore
            });
            factory.MakeWindowAssociation(window, WindowAssociationFlags.IgnoreAll);
        }

        public void Resize(int width, int height)
        {
            if (_target is not null && width == _width && height == _height) return;
            _target?.Dispose();
            Context.ClearState();
            _chain.ResizeBuffers(0, (uint)width, (uint)height, Format.Unknown, SwapChainFlags.None).CheckError();
            (_width, _height) = (width, height);
            using var back = _chain.GetBuffer<ID3D11Texture2D>(0);
            _target = Device.CreateRenderTargetView(back);
        }

        /// <summary>Sin esperar: si llega otro fotograma antes del refresco, sustituye a este. Windows evita los cortes en la imagen.</summary>
        public void Present() => _chain.Present(0, PresentFlags.None).CheckError();

        public void Dispose() { _target?.Dispose(); _chain.Dispose(); Context.ClearState(); Context.Flush(); Context.Dispose(); Device.Dispose(); }
    }

    internal static (ID3D11Device, ID3D11DeviceContext) CreateDevice(bool software)
    {
        FeatureLevel[] levels = [FeatureLevel.Level_11_1, FeatureLevel.Level_11_0, FeatureLevel.Level_10_1, FeatureLevel.Level_10_0];
        ID3D11Device? device = null; ID3D11DeviceContext? context = null;
        if (software || D3D11CreateDevice(null, DriverType.Hardware, DeviceCreationFlags.BgraSupport, levels, out device, out context).Failure)
            D3D11CreateDevice(null, DriverType.Warp, DeviceCreationFlags.BgraSupport, levels, out device, out context).CheckError();
        return (device!, context!);
    }
}
