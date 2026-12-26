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

    public volatile Exception? Error;
    public long Shown;

    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [LibraryImport("user32.dll")] private static partial int IsWindowVisible(nint window);
    [LibraryImport("user32.dll")] private static partial int GetClientRect(nint window, out Rect rect);

    public VideoWindow(nint window, VideoStream stream, Picture picture, ColorRange range, ColorMatrix matrix)
    {
        (_window, _stream, _picture, _range, _matrix) = (window, stream, picture, (int)range, (int)matrix);
        _thread = new Thread(Run) { IsBackground = true, Name = "Imagen de la consola", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public void Set(Picture picture, ColorRange range, ColorMatrix matrix) { (_picture, _range, _matrix) = (picture, (int)range, (int)matrix); _stream.Arrived.Set(); }
    /// <summary>La ventana cambió de tamaño.</summary>
    public void Redraw() => _stream.Arrived.Set();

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
        uint task = 0;
        var priority = AudioLink.AvSetMmThreadCharacteristicsW("Games", ref task);
        try
        {
            using var d = new Surface(_window);
            using var painter = new FramePainter(d.Device, d.Context);
            var info = _stream.Info;
            while (true)
            {
                _stream.Arrived.WaitOne(1000);
                if (_stop) return;
                var taken = _stream.Take();
                // En otra página o minimizada se sigue oyendo, pero no se gasta nada en dibujar.
                if (IsWindowVisible(_window) == 0) { taken?.Sample.Dispose(); continue; }
                if (taken is { } f)
                {
                    info = _stream.Info;
                    using (f.Sample) Capture.Mf.WithBytes(f.Sample, (data, length) => painter.Upload(info, data, length));
                }
                GetClientRect(_window, out var r);
                if (r.Right <= 0 || r.Bottom <= 0) continue;
                d.Resize(r.Right, r.Bottom);
                painter.Draw(d.Target, r.Right, r.Bottom, _picture, (ColorRange)_range, (ColorMatrix)_matrix);
                d.Present();
                if (taken is null) continue;
                Shown++;
                lock (_delays) _delays[_delayCount++ % _delays.Length] = Stopwatch.GetElapsedTime(taken.Value.Arrival).TotalMilliseconds;
            }
        }
        catch (Exception ex) { Error = ex; }
        finally { if (priority != 0) AudioLink.AvRevertMmThreadCharacteristics(priority); }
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
