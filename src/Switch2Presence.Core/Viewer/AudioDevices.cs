using System.Runtime.InteropServices;

namespace Switch2Presence.Core.Viewer;

/// <summary>Salida o entrada de sonido de Windows. <paramref name="Container"/> identifica el aparato físico al que pertenece.</summary>
public sealed record AudioDevice(string Id, string Name, Guid Container, bool Bluetooth);

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceCollection { void GetCount(out uint count); void Item(uint index, out IMMDevice device); }

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDevice
{
    void Activate(in Guid iid, uint context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    void OpenPropertyStore(uint access, out IPropertyStore store);
    void GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
    void GetState(out uint state);
}

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMMDeviceEnumerator
{
    void EnumAudioEndpoints(int flow, uint states, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey(string format, uint id) { public Guid Format = new(format); public uint Id = id; }

[StructLayout(LayoutKind.Sequential)]
internal struct PropVariant { public ushort Type; private readonly ushort _a, _b, _c; public nint Value; private readonly nint _d; }

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IPropertyStore { void GetCount(out uint count); void GetAt(uint i, out PropertyKey key); [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value); }

public static partial class AudioDevices
{
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IMMDeviceEnumerator result);
    [LibraryImport("ole32.dll")] private static partial int PropVariantClear(ref PropVariant value);

    private static readonly PropertyKey Name = new("a45c254e-df1c-4efd-8020-67d146a850e0", 14), Bus = new("a45c254e-df1c-4efd-8020-67d146a850e0", 24), Container = new("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);

    internal static IMMDeviceEnumerator Enumerator()
    {
        Marshal.ThrowExceptionForHR(CoCreateInstance(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), 0, 1, typeof(IMMDeviceEnumerator).GUID, out var e));
        return e;
    }

    public static IReadOnlyList<AudioDevice> Outputs() => List(0);
    public static IReadOnlyList<AudioDevice> Inputs() => List(1);

    private static List<AudioDevice> List(int flow)
    {
        Enumerator().EnumAudioEndpoints(flow, 1 /* activos */, out var devices);
        devices.GetCount(out var count);
        var list = new List<AudioDevice>();
        for (uint i = 0; i < count; i++) { devices.Item(i, out var d); list.Add(Describe(d)); }
        return list;
    }

    /// <summary>La salida que Windows usa ahora por defecto.</summary>
    /// <summary>Está conectado. Se mira cada segundo: no hace falta recorrer todos.</summary>
    public static bool IsActive(string id)
    {
        if (Enumerator().GetDevice(id, out var d) < 0) return false;
        d.GetState(out var state);
        return state == 1;
    }

    public static string? DefaultOutput()
    {
        if (Enumerator().GetDefaultAudioEndpoint(0, 0, out var d) < 0) return null;
        d.GetId(out var id);
        return id;
    }

    /// <summary>Identificador que Windows da a todo lo que va dentro del equipo, micrófono del portátil incluido.</summary>
    private static readonly Guid Internal = new("00000000-0000-0000-ffff-ffffffffffff");

    /// <summary>La entrada de sonido que forma parte del mismo aparato que la capturadora.</summary>
    public static AudioDevice? ForCard(string videoPath) => ForCard(Capture.DeviceProperties.Container(videoPath), Inputs());
    internal static AudioDevice? ForCard(Guid container, IReadOnlyList<AudioDevice> inputs) => container == Guid.Empty || container == Internal ? null : inputs.FirstOrDefault(i => i.Container == container);

    /// <summary>
    /// Algunas capturadoras baratas (MacroSilicon MS2109 y MS210x) anuncian un canal a 96 kHz y mandan dos a 48 kHz intercalados. Sin corregirlo
    /// se oye mal. Linux trata igual los mismos modelos (sound/usb/quirks-table.h).
    /// </summary>
    public static bool PairsStereo(string? vid, string? pid) => string.Equals(vid, "534D", StringComparison.OrdinalIgnoreCase) && pid is "2109" or "0021";

    /// <summary>
    /// Las capturadoras internas (PCIe) comparten identificador con el propio equipo: se reconocen por el nombre, solo si coincide con una única
    /// entrada y no es una cámara.
    /// </summary>
    internal static AudioDevice? ByName(string card, IReadOnlyList<AudioDevice> inputs)
    {
        var name = Plain(card);
        if (name.Length < 4 || name.Contains("cam")) return null;
        var same = inputs.Where(i => Plain(Inside(i.Name)) == name).ToList();
        return same.Count == 1 ? same[0] : null;
        // Windows escribe «Interfaz digital (Nombre del aparato)».
        static string Inside(string s) => s.IndexOf('(') is >= 0 and var a && s.LastIndexOf(')') is var b && b > a ? s[(a + 1)..b] : s;
        static string Plain(string s)
        {
            s = s.ToLowerInvariant();
            foreach (var w in new[] { "video", "vídeo", "audio", "hdmi" }) s = s.Replace(w, "");
            return new([.. s.Where(char.IsLetterOrDigit)]);
        }
    }

    internal static AudioDevice Describe(IMMDevice device)
    {
        device.GetId(out var id);
        device.OpenPropertyStore(0, out var store);
        var bus = Text(store, Bus) ?? "";
        var container = Guid.Empty;
        if (store.GetValue(Container, out var v) >= 0)
        {
            if (v is { Type: 72 /* VT_CLSID */, Value: not 0 }) container = Marshal.PtrToStructure<Guid>(v.Value);
            PropVariantClear(ref v);
        }
        return new(id, Text(store, Name) ?? Infrastructure.Lang.Tr("Dispositivo de sonido"), container, bus.StartsWith("BTH", StringComparison.OrdinalIgnoreCase));
    }

    private static string? Text(IPropertyStore store, in PropertyKey key)
    {
        if (store.GetValue(key, out var v) < 0) return null;
        var s = v is { Type: 31 /* VT_LPWSTR */, Value: not 0 } ? Marshal.PtrToStringUni(v.Value) : null;
        PropVariantClear(ref v);
        return s;
    }
}
