using System.Runtime.InteropServices;

namespace Switch2Presence.Core.Capture;

/// <summary>El decodificador MJPEG de Windows, usado directamente. Cada uno trabaja en su propio hilo, así que varios se reparten las imágenes.</summary>
internal sealed unsafe partial class JpegDecoder : IDisposable
{
    private const int NeedMoreInput = unchecked((int)0xC00D6D72);
    private static readonly Guid VideoDecoders = new("d6c02d4b-6833-45b4-971a-05a4b04bab91"), Transform = new("bf94c121-5b05-4e6f-8000-ba598961414d");

    [StructLayout(LayoutKind.Sequential)] private struct TypeInfo { public Guid Major, Sub; }
    [StructLayout(LayoutKind.Sequential)] private struct StreamInfo { public uint Flags, Size, Alignment; }
    [StructLayout(LayoutKind.Sequential)] private struct Output { public uint Stream; public nint Sample; public uint Status; public nint Events; }
    [LibraryImport("mfplat.dll")] private static partial int MFTEnumEx(Guid category, uint flags, TypeInfo* input, TypeInfo* output, out nint* activates, out uint count);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateSample(out nint sample);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateAlignedMemoryBuffer(uint size, uint alignment, out nint buffer);

    private readonly ComPtr _mft;
    private readonly uint _size, _alignment;
    /// <summary>Imágenes ya reservadas. Se reutilizan cuando nadie más las usa: pedir varios MB nuevos en cada una cuesta casi tanto como descomprimirla.</summary>
    private readonly List<ComPtr> _pool = [];

    /// <summary>Cómo salen las imágenes descomprimidas.</summary>
    public (string Subtype, int Width, int Height, int CropWidth, int CropHeight, int Stride, uint Matrix, uint Range, uint Transfer) Type { get; }

    /// <param name="input">Tipo exacto en que las manda la capturadora.</param>
    public JpegDecoder(ComPtr input)
    {
        var wanted = new TypeInfo { Major = new("73646976-0000-0010-8000-00aa00389b71"), Sub = Mf.SubtypeGuid("MJPG") };
        Mf.Check(MFTEnumEx(VideoDecoders, 0x1 | 0x40 /* síncronos, en orden de preferencia */, &wanted, null, out var items, out var count));
        nint made = 0;
        var hr = unchecked((int)0xC00D5212); // MF_E_TOPO_CODEC_NOT_FOUND
        for (var i = 0; i < count; i++)
        {
            using var activate = new ComPtr(items[i]);
            var id = Transform;
            if (made == 0) hr = ((delegate* unmanaged<nint, Guid*, nint*, int>)activate.VTable[33])(activate.Ptr, &id, &made);
        }
        Marshal.FreeCoTaskMem((nint)items);
        if (made == 0) Mf.Check(hr < 0 ? hr : unchecked((int)0xC00D5212));
        _mft = new ComPtr(made);
        try
        {
            // IMFTransform: GetOutputStreamInfo=7, GetOutputAvailableType=14, SetInputType=15, SetOutputType=16, ProcessMessage=23, ProcessInput=24, ProcessOutput=25
            Mf.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)_mft.VTable[15])(_mft.Ptr, 0, input.Ptr, 0));
            using var type = Best();
            Mf.Check(((delegate* unmanaged<nint, uint, nint, uint, int>)_mft.VTable[16])(_mft.Ptr, 0, type.Ptr, 0));
            Type = Mf.ReadVideoType(type);
            StreamInfo info;
            Mf.Check(((delegate* unmanaged<nint, uint, StreamInfo*, int>)_mft.VTable[7])(_mft.Ptr, 0, &info));
            if ((info.Flags & 0x100) != 0) throw new NotSupportedException("El decodificador reserva sus propias imágenes."); // MFT_OUTPUT_STREAM_PROVIDES_SAMPLES
            (_size, _alignment) = (info.Size, Math.Max(info.Alignment, 16) - 1);
            ((delegate* unmanaged<nint, uint, nuint, int>)_mft.VTable[23])(_mft.Ptr, 0x10000000 /* NOTIFY_BEGIN_STREAMING */, 0);
        }
        catch { Dispose(); throw; }
    }

    /// <summary>YUY2 conserva todo el color que trae MJPEG; NV12 lo reduce a la mitad.</summary>
    private ComPtr Best()
    {
        ComPtr? best = null;
        for (var i = 0u; ; i++)
        {
            nint p;
            if (((delegate* unmanaged<nint, uint, uint, nint*, int>)_mft.VTable[14])(_mft.Ptr, 0, i, &p) < 0) break;
            var type = new ComPtr(p);
            var name = Mf.ReadVideoType(type).Subtype;
            if (name == "YUY2") { best?.Dispose(); return type; }
            if (name == "NV12" && best is null) best = type; else type.Dispose();
        }
        return best ?? throw new NotSupportedException("El decodificador MJPEG no da ningún formato compatible.");
    }

    /// <summary>Descomprime una imagen. Quien la recibe debe liberarla. Null si estaba dañada.</summary>
    public ComPtr? Decode(ComPtr packed)
    {
        if (((delegate* unmanaged<nint, uint, nint, uint, int>)_mft.VTable[24])(_mft.Ptr, 0, packed.Ptr, 0) < 0) { Flush(); return null; }
        var target = Free();
        var output = new Output { Sample = target.Ptr };
        uint status;
        var hr = ((delegate* unmanaged<nint, uint, uint, Output*, uint*, int>)_mft.VTable[25])(_mft.Ptr, 0, 1, &output, &status);
        if (output.Events != 0) Marshal.Release(output.Events);
        if (hr >= 0) return target;
        target.Dispose();
        if (hr != NeedMoreInput) Flush();
        return null;
    }

    private void Flush() => ((delegate* unmanaged<nint, uint, nuint, int>)_mft.VTable[23])(_mft.Ptr, 0, 0);

    private ComPtr Free()
    {
        foreach (var s in _pool)
        {
            if (Marshal.AddRef(s.Ptr) == 2) return new ComPtr(s.Ptr); // Solo la teníamos nosotros.
            Marshal.Release(s.Ptr);
        }
        Mf.Check(MFCreateSample(out var made));
        var sample = new ComPtr(made);
        try
        {
            Mf.Check(MFCreateAlignedMemoryBuffer(_size, _alignment, out var b));
            using var buffer = new ComPtr(b);
            Mf.Check(((delegate* unmanaged<nint, nint, int>)sample.VTable[42])(sample.Ptr, buffer.Ptr)); // AddBuffer
        }
        catch { sample.Dispose(); throw; }
        _pool.Add(sample);
        Marshal.AddRef(sample.Ptr);
        return new ComPtr(sample.Ptr);
    }

    public void Dispose()
    {
        foreach (var s in _pool) s.Dispose();
        _pool.Clear();
        _mft.Dispose();
    }
}
