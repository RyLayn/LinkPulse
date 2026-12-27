using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Vortice.Direct3D;
using Vortice.Direct3D11;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace Switch2Presence.Core.Viewer;

/// <summary>Sube cada fotograma a la tarjeta gráfica y lo dibuja con los ajustes de imagen aplicados en un solo paso.</summary>
internal sealed unsafe partial class FramePainter : IDisposable
{
    private const string Shader = """
        cbuffer C : register(b0)
        {
            float layout, fullRange, norm, bottomUp; // norm: 0 = BT.601, 1 = BT.709, 2 = HDR10
            float brightness, contrast, saturation, gammaPower;
            float hueSin, hueCos, sharpness, shrink;
            float2 texel, crop;
        };
        Texture2D a : register(t0); Texture2D b : register(t1); SamplerState s : register(s0);
        struct V { float4 p : SV_Position; float2 uv : TEXCOORD; };
        V vs(uint id : SV_VertexID) { V o; o.uv = float2((id << 1) & 2, id & 2); o.p = float4(o.uv * float2(2, -2) + float2(-1, 1), 0, 1); return o; }

        // Catmull-Rom con nueve lecturas: al agrandar la imagen, los bordes quedan más definidos que con el filtro normal de la gráfica.
        float4 enlarge(float2 uv, float2 lim)
        {
            float2 p = uv / texel, mid = floor(p - 0.5) + 0.5, f = p - mid;
            float2 w0 = f * (f * (1 - 0.5 * f) - 0.5), w1 = 1 + f * f * (1.5 * f - 2.5), w2 = f * (0.5 + f * (2 - 1.5 * f)), w3 = f * f * (0.5 * f - 0.5);
            float2 w = w1 + w2, t0 = max(mid - 1, 0.5) * texel, t1 = min((mid + w2 / w) * texel, lim), t2 = min((mid + 2) * texel, lim);
            return (a.Sample(s, float2(t0.x, t0.y)) * w0.x + a.Sample(s, float2(t1.x, t0.y)) * w.x + a.Sample(s, float2(t2.x, t0.y)) * w3.x) * w0.y
                 + (a.Sample(s, float2(t0.x, t1.y)) * w0.x + a.Sample(s, float2(t1.x, t1.y)) * w.x + a.Sample(s, float2(t2.x, t1.y)) * w3.x) * w.y
                 + (a.Sample(s, float2(t0.x, t2.y)) * w0.x + a.Sample(s, float2(t1.x, t2.y)) * w.x + a.Sample(s, float2(t2.x, t2.y)) * w3.x) * w3.y;
        }

        // HDR10: brillo PQ (SMPTE ST 2084) y colores BT.2020. La pantalla es SDR: el blanco normal (203 cd/m²) queda casi blanco y lo más brillante se comprime.
        float3 hdr(float3 e)
        {
            float3 p = pow(saturate(e), 1 / 78.84375);
            float3 l = pow(max(p - 0.8359375, 0) / (18.8515625 - 18.6875 * p), 1 / 0.1593017578) * (10000.0 / 203.0);
            l = float3(dot(l, float3(1.6605, -0.5876, -0.0728)), dot(l, float3(-0.1246, 1.1329, -0.0083)), dot(l, float3(-0.0182, -0.1006, 1.1187)));
            l = max(l, 0);
            float top = max(l.r, max(l.g, l.b)), over = max(top - 0.8, 0);
            if (over > 0) l *= (0.8 + 0.2 * over / (over + 0.2)) / top;
            return pow(l, 1 / 2.2);
        }

        float4 ps(V i) : SV_Target
        {
            float2 uv = i.uv * crop;
            if (bottomUp > 0.5) uv.y = crop.y - uv.y;
            float2 lim = crop - texel * 0.5;
            uv = min(uv, lim);
            float3 c;
            float4 m;
            if (shrink > 0)
            {
                // En una ventana pequeña cada punto abarca varios de la imagen: se promedian para que las líneas finas no parpadeen.
                float2 dx = float2(ddx(uv.x) * 0.25, 0), dy = float2(0, ddy(uv.y) * 0.25);
                m = (a.Sample(s, min(uv + dx + dy, lim)) + a.Sample(s, min(uv + dx - dy, lim)) + a.Sample(s, min(uv - dx + dy, lim)) + a.Sample(s, uv - dx - dy)) * 0.25;
            }
            else if (shrink < 0) m = saturate(enlarge(uv, lim));
            else m = a.Sample(s, uv);
            float4 around = 0;
            if (sharpness > 0) around = a.Sample(s, min(uv + float2(texel.x, 0), lim)) + a.Sample(s, uv - float2(texel.x, 0)) + a.Sample(s, min(uv + float2(0, texel.y), lim)) + a.Sample(s, uv - float2(0, texel.y));
            if (layout > 2.5 && layout < 3.5) { m.r = m.g; around.r = around.g; }
            if (layout > 1.5 && layout < 2.5) c = m.rgb + (m.rgb - around.rgb * 0.25) * sharpness;
            else
            {
                float y = m.r + (m.r - around.r * 0.25) * sharpness;
                float4 d = b.Sample(s, uv);
                float2 q;
                if (layout > 3.5)
                {
                    // 10 bits en la parte alta de 16.
                    y *= 65535.0 / 65472.0;
                    q = d.rg * 65535.0 / 65472.0 - 512.0 / 1023.0;
                    if (fullRange < 0.5) { y = (y - 64.0 / 1023.0) * 1023.0 / 876.0; q *= 1023.0 / 896.0; }
                }
                else
                {
                    q = (layout > 2.5 ? d.rb : layout > 0.5 ? d.ga : d.rg) - 128.0 / 255.0;
                    if (fullRange < 0.5) { y = (y - 16.0 / 255.0) * 255.0 / 219.0; q *= 255.0 / 224.0; }
                }
                c = norm > 1.5 ? hdr(float3(y + 1.4746 * q.y, y - 0.16455 * q.x - 0.57135 * q.y, y + 1.8814 * q.x))
                  : norm > 0.5 ? float3(y + 1.5748 * q.y, y - 0.1873 * q.x - 0.4681 * q.y, y + 1.8556 * q.x)
                                : float3(y + 1.402 * q.y, y - 0.344136 * q.x - 0.714136 * q.y, y + 1.772 * q.x);
            }
            c = pow(saturate(c), gammaPower);
            c = (c - 0.5) * contrast + 0.5 + brightness;
            float l = dot(c, float3(0.2126, 0.7152, 0.0722));
            c = lerp(l.xxx, c, saturation);
            float3 k = 0.57735;
            c = c * hueCos + cross(k, c) * hueSin + k * dot(k, c) * (1 - hueCos);
            return float4(saturate(c), 1);
        }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct Constants
    {
        public float Layout, FullRange, Norm, BottomUp, Brightness, Contrast, Saturation, Gamma, HueSin, HueCos, Sharpness, Shrink, TexelX, TexelY, CropX, CropY;
    }

    [LibraryImport("d3dcompiler_47.dll", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int D3DCompile(byte[] source, nint length, string? name, nint defines, nint include, string entry, string target, uint flags1, uint flags2, out nint code, out nint errors);

    private readonly ID3D11Device _device;
    private readonly ID3D11DeviceContext _context;
    private readonly ID3D11VertexShader _vs;
    private readonly ID3D11PixelShader _ps;
    private readonly ID3D11Buffer _constants;
    private readonly ID3D11SamplerState _sampler;
    private ID3D11Texture2D? _a, _b;
    private ID3D11ShaderResourceView? _viewA, _viewB;
    private FrameInfo _info;

    public FramePainter(ID3D11Device device, ID3D11DeviceContext context)
    {
        (_device, _context) = (device, context);
        _vs = device.CreateVertexShader(Compile(Shader, "vs", "vs_4_0"));
        _ps = device.CreatePixelShader(Compile(Shader, "ps", "ps_4_0"));
        _constants = device.CreateBuffer(new BufferDescription((uint)sizeof(Constants), BindFlags.ConstantBuffer));
        _sampler = device.CreateSamplerState(new SamplerDescription(Filter.MinMagMipLinear, TextureAddressMode.Clamp, TextureAddressMode.Clamp, TextureAddressMode.Clamp));
    }

    public bool HasFrame => _a is not null;
    public (int Width, int Height) FrameSize => (_info.CropWidth, _info.CropHeight);

    internal static byte[] Compile(string shader, string entry, string target)
    {
        var source = System.Text.Encoding.ASCII.GetBytes(shader);
        var hr = D3DCompile(source, source.Length, null, 0, 0, entry, target, 0x8000 /* optimizar */, 0, out var code, out var errors);
        using var e = new Capture.ComPtr(errors);
        using var c = new Capture.ComPtr(code);
        if (hr < 0) throw new InvalidOperationException("Sombreador: " + (errors != 0 ? System.Text.Encoding.ASCII.GetString(Bytes(e)) : hr.ToString("X8")));
        return Bytes(c);
        // ID3DBlob: GetBufferPointer=3, GetBufferSize=4
        static byte[] Bytes(Capture.ComPtr b) => new ReadOnlySpan<byte>((void*)((delegate* unmanaged<nint, nint>)b.VTable[3])(b.Ptr), (int)((delegate* unmanaged<nint, nint>)b.VTable[4])(b.Ptr)).ToArray();
    }

    public void Upload(in FrameInfo info, byte* data, int length)
    {
        if (_a is null || info != _info) Allocate(info);
        var (w, h) = (info.Width, info.Height);
        switch (info.Layout)
        {
            case PixelLayout.Nv12:
                // Algunos decodificadores entregan más filas de las que anuncian (1088 en vez de 1080).
                var rows = Math.Max(h, length / 3 * 2 / w);
                if (length < w * rows + w * (h / 2)) return;
                Copy(_a!, data, w, h, w);
                Copy(_b!, data + (long)w * rows, w, h / 2, w);
                break;
            case PixelLayout.P010:
                if (length < w * h * 3) return;
                Copy(_a!, data, w * 2, h, w * 2);
                Copy(_b!, data + (long)w * h * 2, w * 2, h / 2, w * 2);
                break;
            case PixelLayout.I420 or PixelLayout.Yv12:
                if (length < w * h * 3 / 2) return;
                Copy(_a!, data, w, h, w);
                byte* first = data + (long)w * h, second = first + (long)w * h / 4;
                if (info.Layout == PixelLayout.I420) Join(_b!, first, second, w / 2, h / 2); else Join(_b!, second, first, w / 2, h / 2);
                break;
            case PixelLayout.Yuy2 or PixelLayout.Uyvy:
                if (length < w * h * 2) return;
                Copy(_a!, data, w * 2, h, w * 2);
                Copy(_b!, data, w * 2, h, w * 2);
                break;
            default:
                if (length < w * h * 4) return;
                Copy(_a!, data, w * 4, h, w * 4);
                break;
        }
    }

    private void Copy(ID3D11Texture2D texture, byte* data, int row, int rows, int pitch)
    {
        var map = _context.Map(texture, 0, MapMode.WriteDiscard);
        if (map.RowPitch == pitch) Buffer.MemoryCopy(data, (void*)map.DataPointer, (long)pitch * rows, (long)pitch * rows);
        else for (var y = 0; y < rows; y++) Buffer.MemoryCopy(data + (long)y * pitch, (byte*)map.DataPointer + y * (long)map.RowPitch, row, row);
        _context.Unmap(texture, 0);
    }

    /// <summary>Junta los dos planos de color, que estos formatos traen por separado.</summary>
    private void Join(ID3D11Texture2D texture, byte* u, byte* v, int w, int h)
    {
        var map = _context.Map(texture, 0, MapMode.WriteDiscard);
        for (var y = 0; y < h; y++, u += w, v += w)
        {
            var to = (ushort*)((byte*)map.DataPointer + y * (long)map.RowPitch);
            var x = 0;
            if (Sse2.IsSupported)
                for (; x + 16 <= w; x += 16)
                {
                    var (a, b) = (Vector128.Load(u + x), Vector128.Load(v + x));
                    Sse2.UnpackLow(a, b).Store((byte*)(to + x));
                    Sse2.UnpackHigh(a, b).Store((byte*)(to + x + 8));
                }
            for (; x < w; x++) to[x] = (ushort)(u[x] | v[x] << 8);
        }
        _context.Unmap(texture, 0);
    }

    private void Allocate(in FrameInfo info)
    {
        Free();
        _info = info;
        var (w, h) = (info.Width, info.Height);
        (_a, _viewA) = Texture(w, h, info.Layout switch { PixelLayout.Bgra => Format.B8G8R8X8_UNorm, PixelLayout.Yuy2 or PixelLayout.Uyvy => Format.R8G8_UNorm, PixelLayout.P010 => Format.R16_UNorm, _ => Format.R8_UNorm });
        if (info.Layout is PixelLayout.Nv12 or PixelLayout.I420 or PixelLayout.Yv12) (_b, _viewB) = Texture(w / 2, h / 2, Format.R8G8_UNorm);
        if (info.Layout == PixelLayout.P010) (_b, _viewB) = Texture(w / 2, h / 2, Format.R16G16_UNorm);
        if (info.Layout is PixelLayout.Yuy2 or PixelLayout.Uyvy) (_b, _viewB) = Texture(w / 2, h, Format.R8G8B8A8_UNorm);
    }

    private (ID3D11Texture2D, ID3D11ShaderResourceView) Texture(int w, int h, Format format)
    {
        var t = _device.CreateTexture2D(new Texture2DDescription(format, (uint)w, (uint)h, 1, 1, BindFlags.ShaderResource, ResourceUsage.Dynamic, CpuAccessFlags.Write));
        return (t, _device.CreateShaderResourceView(t));
    }

    /// <summary>Dibuja el último fotograma centrado y sin deformarlo.</summary>
    public void Draw(ID3D11RenderTargetView target, int width, int height, Picture picture, ColorRange range, ColorMatrix matrix = ColorMatrix.Auto)
    {
        _context.ClearRenderTargetView(target, new Color4(0, 0, 0, 1));
        if (_a is null) return;
        var scale = Math.Min((double)width / _info.CropWidth, (double)height / _info.CropHeight);
        var (w, h) = ((float)Math.Round(_info.CropWidth * scale), (float)Math.Round(_info.CropHeight * scale));
        var hue = picture.Hue / 100f * MathF.PI;
        var c = new Constants
        {
            Layout = _info.Layout switch { PixelLayout.I420 or PixelLayout.Yv12 => 0, PixelLayout.P010 => 4, var l => (float)l }, Norm = matrix switch { ColorMatrix.Hdr10 => 2, ColorMatrix.Bt709 => 1, ColorMatrix.Bt601 => 0, _ => _info.Hdr ? 2 : _info.Bt709 ? 1 : 0 }, Shrink = scale < 0.7 ? 1 : scale > 1.01 ? -1 : 0, BottomUp = _info.BottomUp ? 1 : 0,
            FullRange = range switch { ColorRange.Full => 1, ColorRange.Limited => 0, _ => _info.FullRange ? 1 : 0 },
            Brightness = picture.Brightness / 200f, Contrast = Curve(picture.Contrast), Saturation = 1 + picture.Saturation / 100f,
            Gamma = 1 / Curve(picture.Gamma), HueSin = MathF.Sin(hue), HueCos = MathF.Cos(hue), Sharpness = picture.Sharpness / 50f,
            TexelX = 1f / _info.Width, TexelY = 1f / _info.Height, CropX = (float)_info.CropWidth / _info.Width, CropY = (float)_info.CropHeight / _info.Height
        };
        _context.UpdateSubresource(c, _constants);
        _context.OMSetRenderTargets(target);
        _context.RSSetViewport(MathF.Floor((width - w) / 2), MathF.Floor((height - h) / 2), w, h);
        _context.IASetPrimitiveTopology(PrimitiveTopology.TriangleList);
        _context.VSSetShader(_vs);
        _context.PSSetShader(_ps);
        _context.PSSetConstantBuffer(0, _constants);
        _context.PSSetSampler(0, _sampler);
        _context.PSSetShaderResource(0, _viewA!);
        _context.PSSetShaderResource(1, _viewB!);
        _context.Draw(3, 0);
        static float Curve(int v) => MathF.Pow(2, v / 100f); // De la mitad al doble.
    }

    private void Free()
    {
        _viewA?.Dispose(); _viewB?.Dispose(); _a?.Dispose(); _b?.Dispose();
        (_a, _b, _viewA, _viewB) = (null, null, null, null);
    }

    public void Dispose()
    {
        Free();
        _sampler.Dispose(); _constants.Dispose(); _ps.Dispose(); _vs.Dispose();
    }
}
