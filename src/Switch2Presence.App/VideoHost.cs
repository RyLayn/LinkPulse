using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Switch2Presence.App;

/// <summary>Ventana de Windows incrustada en la página, donde la tarjeta gráfica dibuja la consola sin pasar por WPF.</summary>
public sealed partial class VideoHost : HwndHost
{
    private const int Child = 0x40000000, Visible = 0x10000000, ClipSiblings = 0x04000000;
    private const int WmSize = 0x5, WmEraseBackground = 0x14, WmHitTest = 0x84;

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(int extended, string type, string? name, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [LibraryImport("user32.dll")] private static partial int DestroyWindow(nint window);

    [LibraryImport("user32.dll")] private static partial nint MonitorFromWindow(nint window, uint flags);
    [LibraryImport("user32.dll")] private static unsafe partial int GetMonitorInfoW(nint monitor, byte* info);
    [LibraryImport("user32.dll")] private static unsafe partial int EnumDisplaySettingsW(char* device, int mode, byte* settings);

    /// <summary>Refresco, en Hz, de la pantalla donde está la ventana. 0 si Windows no lo indica.</summary>
    public unsafe int RefreshRate
    {
        get
        {
            byte* info = stackalloc byte[104], mode = stackalloc byte[220]; // MONITORINFOEXW y DEVMODEW
            *(int*)info = 104;
            if (GetMonitorInfoW(MonitorFromWindow(Handle, 2), info) == 0) return 0;
            *(ushort*)(mode + 68) = 220; // dmSize
            return EnumDisplaySettingsW((char*)(info + 40), -1, mode) != 0 && *(int*)(mode + 184) is > 1 and var hz ? hz : 0; // dmDisplayFrequency
        }
    }

    public event Action? Resized;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        var h = CreateWindowExW(0, "static", null, Child | Visible | ClipSiblings, 0, 0, 1, 1, parent.Handle, 0, 0, 0);
        if (h == 0) throw new System.ComponentModel.Win32Exception();
        return new(this, h);
    }

    protected override void DestroyWindowCore(HandleRef window) => DestroyWindow(window.Handle);

    protected override nint WndProc(nint window, int message, nint w, nint l, ref bool handled)
    {
        switch (message)
        {
            case WmSize: Resized?.Invoke(); break;
            case WmEraseBackground: handled = true; return 1; // Sin parpadeo al cambiar de tamaño.
            case WmHitTest: handled = true; return -1; // El ratón lo recibe la página.
        }
        return base.WndProc(window, message, w, l, ref handled);
    }
}
