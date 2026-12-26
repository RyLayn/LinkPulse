using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Switch2Presence.Core.Viewer;

/// <summary>Energía del equipo. Un portátil con batería o en modo de ahorro puede no dar abasto con los modos más exigentes.</summary>
public static unsafe partial class PowerUse
{
    [StructLayout(LayoutKind.Sequential)] private struct Throttling { public uint Version, Control, State; }
    [StructLayout(LayoutKind.Sequential)] private struct Status { public byte Line, Battery, Percent, Saver; public uint Left, Full; }
    [LibraryImport("kernel32.dll")] private static partial nint GetCurrentProcess();
    [LibraryImport("kernel32.dll")] private static partial int SetProcessInformation(nint process, int type, Throttling* value, uint size);
    [LibraryImport("kernel32.dll")] private static partial int GetSystemPowerStatus(out Status status);
    [LibraryImport("powrprof.dll")] private static partial int PowerRegisterForEffectivePowerModeNotifications(uint version, delegate* unmanaged[Stdcall]<int, nint, void> callback, nint context, out nint handle);
    [LibraryImport("powrprof.dll")] private static partial int PowerUnregisterFromEffectivePowerModeNotifications(nint handle);

    private static readonly ManualResetEventSlim Told = new();
    private static volatile int _mode = -1;

    /// <summary>Funciona con batería. Si Windows no lo sabe, se supone enchufado.</summary>
    public static bool OnBattery => GetSystemPowerStatus(out var s) != 0 && s.Line == 0;
    /// <summary>El ahorro de batería de Windows está activado.</summary>
    public static bool Saver => GetSystemPowerStatus(out var s) != 0 && s.Saver == 1;

    /// <summary>
    /// Pide a Windows que no ralentice LinkPulse para ahorrar energía cuando no es la ventana activa, por ejemplo con la consola en una segunda pantalla.
    /// No cambia ningún ajuste del equipo. Al terminar, Windows vuelve a decidir.
    /// </summary>
    public static void KeepFast(bool on)
    {
        var t = new Throttling { Version = 1, Control = on ? 1u : 0 }; // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
        SetProcessInformation(GetCurrentProcess(), 4 /* ProcessPowerThrottling */, &t, (uint)sizeof(Throttling));
    }

    /// <summary>Alimentación y modo de energía de Windows, para el diagnóstico.</summary>
    public static string Describe()
    {
        var mode = "modo desconocido";
        try
        {
            Told.Reset();
            if (PowerRegisterForEffectivePowerModeNotifications(2, &Notified, 0, out var handle) >= 0)
            {
                Told.Wait(1000); // Windows avisa del modo actual nada más registrarse.
                PowerUnregisterFromEffectivePowerModeNotifications(handle);
                mode = _mode switch { 0 => "ahorro de energía", 1 => "mejor eficiencia energética", 2 => "equilibrado", 3 => "mejor rendimiento", 4 => "máximo rendimiento", 5 => "modo de juego", _ => mode };
            }
        }
        catch (EntryPointNotFoundException) { } // Windows 10 antiguo.
        return $"{(OnBattery ? "con batería" : "enchufado")}, {mode}";
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void Notified(int mode, nint context) { _mode = mode; Told.Set(); }
}
