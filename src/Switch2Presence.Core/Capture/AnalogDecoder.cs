using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace Switch2Presence.Core.Capture;

/// <summary>
/// Consulta DirectShow IAMAnalogVideoDecoder::get_HorizontalLocked, el indicador estándar de "hay señal".
/// Lo ofrecen sobre todo capturadoras internas; las USB UVC normalmente no, y entonces devuelve null.
/// </summary>
internal static class AnalogDecoder
{
    [ComImport, Guid("29840822-5B84-11D0-BD3B-00A0C911CE86"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ICreateDevEnum { [PreserveSig] int CreateClassEnumerator(ref Guid category, out IEnumMoniker? enumerator, int flags); }

    [ComImport, Guid("55272A00-42CB-11CE-8135-00AA004BB851"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyBag
    {
        [PreserveSig] int Read([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Struct)] ref object? value, nint log);
        [PreserveSig] int Write([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.Struct)] ref object value);
    }

    [ComImport, Guid("C6E13350-30AC-11d0-A18C-00A0C9118956"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAMAnalogVideoDecoder
    {
        [PreserveSig] int get_AvailableTVFormats(out int formats);
        [PreserveSig] int put_TVFormat(int format);
        [PreserveSig] int get_TVFormat(out int format);
        [PreserveSig] int get_HorizontalLocked(out int locked);
    }

    public static bool? IsLocked(string devicePath)
    {
        object? enumerator = null;
        try
        {
            enumerator = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("62BE5D10-60EB-11d0-BD3B-00A0C911CE86"))!);
            var category = new Guid("860BB310-5D01-11d0-BD3B-00A0C911CE86");
            if (((ICreateDevEnum)enumerator!).CreateClassEnumerator(ref category, out var monikers, 0) != 0 || monikers is null) return null;
            var one = new IMoniker[1];
            while (monikers.Next(1, one, nint.Zero) == 0)
            {
                try
                {
                    var bagId = typeof(IPropertyBag).GUID;
                    one[0].BindToStorage(null!, null, ref bagId, out var bag);
                    object? path = null;
                    // Media Foundation y DirectShow terminan la misma ruta con el GUID de categorías distintas.
                    if (((IPropertyBag)bag).Read("DevicePath", ref path, 0) != 0 || path is not string p || !SameDevice(p, devicePath)) continue;
                    var filterId = new Guid("56a86895-0ad4-11ce-b03a-0020af0ba770");
                    one[0].BindToObject(null!, null, ref filterId, out var filter);
                    try { return filter is IAMAnalogVideoDecoder d && d.get_HorizontalLocked(out var locked) == 0 ? locked != 0 : null; }
                    finally { Marshal.FinalReleaseComObject(filter); }
                }
                finally { Marshal.ReleaseComObject(one[0]); }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or UnauthorizedAccessException or FileNotFoundException or ArgumentException) { }
        finally { if (enumerator is not null) Marshal.ReleaseComObject(enumerator); }
        return null;
    }

    private static bool SameDevice(string a, string b) => a.Split("#{")[0].Equals(b.Split("#{")[0], StringComparison.OrdinalIgnoreCase);
}
