using System.Collections.Concurrent;
using System.Diagnostics;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Switch2Presence.Core.Viewer;

/// <summary>Una imagen de la consola tal como se ve, en BGRA y sin huecos entre filas.</summary>
public sealed record Shot(byte[] Pixels, int Width, int Height);

/// <summary>
/// Copia lo que se está viendo, para una foto, un clip o leer el menú. Todo se pide a la gráfica después de mandar la imagen a la pantalla y se recoge
/// en un fotograma posterior, cuando ya está listo: así no se retrasa lo que se ve.
/// </summary>
internal sealed unsafe class FrameTap(ID3D11Device device, ID3D11DeviceContext context, FramePainter painter) : IDisposable
{
    private const string Shader = """
        Texture2D a : register(t0); SamplerState s : register(s0);
        struct V { float4 p : SV_Position; float2 uv : TEXCOORD; };
        V vs(uint id : SV_VertexID) { V o; o.uv = float2((id << 1) & 2, id & 2); o.p = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1); return o; }
        // BT.709 con niveles limitados: lo que da por hecho cualquier reproductor.
        float luma(V i) : SV_Target { return dot(a.Sample(s, i.uv).rgb, float3(0.2126, 0.7152, 0.0722)) * (219.0 / 255) + 16.0 / 255; }
        float2 chroma(V i) : SV_Target
        {
            float3 c = a.Sample(s, i.uv).rgb;
            float y = dot(c, float3(0.2126, 0.7152, 0.0722));
            return float2((c.b - y) / 1.8556, (c.r - y) / 1.5748) * (224.0 / 255) + 128.0 / 255;
        }
        """;

    public sealed record Request(int MaxWidth, int MaxHeight, TaskCompletionSource<Shot> Done);

    private sealed class Pending(ID3D11Texture2D texture, int width, int height, TaskCompletionSource<Shot> done) { public ID3D11Texture2D Texture = texture; public int Width = width, Height = height; public TaskCompletionSource<Shot> Done = done; public byte[]? Pixels; }
    private sealed class Slot { public required ID3D11Texture2D Y, Uv; public long Time; public bool Busy; }

    private readonly List<Pending> _pending = [];
    private readonly Slot[] _slots = new Slot[4];
    private int _head, _tail;
    private ID3D11VertexShader? _vs;
    private ID3D11PixelShader? _luma, _chroma;
    private ID3D11SamplerState? _sampler;
    private ID3D11Texture2D? _rgb, _y, _uv;
    private ID3D11RenderTargetView? _rgbTarget, _yTarget, _uvTarget;
    private ID3D11ShaderResourceView? _rgbView;
    private (int W, int H) _size;
    private long _last;

    /// <summary>Hay una foto pedida a la gráfica que aún no se ha recogido.</summary>
    public bool HasPending => _pending.Count > 0;

    /// <summary>Tras mostrar un fotograma nuevo.</summary>
    /// <param name="arrival">Cuándo llegó, en unidades de Stopwatch.</param>
    public void Step(ConcurrentQueue<Request> requests, ClipRecorder? clips, long arrival, Picture picture, ColorRange range, ColorMatrix matrix)
    {
        if (!painter.HasFrame) return;
        Collect();
        while (requests.TryDequeue(out var r))
        {
            try { Ask(r, picture, range, matrix); }
            catch (Exception ex) { r.Done.TrySetException(ex); }
        }
        if (clips is null) { FreeClip(); return; }
        // Un problema con los clips no debe quitar la imagen, salvo que se haya perdido la gráfica.
        try { StepClip(clips, arrival, picture, range, matrix); }
        catch (Exception ex) when (ex.HResult is not (unchecked((int)0x887A0005) or unchecked((int)0x887A0007))) { clips.Error ??= ex; FreeClip(); }
    }

    private void StepClip(ClipRecorder clips, long arrival, Picture picture, ColorRange range, ColorMatrix matrix)
    {
        if (clips.Error is not null) return;
        CollectClip(clips);
        // De 120 a 60 por segundo se toma una de cada dos.
        if (arrival - _last < Stopwatch.Frequency / clips.MaxFps * 0.8) return;
        _last = arrival;
        if (_size != (clips.Width, clips.Height)) { FreeClip(); Prepare(clips.Width, clips.Height); }
        var slot = _slots[_head];
        if (slot.Busy) return; // La gráfica va cargada: se pierde un fotograma del clip, no de la pantalla.
        painter.Draw(_rgbTarget!, _size.W, _size.H, picture, range, matrix);
        context.VSSetShader(_vs);
        context.PSSetSampler(0, _sampler);
        Pass(_yTarget!, _luma!, _size.W, _size.H);
        Pass(_uvTarget!, _chroma!, _size.W / 2, _size.H / 2);
        context.PSSetShaderResource(0, null!); // No se puede dibujar en una imagen mientras se lee.
        context.CopyResource(slot.Y, _y!);
        context.CopyResource(slot.Uv, _uv!);
        (slot.Busy, slot.Time) = (true, arrival);
        _head = (_head + 1) % _slots.Length;
        context.Flush();
    }

    private void Pass(ID3D11RenderTargetView target, ID3D11PixelShader shader, int w, int h)
    {
        context.OMSetRenderTargets(target);
        context.RSSetViewport(0, 0, w, h);
        context.PSSetShader(shader);
        context.PSSetShaderResource(0, _rgbView!);
        context.Draw(3, 0);
    }

    private void Ask(Request r, Picture picture, ColorRange range, ColorMatrix matrix)
    {
        var (w, h) = Fit(painter.FrameSize, r.MaxWidth, r.MaxHeight);
        using var target = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)w, (uint)h, 1, 1, BindFlags.RenderTarget));
        using var view = device.CreateRenderTargetView(target);
        painter.Draw(view, w, h, picture, range, matrix);
        var copy = Staging(Format.B8G8R8A8_UNorm, w, h);
        context.CopyResource(copy, target);
        context.Flush();
        _pending.Add(new(copy, w, h, r.Done));
    }

    /// <summary>Cabe en lo pedido sin deformarse ni agrandarse, con medidas pares.</summary>
    internal static (int, int) Fit((int W, int H) from, int maxW, int maxH)
    {
        var scale = Math.Min(1, Math.Min((double)maxW / from.W, (double)maxH / from.H));
        return scale == 1 ? from : (Math.Max(2, (int)Math.Round(from.W * scale / 2) * 2), Math.Max(2, (int)Math.Round(from.H * scale / 2) * 2));
    }

    private ID3D11Texture2D Staging(Format format, int w, int h) => device.CreateTexture2D(new Texture2DDescription(format, (uint)w, (uint)h, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read));

    /// <returns>False si la gráfica aún no ha terminado.</returns>
    private bool Read(ID3D11Texture2D texture, Span<byte> to, int row, int rows)
    {
        if (context.Map(texture, 0, MapMode.Read, Vortice.Direct3D11.MapFlags.DoNotWait, out var map) is { Failure: true } r)
        {
            if (r.Code == unchecked((int)0x887A000A)) return false; // DXGI_ERROR_WAS_STILL_DRAWING
            r.CheckError();
        }
        for (var y = 0; y < rows; y++) new ReadOnlySpan<byte>((byte*)map.DataPointer + y * (long)map.RowPitch, row).CopyTo(to[(y * row)..]);
        context.Unmap(texture, 0);
        return true;
    }

    private void Collect()
    {
        for (var i = _pending.Count - 1; i >= 0; i--)
        {
            var p = _pending[i];
            try
            {
                var pixels = p.Pixels ??= new byte[p.Width * p.Height * 4]; // Puede tardar varios intentos: 33 MB en 4K.
                if (!Read(p.Texture, pixels, p.Width * 4, p.Height)) continue;
                p.Done.TrySetResult(new(pixels, p.Width, p.Height));
            }
            catch (Exception ex) { p.Done.TrySetException(ex); }
            p.Texture.Dispose();
            _pending.RemoveAt(i);
        }
    }

    private void CollectClip(ClipRecorder clips)
    {
        while (_slots[_tail] is { Busy: true } slot)
        {
            var (w, h) = _size;
            var data = clips.Rent();
            // Si la primera mitad está lista y la segunda no, se repite entera la próxima vez.
            if (!Read(slot.Y, data, w, h) || !Read(slot.Uv, data.AsSpan(w * h), w, h / 2)) { clips.Return(data); return; }
            clips.Add(data, slot.Time);
            slot.Busy = false;
            _tail = (_tail + 1) % _slots.Length;
        }
    }

    private void Prepare(int w, int h)
    {
        _vs ??= device.CreateVertexShader(FramePainter.Compile(Shader, "vs", "vs_4_0"));
        _luma ??= device.CreatePixelShader(FramePainter.Compile(Shader, "luma", "ps_4_0"));
        _chroma ??= device.CreatePixelShader(FramePainter.Compile(Shader, "chroma", "ps_4_0"));
        _sampler ??= device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
        ID3D11Texture2D Target(Format f, int tw, int th, BindFlags more = BindFlags.None) => device.CreateTexture2D(new Texture2DDescription(f, (uint)tw, (uint)th, 1, 1, BindFlags.RenderTarget | more));
        // Una a una, para poder soltar las ya creadas si falta memoria gráfica.
        _rgb = Target(Format.B8G8R8A8_UNorm, w, h, BindFlags.ShaderResource);
        _y = Target(Format.R8_UNorm, w, h);
        _uv = Target(Format.R8G8_UNorm, w / 2, h / 2);
        _rgbTarget = device.CreateRenderTargetView(_rgb);
        _yTarget = device.CreateRenderTargetView(_y);
        _uvTarget = device.CreateRenderTargetView(_uv);
        _rgbView = device.CreateShaderResourceView(_rgb);
        for (var i = 0; i < _slots.Length; i++) _slots[i] = new() { Y = Staging(Format.R8_UNorm, w, h), Uv = Staging(Format.R8G8_UNorm, w / 2, h / 2) };
        (_size, _head, _tail) = ((w, h), 0, 0);
    }

    private void FreeClip()
    {
        foreach (var s in _slots) { s?.Y.Dispose(); s?.Uv.Dispose(); }
        Array.Clear(_slots);
        foreach (var d in new IDisposable?[] { _rgbTarget, _yTarget, _uvTarget, _rgbView, _rgb, _y, _uv }) d?.Dispose();
        (_rgbTarget, _yTarget, _uvTarget, _rgbView, _rgb, _y, _uv, _size) = (null, null, null, null, null, null, null, default);
    }

    public void Dispose()
    {
        FreeClip();
        foreach (var p in _pending) { p.Done.TrySetCanceled(); p.Texture.Dispose(); }
        foreach (var d in new IDisposable?[] { _vs, _luma, _chroma, _sampler }) d?.Dispose();
    }
}
