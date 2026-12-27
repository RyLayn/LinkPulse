using System.Runtime.InteropServices;

namespace Switch2Presence.Core.Capture;

/// <summary>Escritura de vídeo con Media Foundation (orden de mfreadwrite.h y mfobjects.h).</summary>
internal static unsafe partial class Mf
{
    private static readonly Guid ContainerType = new("150ff23f-4abc-478b-ac4f-e1916fba1cca"), Mpeg4 = new("dc6cd05d-b9d0-40ef-bd35-fa622c1ab28a");
    private static readonly Guid DisableThrottling = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");
    private static readonly Guid Bitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"), PixelAspect = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    private static readonly Guid Transfer = new("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Primaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    private static readonly Guid MediaAudio = new("73647561-0000-0010-8000-00aa00389b71"), SampleRate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Bits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669"), BlockAlign = new("322de230-9eeb-43bd-ab7a-ff412251541d"), BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    private static readonly Guid DecodeTime = new("73a954d4-09e2-4861-befc-94bd97c08e6e");
    private static readonly Guid VideoEncoder = new("f79eac7d-e545-4387-bdee-d647d7bde42a");

    [StructLayout(LayoutKind.Sequential)] private struct TypeInfo { public Guid Major, Sub; }
    [LibraryImport("mfplat.dll")] private static partial int MFTEnumEx(Guid category, uint flags, TypeInfo* input, TypeInfo* output, out nint* activates, out uint count);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateSample(out nint sample);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMemoryBuffer(uint size, out nint buffer);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMFByteStreamOnStreamEx(nint stream, out nint bytes);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MFCreateSinkWriterFromURL(string? url, nint bytes, nint attributes, out nint writer);
    [LibraryImport("mfreadwrite.dll")] private static partial int MFCreateSourceReaderFromByteStream(nint bytes, nint attributes, out nint reader);

    /// <summary>¿Hay algún codificador H.264 en la tarjeta gráfica?</summary>
    public static bool HardwareEncoder()
    {
        Start();
        var output = new TypeInfo { Major = MediaVideo, Sub = SubtypeGuid("H264") };
        if (MFTEnumEx(VideoEncoder, 0x4 /* gráfica */ | 0x40 /* ordenados */, null, &output, out var items, out var count) < 0) return false;
        for (var i = 0; i < count; i++) Marshal.Release(items[i]);
        Marshal.FreeCoTaskMem((nint)items);
        return count > 0;
    }

    public static ComPtr MemoryStream()
    {
        var stream = new Windows.Storage.Streams.InMemoryRandomAccessStream();
        var p = ((WinRT.IWinRTObject)stream).NativeObject.ThisPtr;
        Marshal.AddRef(p);
        GC.KeepAlive(stream);
        return new(p);
    }

    private static ComPtr Bytes(ComPtr stream)
    {
        Check(MFCreateMFByteStreamOnStreamEx(stream.Ptr, out var b));
        var bytes = new ComPtr(b);
        Check(((delegate* unmanaged<nint, ulong, int>)bytes.VTable[7])(b, 0)); // IMFByteStream::SetCurrentPosition
        return bytes;
    }

    /// <summary>Un MP4, en un archivo o en memoria.</summary>
    public static ComPtr CreateWriter(string? file, ComPtr? memory, bool hardware)
    {
        Start();
        using var attributes = Attributes(3);
        SetGuid(attributes, ContainerType, Mpeg4);
        SetUInt32(attributes, DisableThrottling, 1);
        if (hardware) SetUInt32(attributes, HardwareTransforms, 1);
        using var bytes = memory is null ? null : Bytes(memory);
        Check(MFCreateSinkWriterFromURL(file, bytes?.Ptr ?? 0, attributes.Ptr, out var writer));
        return new(writer);
    }

    private static ComPtr VideoType(string subtype, int width, int height, int fps)
    {
        Check(MFCreateMediaType(out var p));
        var t = new ComPtr(p);
        SetGuid(t, MajorType, MediaVideo);
        SetGuid(t, Subtype, SubtypeGuid(subtype));
        SetUInt64(t, FrameSize, (ulong)width << 32 | (uint)height);
        SetUInt64(t, FrameRate, (ulong)fps << 32 | 1);
        SetUInt64(t, PixelAspect, 1UL << 32 | 1);
        SetUInt32(t, Interlace, 2);
        SetUInt32(t, YuvMatrix, 1); SetUInt32(t, NominalRange, 2); SetUInt32(t, Transfer, 5); SetUInt32(t, Primaries, 2); // BT.709, niveles limitados.
        return t;
    }

    /// <summary>Pista H.264 a partir de imágenes NV12.</summary>
    public static uint AddVideo(ComPtr writer, int width, int height, int fps, int bitrate)
    {
        using var output = VideoType("H264", width, height, fps);
        SetUInt32(output, Bitrate, (uint)bitrate);
        SetUInt32(output, Profile, 77); // Principal.
        using var input = VideoType("NV12", width, height, fps);
        SetUInt32(input, DefaultStride, (uint)width);
        return AddStream(writer, output, input);
    }

    /// <summary>Pista AAC a partir de sonido estéreo de 16 bits a 48 kHz.</summary>
    public static uint AddAudio(ComPtr writer)
    {
        ComPtr Type(short tag)
        {
            Check(MFCreateMediaType(out var p));
            var t = new ComPtr(p);
            SetGuid(t, MajorType, MediaAudio);
            SetGuid(t, Subtype, new(tag, 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71));
            SetUInt32(t, SampleRate, 48000); SetUInt32(t, Channels, 2); SetUInt32(t, Bits, 16);
            return t;
        }
        using var output = Type(0x1610);
        SetUInt32(output, BytesPerSecond, 24000); // 192 kbit/s.
        using var input = Type(1);
        SetUInt32(input, BlockAlign, 4); SetUInt32(input, BytesPerSecond, 192000);
        return AddStream(writer, output, input);
    }

    /// <summary>Con el mismo tipo a la entrada y a la salida, el vídeo se copia sin volver a comprimirlo.</summary>
    public static uint AddStream(ComPtr writer, ComPtr output, ComPtr input)
    {
        uint index;
        Check(((delegate* unmanaged<nint, nint, uint*, int>)writer.VTable[3])(writer.Ptr, output.Ptr, &index));
        Check(((delegate* unmanaged<nint, uint, nint, nint, int>)writer.VTable[4])(writer.Ptr, index, input.Ptr, 0));
        return index;
    }

    public static void BeginWriting(ComPtr writer) => Check(((delegate* unmanaged<nint, int>)writer.VTable[5])(writer.Ptr));
    public static void Write(ComPtr writer, uint stream, ComPtr sample) => Check(((delegate* unmanaged<nint, uint, nint, int>)writer.VTable[6])(writer.Ptr, stream, sample.Ptr));
    public static void Finish(ComPtr writer) => Check(((delegate* unmanaged<nint, int>)writer.VTable[11])(writer.Ptr));

    /// <param name="time">En unidades de 100 ns.</param>
    public static ComPtr CreateSample(ReadOnlySpan<byte> data, long time, long duration)
    {
        Check(MFCreateMemoryBuffer((uint)data.Length, out var b));
        using var buffer = new ComPtr(b);
        byte* to;
        Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)buffer.VTable[3])(b, &to, null, null));
        data.CopyTo(new(to, data.Length));
        Check(((delegate* unmanaged<nint, int>)buffer.VTable[4])(b));
        Check(((delegate* unmanaged<nint, uint, int>)buffer.VTable[6])(b, (uint)data.Length));
        Check(MFCreateSample(out var s));
        var sample = new ComPtr(s);
        Check(((delegate* unmanaged<nint, nint, int>)sample.VTable[42])(s, b));
        Check(((delegate* unmanaged<nint, long, int>)sample.VTable[36])(s, time));
        Check(((delegate* unmanaged<nint, long, int>)sample.VTable[38])(s, duration));
        return sample;
    }

    /// <summary>Lector de un MP4 guardado en memoria, sin descomprimir.</summary>
    public static ComPtr OpenMemory(ComPtr memory)
    {
        using var bytes = Bytes(memory);
        Check(MFCreateSourceReaderFromByteStream(bytes.Ptr, 0, out var reader));
        return new(reader);
    }

    /// <summary>La siguiente muestra comprimida, movida <paramref name="shift"/> en el tiempo. Null al terminar.</summary>
    public static (ComPtr Sample, long Time)? ReadNext(ComPtr reader, long shift)
    {
        while (true)
        {
            uint flags; long time; nint p;
            Check(((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)reader.VTable[9])(reader.Ptr, FirstVideoStream, 0, null, &flags, &time, &p));
            if (p == 0) { if ((flags & (FlagEndOfStream | FlagError)) != 0) return null; continue; }
            var sample = new ComPtr(p);
            Check(((delegate* unmanaged<nint, long, int>)sample.VTable[36])(p, time + shift));
            Guid key = DecodeTime;
            ulong decode;
            if (((delegate* unmanaged<nint, Guid*, ulong*, int>)sample.VTable[8])(p, &key, &decode) >= 0) SetUInt64(sample, DecodeTime, (ulong)((long)decode + shift));
            return (sample, time + shift);
        }
    }
}
