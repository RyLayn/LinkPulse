using System.Runtime.InteropServices;
using Vortice.DXGI;

namespace Switch2Presence.Diagnostics;

/// <summary>Una pantalla conectada: lo que influye en cómo se ve la consola en ella.</summary>
internal sealed record Monitor(string Name, bool Internal, bool Primary, int X, int Y, int Width, int Height, int Hz, int MaxHz, string Graphics, int Bits, bool HdrOn, bool HdrAble, float Nits)
{
    public override string ToString() => $"{Name}{(Internal ? " (la del portátil)" : "")}{(Primary ? ", principal" : "")}: {Width}x{Height} a {Hz} Hz{(MaxHz > Hz + 1 ? $" (admite {MaxHz})" : "")}, {Bits} bits, HDR de Windows {(HdrOn ? "activado" : HdrAble ? "desactivado, pero lo admite" : "no disponible")}{(Nits >= 50 ? $", hasta {Nits:0} nits" : "")}, la mueve {Graphics}";
}

internal static unsafe partial class Monitors
{
    [LibraryImport("user32.dll")] private static partial int EnumDisplaySettingsW(char* device, int mode, byte* settings);
    [LibraryImport("user32.dll")] private static partial int GetDisplayConfigBufferSizes(uint flags, out uint paths, out uint modes);
    [LibraryImport("user32.dll")] private static partial int QueryDisplayConfig(uint flags, ref uint paths, byte* path, ref uint modes, byte* mode, nint topology);
    [LibraryImport("user32.dll")] private static partial int DisplayConfigGetDeviceInfo(byte* request);

    public static IReadOnlyList<Monitor> List()
    {
        var names = Names();
        var all = new List<Monitor>();
        using var factory = DXGI.CreateDXGIFactory1<IDXGIFactory1>();
        for (uint i = 0; factory.EnumAdapters1(i, out var adapter).Success; i++)
            using (adapter)
                for (uint j = 0; adapter.EnumOutputs(j, out var output).Success; j++)
                    using (output)
                    {
                        var d = output.Description;
                        if (!d.AttachedToDesktop) continue;
                        using var six = output.QueryInterfaceOrNull<IDXGIOutput6>();
                        var more = six?.Description1;
                        var n = names.GetValueOrDefault(d.DeviceName);
                        var (hz, max) = Speeds(d.DeviceName);
                        var r = d.DesktopCoordinates;
                        all.Add(new(n.Name is { Length: > 0 } ? n.Name : d.DeviceName.TrimStart('\\', '.'), n.Internal, r.Left == 0 && r.Top == 0, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, hz, max,
                            adapter.Description1.Description.Trim('\0', ' '), (int)(more?.BitsPerColor ?? 8), more?.ColorSpace == ColorSpaceType.RgbFullG2084NoneP2020, n.Hdr, more?.MaxLuminance ?? 0));
                    }
        return all;
    }

    /// <summary>La velocidad actual y la máxima con la misma resolución.</summary>
    private static (int, int) Speeds(string device)
    {
        byte* mode = stackalloc byte[220]; // DEVMODEW
        fixed (char* name = device)
        {
            static int Ask(char* name, byte* mode, int n) { new Span<byte>(mode, 220).Clear(); *(ushort*)(mode + 68) = 220; return EnumDisplaySettingsW(name, n, mode); }
            if (Ask(name, mode, -1) == 0) return (0, 0);
            var (w, h, hz) = (*(int*)(mode + 172), *(int*)(mode + 176), *(int*)(mode + 184));
            var max = hz;
            for (var i = 0; Ask(name, mode, i) != 0; i++) if (*(int*)(mode + 172) == w && *(int*)(mode + 176) == h) max = Math.Max(max, *(int*)(mode + 184));
            return (hz, max);
        }
    }

    /// <summary>Nombre comercial de cada pantalla, si es la del portátil y si admite HDR.</summary>
    private static Dictionary<string, (string Name, bool Internal, bool Hdr)> Names()
    {
        const int pathSize = 72, modeSize = 64; // DISPLAYCONFIG_PATH_INFO y DISPLAYCONFIG_MODE_INFO
        var found = new Dictionary<string, (string, bool, bool)>();
        if (GetDisplayConfigBufferSizes(2 /* QDC_ONLY_ACTIVE_PATHS */, out var paths, out var modes) != 0) return found;
        var (path, mode) = (new byte[paths * pathSize + 1], new byte[modes * modeSize + 1]);
        fixed (byte* p = path) fixed (byte* m = mode)
        {
            if (QueryDisplayConfig(2, ref paths, p, ref modes, m, 0) != 0) return found;
            byte* info = stackalloc byte[420];
            for (var i = 0; i < paths; i++)
            {
                byte* one = p + i * pathSize; // Origen: LUID y número en 0; destino, en 20.
                bool Ask(int type, int size, byte* from)
                {
                    new Span<byte>(info, 420).Clear();
                    (*(int*)info, *(int*)(info + 4), *(long*)(info + 8), *(int*)(info + 16)) = (type, size, *(long*)from, *(int*)(from + 8));
                    return DisplayConfigGetDeviceInfo(info) == 0;
                }
                if (!Ask(1, 84, one)) continue;
                var device = new string((char*)(info + 20));
                var name = Ask(2, 420, one + 20) ? new string((char*)(info + 36)) : "";
                var inside = *(uint*)(one + 36) is 0x80000000 or 6 or 11 or 13; // Interna, LVDS, DisplayPort o UDI integrados.
                found.TryAdd(device, (name, inside, Ask(9, 32, one + 20) && (*(int*)(info + 20) & 1) != 0));
            }
        }
        return found;
    }
}
