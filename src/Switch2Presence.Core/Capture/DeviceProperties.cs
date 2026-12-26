using System.Runtime.InteropServices;
using System.Text;

namespace Switch2Presence.Core.Capture;

/// <summary>Propiedades de Windows sobre el dispositivo físico (Configuration Manager), sin abrirlo.</summary>
internal static partial class DeviceProperties
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DevPropKey(string guid, uint id) { public Guid Format = new(guid); public uint Id = id; }

    private static DevPropKey _instanceId = new("78c34fc8-104a-4aca-9ea4-524d52996e57", 256);
    private static DevPropKey _busDescription = new("540b947e-8b40-45bc-a8a2-6a0b894cbda2", 4);
    private static DevPropKey _manufacturer = new("a45c254e-df1c-4efd-8020-67d146a850e0", 13);
    private static DevPropKey _container = new("8c7ed206-3f8a-4827-b3ab-ae9e1faefc6c", 2);
    private static DevPropKey _class = new("a45c254e-df1c-4efd-8020-67d146a850e0", 9);

    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CM_Get_Device_Interface_PropertyW(string path, ref DevPropKey key, out uint type, byte[]? buffer, ref uint size, uint flags);
    [LibraryImport("cfgmgr32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [LibraryImport("cfgmgr32.dll")]
    private static partial int CM_Get_DevNode_PropertyW(uint node, ref DevPropKey key, out uint type, byte[]? buffer, ref uint size, uint flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Parent(out uint parent, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Child(out uint child, uint node, uint flags);
    [LibraryImport("cfgmgr32.dll")] private static partial int CM_Get_Sibling(out uint sibling, uint node, uint flags);

    public sealed record Info(string? InstanceId, string? Manufacturer, string? Model, bool HasAudioSibling);

    public static Info Read(string interfacePath)
    {
        uint size = 0;
        CM_Get_Device_Interface_PropertyW(interfacePath, ref _instanceId, out _, null, ref size, 0);
        if (size == 0) return new(null, null, null, false);
        var buffer = new byte[size];
        if (CM_Get_Device_Interface_PropertyW(interfacePath, ref _instanceId, out _, buffer, ref size, 0) != 0) return new(null, null, null, false);
        var id = Decode(buffer);
        if (CM_Locate_DevNodeW(out var node, id, 0) != 0) return new(id, null, null, false);

        var manufacturer = Get(node, ref _manufacturer);
        var model = Get(node, ref _busDescription);
        var audio = false;
        // En un USB compuesto el nombre real está en el dispositivo padre y el audio HDMI es una función hermana.
        if (id.Contains("&MI_", StringComparison.OrdinalIgnoreCase) && CM_Get_Parent(out var parent, node, 0) == 0)
        {
            model = Get(parent, ref _busDescription) ?? model;
            for (var r = CM_Get_Child(out var child, parent, 0); r == 0; r = CM_Get_Sibling(out child, child, 0))
                audio |= string.Equals(Get(child, ref _class), "MEDIA", StringComparison.OrdinalIgnoreCase);
        }
        return new(id, manufacturer, model, audio);
    }

    /// <summary>Identificador del aparato físico: lo comparten su vídeo y su sonido.</summary>
    public static Guid Container(string interfacePath)
    {
        uint size = 0;
        CM_Get_Device_Interface_PropertyW(interfacePath, ref _instanceId, out _, null, ref size, 0);
        if (size == 0) return Guid.Empty;
        var buffer = new byte[size];
        if (CM_Get_Device_Interface_PropertyW(interfacePath, ref _instanceId, out _, buffer, ref size, 0) != 0 || CM_Locate_DevNodeW(out var node, Decode(buffer), 0) != 0) return Guid.Empty;
        size = 16;
        buffer = new byte[16];
        return CM_Get_DevNode_PropertyW(node, ref _container, out _, buffer, ref size, 0) == 0 && size == 16 ? new Guid(buffer) : Guid.Empty;
    }

    private static string? Get(uint node, ref DevPropKey key)
    {
        uint size = 0;
        CM_Get_DevNode_PropertyW(node, ref key, out _, null, ref size, 0);
        if (size == 0) return null;
        var buffer = new byte[size];
        return CM_Get_DevNode_PropertyW(node, ref key, out _, buffer, ref size, 0) == 0 && Decode(buffer) is { Length: > 0 } s ? s : null;
    }

    private static string Decode(byte[] b) => Encoding.Unicode.GetString(b).Split('\0')[0].Trim();
}
