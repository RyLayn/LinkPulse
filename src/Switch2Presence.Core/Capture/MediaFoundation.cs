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
    private static readonly Guid HardwareTransforms = new("a634a91c-822b-41b9-a494-4de4643612b0");
    private static readonly Guid DeviceTimestamp = new("8f3e35e7-2dcd-4887-8622-2a58baa652b0");
    private static readonly Guid LowLatency = new("9c27891a-ed7a-40e1-88e8-b22727a024ee");
    private static readonly Guid VideoProcessing = new("fb394f3d-ccf1-42ee-bbb3-f9b845d5681d");
    private static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    private static readonly Guid MediaVideo = new("73646976-0000-0010-8000-00aa00389b71");
    private static readonly Guid DefaultStride = new("644b4e48-1e02-4516-b0eb-c01ca9d49ac6");
    private static readonly Guid YuvMatrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    private static readonly Guid NominalRange = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    private static readonly Guid TransferFunction = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    private static readonly Guid DisplayAperture = new("d7388766-18fe-48c6-a177-ee894867c8c4");
    private static readonly Guid DisableConverters = new("98d5b065-1374-4847-8d5d-31520fee7156");

    [LibraryImport("mfplat.dll")] public static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateAttributes(out nint attributes, uint size);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(out nint type);
    [LibraryImport("mf.dll")] private static partial int MFEnumDeviceSources(nint attributes, out nint* activates, out uint count);
    [LibraryImport("mf.dll")] private static partial int MFCreateDeviceSource(nint attributes, out nint source);
    [LibraryImport("mfreadwrite.dll")] private static partial int MFCreateSourceReaderFromMediaSource(nint source, nint attributes, out nint reader);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);

    private static readonly Lazy<bool> Started = new(() => { Check(MFStartup(0x00020070, 1)); return true; });
    public static void Start() => _ = Started.Value;
    public static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    private static ComPtr Attributes(uint size) { Check(MFCreateAttributes(out var a, size)); return new ComPtr(a); }

    // IMFAttributes: GetUINT64=8, GetGUID=10, GetAllocatedString=13, SetUINT32=21, SetUINT64=22, SetGUID=24, SetString=25, SetUnknown=27
    private static void SetGuid(ComPtr a, Guid key, Guid value) => Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)a.VTable[24])(a.Ptr, &key, &value));
    private static void SetUInt32(ComPtr a, Guid key, uint value) => Check(((delegate* unmanaged<nint, Guid*, uint, int>)a.VTable[21])(a.Ptr, &key, value));
    private static void SetUInt64(ComPtr a, Guid key, ulong value) => Check(((delegate* unmanaged<nint, Guid*, ulong, int>)a.VTable[22])(a.Ptr, &key, value));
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
            if (GetString(activate, SymbolicLink) is { } path) list.Add((GetString(activate, FriendlyName) ?? Tr("Dispositivo de vídeo"), path));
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

    /// <summary>Lector para ver la imagen: puede descomprimir y evita guardar fotogramas en cola.</summary>
    public static ComPtr CreateViewReader(ComPtr source, IMFSourceReaderCallback callback, bool hardware) =>
        CreateReader(callback, a => { var hr = MFCreateSourceReaderFromMediaSource(source.Ptr, a, out var r); return (hr, r); }, decode: true, hardware: hardware);

    public static ComPtr CreateViewFileReader(string file, IMFSourceReaderCallback callback, bool hardware)
    {
        Start();
        return CreateReader(callback, a => { var hr = MFCreateSourceReaderFromURL(file, a, out var r); return (hr, r); }, decode: true, convert: !hardware, hardware: hardware);
    }

    private static ComPtr CreateReader(IMFSourceReaderCallback callback, Func<nint, (int, nint)> create, bool decode = false, bool convert = false, bool hardware = false)
    {
        using var attributes = Attributes(4);
        using var cb = new ComPtr(Marshal.GetComInterfaceForObject<IMFSourceReaderCallback, IMFSourceReaderCallback>(callback));
        SetUnknown(attributes, AsyncCallback, cb.Ptr);
        SetUInt32(attributes, decode ? LowLatency : DisableConverters, 1); // Sin decodificar se reciben los datos tal como llegan.
        if (convert) SetUInt32(attributes, VideoProcessing, 1);
        if (hardware) SetUInt32(attributes, HardwareTransforms, 1); // Descomprime la tarjeta gráfica, si sabe.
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

    public static void SelectVideoOnly(ComPtr reader)
    {
        ((delegate* unmanaged<nint, uint, int, int>)reader.VTable[4])(reader.Ptr, AllStreams, 0);
        Check(((delegate* unmanaged<nint, uint, int, int>)reader.VTable[4])(reader.Ptr, FirstVideoStream, 1));
    }

    /// <summary>
    /// Pide el vídeo descomprimido en el primero de los formatos que Windows sepa entregar, con el tamaño y la velocidad del modo elegido.
    /// Sin repetirlos, una capturadora que también da ese formato sin comprimir puede acabar en otro modo.
    /// </summary>
    public static void DecodeTo(ComPtr reader, string[] subtypes, int index)
    {
        nint n;
        var (size, rate) = (0UL, 0UL);
        if (((delegate* unmanaged<nint, uint, uint, nint*, int>)reader.VTable[5])(reader.Ptr, FirstVideoStream, (uint)index, &n) >= 0)
        {
            using var native = new ComPtr(n);
            (size, rate) = (UInt64(native, FrameSize), UInt64(native, FrameRate));
        }
        var hr = 0;
        foreach (var exact in new[] { true, false })
            foreach (var name in subtypes)
            {
                if (exact && size == 0) continue;
                Check(MFCreateMediaType(out var p));
                using var type = new ComPtr(p);
                SetGuid(type, MajorType, MediaVideo);
                SetGuid(type, Subtype, SubtypeGuid(name));
                if (exact) SetUInt64(type, FrameSize, size);
                if (exact && rate != 0) SetUInt64(type, FrameRate, rate);
                hr = ((delegate* unmanaged<nint, uint, uint*, nint, int>)reader.VTable[7])(reader.Ptr, FirstVideoStream, null, type.Ptr);
                if (hr >= 0) return;
            }
        Check(hr);
    }

    /// <summary>Formato en el que la capturadora manda ahora el vídeo, antes de descomprimirlo. Null si no se sabe.</summary>
    public static string? WireFormat(ComPtr reader)
    {
        nint p;
        const uint current = 0xFFFFFFFF; // MF_SOURCE_READER_CURRENT_TYPE_INDEX
        if (((delegate* unmanaged<nint, uint, uint, nint*, int>)reader.VTable[5])(reader.Ptr, FirstVideoStream, current, &p) < 0) return null;
        using var type = new ComPtr(p);
        Guid key = Subtype, subtype;
        return ((delegate* unmanaged<nint, Guid*, Guid*, int>)type.VTable[10])(type.Ptr, &key, &subtype) < 0 ? null : SubtypeName(subtype);
    }

    /// <summary>Tamaño y velocidad que Windows ha dejado puestos de verdad. Velocidad 0 si no la indica.</summary>
    public static (int Width, int Height, double Fps) CurrentMode(ComPtr reader)
    {
        nint p;
        Check(((delegate* unmanaged<nint, uint, nint*, int>)reader.VTable[6])(reader.Ptr, FirstVideoStream, &p));
        using var type = new ComPtr(p);
        var (size, rate) = (UInt64(type, FrameSize), UInt64(type, FrameRate));
        return ((int)(size >> 32), (int)(size & 0xFFFFFFFF), (rate & 0xFFFFFFFF) == 0 ? 0 : (double)(rate >> 32) / (rate & 0xFFFFFFFF));
    }

    public static Guid SubtypeGuid(string name) =>
        new(name == "RGB32" ? 22 : BitConverter.ToInt32([.. name.Select(c => (byte)c)]), 0, 0x10, 0x80, 0, 0, 0xAA, 0, 0x38, 0x9B, 0x71);

    /// <summary>Tipo de los fotogramas que se están entregando. Matriz: 1 = BT.709, 2 = BT.601. Rango: 1 = completo, 2 = limitado. Curva: 15 = PQ (HDR10).</summary>
    public static (string Subtype, int Width, int Height, int CropWidth, int CropHeight, int Stride, uint Matrix, uint Range, uint Transfer) CurrentVideoType(ComPtr reader)
    {
        nint p;
        Check(((delegate* unmanaged<nint, uint, nint*, int>)reader.VTable[6])(reader.Ptr, FirstVideoStream, &p));
        using var type = new ComPtr(p);
        return ReadVideoType(type);
    }

    /// <summary>Uno de los tipos en que la capturadora manda el vídeo.</summary>
    public static ComPtr NativeType(ComPtr reader, int index)
    {
        nint p;
        Check(((delegate* unmanaged<nint, uint, uint, nint*, int>)reader.VTable[5])(reader.Ptr, FirstVideoStream, (uint)index, &p));
        return new ComPtr(p);
    }

    public static (string Subtype, int Width, int Height, int CropWidth, int CropHeight, int Stride, uint Matrix, uint Range, uint Transfer) ReadVideoType(ComPtr type)
    {
        Guid key = Subtype, subtype;
        Check(((delegate* unmanaged<nint, Guid*, Guid*, int>)type.VTable[10])(type.Ptr, &key, &subtype));
        var size = UInt64(type, FrameSize);
        var (width, height) = ((int)(size >> 32), (int)(size & 0xFFFFFFFF));
        // MFVideoArea: dos desplazamientos de 4 bytes y el tamaño visible.
        var area = stackalloc int[4];
        uint read;
        key = DisplayAperture;
        var cropped = ((delegate* unmanaged<nint, Guid*, void*, uint, uint*, int>)type.VTable[15])(type.Ptr, &key, area, 16, &read) >= 0 && read == 16 && area[2] > 0 && area[2] <= width && area[3] > 0 && area[3] <= height;
        return (SubtypeName(subtype), width, height, cropped ? area[2] : width, cropped ? area[3] : height, (int)UInt32(type, DefaultStride), UInt32(type, YuvMatrix), UInt32(type, NominalRange), UInt32(type, TransferFunction));
    }

    /// <summary>Da acceso a los bytes de un fotograma mientras dura la llamada.</summary>
    public static void WithBytes(ComPtr sample, SampleAction action)
    {
        nint p;
        Check(((delegate* unmanaged<nint, nint*, int>)sample.VTable[41])(sample.Ptr, &p)); // ConvertToContiguousBuffer
        using var buffer = new ComPtr(p);
        byte* data; uint length;
        Check(((delegate* unmanaged<nint, byte**, uint*, uint*, int>)buffer.VTable[3])(buffer.Ptr, &data, null, &length)); // IMFMediaBuffer: Lock=3, Unlock=4
        try { action(data, (int)length); }
        finally { ((delegate* unmanaged<nint, int>)buffer.VTable[4])(buffer.Ptr); }
    }
    public delegate void SampleAction(byte* data, int length);

    private static uint UInt32(ComPtr a, Guid key)
    {
        uint value;
        return ((delegate* unmanaged<nint, Guid*, uint*, int>)a.VTable[7])(a.Ptr, &key, &value) < 0 ? 0 : value;
    }

    public static int RequestSample(ComPtr reader, uint stream) =>
        ((delegate* unmanaged<nint, uint, uint, uint*, uint*, long*, nint*, int>)reader.VTable[9])(reader.Ptr, stream, 0, null, null, null, null);

    /// <summary>IMFSample::GetTotalLength: tamaño en bytes, sin acceder al contenido.</summary>
    public static int SampleLength(nint sample)
    {
        uint length;
        return ((delegate* unmanaged<nint, uint*, int>)(*(nint**)sample)[45])(sample, &length) < 0 ? 0 : (int)length;
    }

    /// <summary>Momento en que la capturadora entregó el fotograma, en unidades de 100 ns del reloj de Windows. 0 si el controlador no lo indica.</summary>
    public static long DeviceTime(nint sample)
    {
        Guid key = DeviceTimestamp;
        ulong value;
        return ((delegate* unmanaged<nint, Guid*, ulong*, int>)(*(nint**)sample)[8])(sample, &key, &value) < 0 ? 0 : (long)value;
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
