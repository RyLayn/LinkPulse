using System.Runtime.InteropServices;

namespace Switch2Presence.Core.Capture;

/// <summary>Puntero COM con liberación automática y acceso por tabla virtual (orden de mfobjects.h, mfidl.h y mfreadwrite.h).</summary>
internal sealed unsafe class ComPtr(nint p) : IDisposable
{
    public nint Ptr { get; private set; } = p;
    public nint* VTable => *(nint**)Ptr;

    public void Dispose()
    {
        if (Ptr != 0) Marshal.Release(Ptr);
        Ptr = 0;
    }
}

[ComImport, Guid("deec8d99-fa1d-4d82-84c2-2c8969944867"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSourceReaderCallback
{
    [PreserveSig] int OnReadSample(int status, uint streamIndex, uint flags, long timestamp, nint sample);
    [PreserveSig] int OnFlush(uint streamIndex);
    [PreserveSig] int OnEvent(uint streamIndex, nint mediaEvent);
}

internal static unsafe partial class Mf
{
    public const uint AnyStream = 0xFFFFFFFE, FirstVideoStream = 0xFFFFFFFC, AllStreams = 0xFFFFFFFE;
    public const uint FlagError = 0x1, FlagEndOfStream = 0x2, FlagNativeTypeChanged = 0x10, FlagCurrentTypeChanged = 0x20;

    public static readonly Guid SourceType = new("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3");
    public static readonly Guid SourceTypeVideo = new("8ac3587a-4ae7-42d8-99e0-0a6013eef90f");
    public static readonly Guid FriendlyName = new("60d0e559-52f8-4fa2-bbce-acdb34a8ec01");
    public static readonly Guid SymbolicLink = new("58f0aad8-22bf-4f8a-bb3d-d2c4978c6e2f");
    private static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    private static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    private static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    private static readonly Guid AsyncCallback = new("1e3dbeac-bb43-4c35-b507-cd644464c965");
    private static readonly Guid DisableConverters = new("98d5b065-1374-4847-8d5d-31520fee7156");

    [LibraryImport("mfplat.dll")] public static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateAttributes(out nint attributes, uint size);
    [LibraryImport("mf.dll")] private static partial int MFEnumDeviceSources(nint attributes, out nint* activates, out uint count);
    [LibraryImport("mf.dll")] private static partial int MFCreateDeviceSource(nint attributes, out nint source);
    [LibraryImport("mfreadwrite.dll")] private static partial int MFCreateSourceReaderFromMediaSource(nint source, nint attributes, out nint reader);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);

    private static readonly Lazy<bool> Started = new(() => { Check(MFStartup(0x00020070, 1)); return true; });
    public static void Start() => _ = Started.Value;
    public static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    private static ComPtr Attributes(uint size) { Check(MFCreateAttributes(out var a, size)); return new ComPtr(a); }

    // IMFAttributes: GetUINT64=8, GetGUID=10, GetAllocatedString=13, SetUINT32=21, SetGUID=24, SetString=25, SetUnknown=27
    private static void SetGuid(ComPtr a, Guid key, Guid value) => Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)a.VTable[24])(a.Ptr, &key, &value));
    private static void SetUInt32(ComPtr a, Guid key, uint value) => Check(((delegate* unmanaged<nint, Guid*, uint, int>)a.VTable[21])(a.Ptr, &key, value));
    private static void SetString(ComPtr a, Guid key, string value) { fixed (char* v = value) Check(((delegate* unmanaged<nint, Guid*, char*, int>)a.VTable[25])(a.Ptr, &key, v)); }
    private static void SetUnknown(ComPtr a, Guid key, nint value) => Check(((delegate* unmanaged<nint, Guid*, nint, int>)a.VTable[27])(a.Ptr, &key, value));

    private static string? GetString(ComPtr a, Guid key)
    {
        char* value; uint length;
        if (((delegate* unmanaged<nint, Guid*, char**, uint*, int>)a.VTable[13])(a.Ptr, &key, &value, &length) < 0) return null;
        var s = new string(value, 0, (int)length);
        Marshal.FreeCoTaskMem((nint)value);
        return s;
    }

    /// <summary>Lista las fuentes de vídeo sin abrirlas (no enciende ninguna cámara).</summary>
    public static List<(string Name, string Path)> EnumerateVideoDevices()
    {
        Start();
        using var attributes = Attributes(1);
        SetGuid(attributes, SourceType, SourceTypeVideo);
        Check(MFEnumDeviceSources(attributes.Ptr, out var items, out var count));
        var list = new List<(string, string)>();
        for (var i = 0; i < count; i++)
        {
            using var activate = new ComPtr(items[i]);
            if (GetString(activate, SymbolicLink) is { } path) list.Add((GetString(activate, FriendlyName) ?? "Dispositivo de vídeo", path));
        }
        Marshal.FreeCoTaskMem((nint)items);
        return list;
    }

    public static ComPtr OpenDevice(string path)
    {
        Start();
        using var attributes = Attributes(2);
        SetGuid(attributes, SourceType, SourceTypeVideo);
        SetString(attributes, SymbolicLink, path);
        Check(MFCreateDeviceSource(attributes.Ptr, out var source));
        return new ComPtr(source);
    }

    public static void ShutdownSource(ComPtr source) => ((delegate* unmanaged<nint, int>)source.VTable[12])(source.Ptr);

    public static ComPtr CreateReader(ComPtr source, IMFSourceReaderCallback callback) =>
        CreateReader(callback, a => { var hr = MFCreateSourceReaderFromMediaSource(source.Ptr, a, out var r); return (hr, r); });

    /// <summary>Lector sobre un archivo local; permite probar el mismo código sin una capturadora.</summary>
    public static ComPtr CreateFileReader(string file, IMFSourceReaderCallback callback)
    {
        Start();
        return CreateReader(callback, a => { var hr = MFCreateSourceReaderFromURL(file, a, out var r); return (hr, r); });
    }

    private static ComPtr CreateReader(IMFSourceReaderCallback callback, Func<nint, (int, nint)> create)
    {
        using var attributes = Attributes(2);
        using var cb = new ComPtr(Marshal.GetComInterfaceForObject<IMFSourceReaderCallback, IMFSourceReaderCallback>(callback));
        SetUnknown(attributes, AsyncCallback, cb.Ptr);
        SetUInt32(attributes, DisableConverters, 1); // Sin decodificar: se reciben los datos tal como llegan.
        var (hr, reader) = create(attributes.Ptr);
        Check(hr);
        return new ComPtr(reader);
    }

    // IMFSourceReader: SetStreamSelection=4, GetNativeMediaType=5, SetCurrentMediaType=7, ReadSample=9
    public static List<VideoFormat> NativeFormats(ComPtr reader)
    {
        var list = new List<VideoFormat>();
        for (var i = 0; ; i++)
        {
            nint p;
            if (((delegate* unmanaged<nint, uint, uint, nint*, int>)reader.VTable[5])(reader.Ptr, FirstVideoStream, (uint)i, &p) < 0) return list;
            using var type = new ComPtr(p);
            Guid key = Subtype, subtype;
            if (((delegate* unmanaged<nint, Guid*, Guid*, int>)type.VTable[10])(type.Ptr, &key, &subtype) < 0) continue;
            var size = UInt64(type, FrameSize);
            var rate = UInt64(type, FrameRate);
            list.Add(new VideoFormat(SubtypeName(subtype), (int)(size >> 32), (int)(size & 0xFFFFFFFF), (rate & 0xFFFFFFFF) == 0 ? 0 : (double)(rate >> 32) / (rate & 0xFFFFFFFF), i));
        }
    }

    public static void SelectFormat(ComPtr reader, int index)
    {
        nint p;
        Check(((delegate* unmanaged<nint, uint, uint, nint*, int>)reader.VTable[5])(reader.Ptr, FirstVideoStream, (uint)index, &p));
        using var type = new ComPtr(p);
        ((delegate* unmanaged<nint, uint, int, int>)reader.VTable[4])(reader.Ptr, AllStreams, 0);
        Check(((delegate* unmanaged<nint, uint, int, int>)reader.VTable[4])(reader.Ptr, FirstVideoStream, 1));
        Check(((delegate* unmanaged<nint, uint, uint*, nint, int>)reader.VTable[7])(reader.Ptr, FirstVideoStream, null, type.Ptr));
    }

    public static int RequestSample(ComPtr reader, uint stream) =>
        ((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)reader.VTable[9])(reader.Ptr, stream, 0, null, null, null, null);

    /// <summary>IMFSample::GetTotalLength: tamaño en bytes, sin acceder al contenido.</summary>
    public static int SampleLength(nint sample)
    {
        uint length;
        return ((delegate* unmanaged<nint, uint*, int>)(*(nint**)sample)[45])(sample, &length) < 0 ? 0 : (int)length;
    }

    private static ulong UInt64(ComPtr a, Guid key)
    {
        ulong value;
        return ((delegate* unmanaged<nint, Guid*, ulong*, int>)a.VTable[8])(a.Ptr, &key, &value) < 0 ? 0 : value;
    }

    public static string SubtypeName(Guid g)
    {
        var bytes = g.ToByteArray();
        var code = BitConverter.ToUInt32(bytes);
        switch (code) { case 20: return "RGB24"; case 21: return "ARGB32"; case 22: return "RGB32"; }
        var text = new string([.. bytes.Take(4).Select(b => b is >= 0x20 and < 0x7F ? (char)b : '?')]).Trim();
        return text == "MJPG" ? "MJPEG" : text.Contains('?') ? g.ToString() : text;
    }
}
