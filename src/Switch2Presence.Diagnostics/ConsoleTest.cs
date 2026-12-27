using System.Diagnostics;
using System.Runtime.InteropServices;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.Diagnostics;

/// <summary>Abre la consola con el mismo visor de LinkPulse, mide cada modo y deja un informe sin datos personales. Compara los colores en memoria: no guarda imagen ni sonido.</summary>
internal static partial class ConsoleTest
{
    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint CreateWindowExW(int extended, string type, string? name, int style, int x, int y, int width, int height, nint parent, nint menu, nint instance, nint data);
    [LibraryImport("user32.dll")] private static unsafe partial int GetMessageW(byte* message, nint window, uint min, uint max);
    [LibraryImport("user32.dll")] private static unsafe partial nint DispatchMessageW(byte* message);
    [LibraryImport("user32.dll")] private static partial int SetProcessDpiAwarenessContext(nint value);

    [LibraryImport("kernel32.dll")] private static partial int GetSystemTimes(out long idle, out long kernel, out long user);

    [StructLayout(LayoutKind.Sequential)] private struct CounterValue { public uint Status; public double Value; }
    [LibraryImport("pdh.dll")] private static partial int PdhOpenQueryW(nint source, nint data, out nint query);
    [LibraryImport("pdh.dll", StringMarshalling = StringMarshalling.Utf16)] private static partial int PdhAddEnglishCounterW(nint query, string path, nint data, out nint counter);
    [LibraryImport("pdh.dll")] private static partial int PdhCollectQueryData(nint query);
    [LibraryImport("pdh.dll")] private static partial int PdhGetFormattedCounterValue(nint counter, uint format, nint type, out CounterValue value);
    [LibraryImport("pdh.dll")] private static partial int PdhCloseQuery(nint query);

    /// <summary>Velocidad media del procesador entre dos lecturas, respecto a la nominal. Por debajo de 100 %, algo lo está frenando.</summary>
    private sealed class Speed : IDisposable
    {
        private readonly nint _query, _counter;
        public Speed()
        {
            if (PdhOpenQueryW(0, 0, out _query) != 0) return;
            if (PdhAddEnglishCounterW(_query, @"\Processor Information(_Total)\% Processor Performance", 0, out _counter) != 0) _counter = 0;
            if (_counter != 0) PdhCollectQueryData(_query);
        }
        public string Read() => _counter != 0 && PdhCollectQueryData(_query) == 0 && PdhGetFormattedCounterValue(_counter, 0x8200 /* DOUBLE | NOCAP100 */, 0, out var v) == 0 ? $", al {v.Value:0} % de su velocidad nominal" : "";
        public void Dispose() { if (_query != 0) PdhCloseQuery(_query); }
    }

    /// <summary>Tiempo de procesador gastado hasta ahora por esta prueba y por todo el equipo.</summary>
    private static (TimeSpan Own, TimeSpan All) Processor()
    {
        using var me = Process.GetCurrentProcess();
        return (me.TotalProcessorTime, GetSystemTimes(out var idle, out var kernel, out var user) == 0 ? default : TimeSpan.FromTicks(kernel + user - idle)); // El del núcleo incluye el de reposo.
    }

    public static async Task<int> RunAsync(string? video)
    {
        var report = new List<string>();
        void Say(string line) { Console.WriteLine(line); report.Add(line); }

        SetProcessDpiAwarenessContext(-4);
        Say($"LinkPulse {typeof(ConsoleViewer).Assembly.GetName().Version?.ToString(3)}, {DateTime.Now:yyyy-MM-dd HH:mm}, {Environment.ProcessorCount} hilos de procesador");
        foreach (var a in ConsoleViewer.Graphics()) Say("Gráfica   : " + a);
        var screens = Monitors.List();
        foreach (var s in screens) Say("Pantalla  : " + s);
        // Si hay un monitor conectado, se juega en él y no en la pantalla del portátil.
        var screen = screens.OrderBy(s => s.Internal).ThenByDescending(s => s.Primary).ThenByDescending(s => s.Hz).FirstOrDefault();
        if (screens.Count > 1) Say("La prueba se abre en: " + screen!.Name);
        Say("Energía   : " + PowerUse.Describe());

        var folder = Directory.CreateTempSubdirectory("s2dp-diag-").FullName;
        var failed = false;
        try
        {
            var settings = new SettingsStore(Path.Combine(folder, "c.json"));
            settings.Update(s => s.ViewerMuted = true); // El sonido se mide igual, sin que suene.
            await using var monitor = new CaptureMonitor(settings);
            await using var viewer = new ConsoleViewer(settings, monitor);
            if (video is not null) viewer.UseFile(video);
            else
            {
                var card = CaptureEnumerator.Choose(CaptureEnumerator.Enumerate(), null);
                if (card is null) { Say("No se encontró la capturadora. Conéctala por USB y repite."); return 1; }
                Say($"Capturadora: {card.DisplayName} [{card.Vid}:{card.Pid}]");
            }

            Console.WriteLine("Para comparar los colores, deja la consola en una pantalla quieta: un menú o el juego en pausa.");
            var window = await OpenWindow(screen);
            var colors = new ColorCheck(viewer, settings);
            // Primero lo que elige LinkPulse sola; después, cada modo de Switch 2 que ofrezca la capturadora.
            var tested = new HashSet<string>();
            var pending = new Queue<string>(["", ViewerFormats.Detail]);
            var listed = false;
            while (pending.TryDequeue(out var wanted))
            {
                settings.Update(s => s.ViewerFormat = wanted);
                await viewer.OpenAsync(window);
                if (viewer.State != ViewerState.Open) { Say($"\n{Name(wanted)}: no se pudo abrir. {viewer.Problem}"); failed = true; if (!listed) break; await viewer.CloseAsync(); continue; }
                if (!listed)
                {
                    listed = true;
                    foreach (var g in viewer.Formats.GroupBy(f => f.Name)) Say($"  {g.Key,-6}: {string.Join(", ", g.Select(f => $"{f.Width}x{f.Height}@{f.Fps:0.##}").Distinct())}");
                    foreach (var mode in ViewerFormats.Menu(viewer.Formats).Where(m => m.Main && m.Format is not null)) 
                    {
                        pending.Enqueue(ViewerFormats.Key(mode.Format!));
                        if (ViewerFormats.Compressed(mode.Format!, viewer.Formats) is { } packed && packed.Fps >= 100) pending.Enqueue(ViewerFormats.Key(packed)); // Para comparar el retraso.
                    }
                }
                if ((viewer.Format ?? viewer.Formats.FirstOrDefault()) is not { } format || !tested.Add(ViewerFormats.Key(format))) { await viewer.CloseAsync(); continue; }
                await Task.Delay(2000);
                var (start, fps, delay, worst, sound) = (viewer.Stats, new List<double>(), new List<double>(), 0.0, new List<double>());
                using var speed = new Speed();
                var (cpu, clock) = (Processor(), Stopwatch.GetTimestamp());
                for (var i = 0; i < 5 && viewer.State == ViewerState.Open; i++)
                {
                    await Task.Delay(1000);
                    var now = viewer.Stats;
                    fps.Add(now.Fps); delay.Add(now.VideoMs); sound.Add(now.AudioMs); worst = Math.Max(worst, now.VideoWorstMs);
                }
                var end = viewer.Stats;
                var (used, passed, rate) = (Processor(), Stopwatch.GetElapsedTime(clock), speed.Read());
                Say($"\n{Name(wanted)}: {format.Name} {format.Width}x{format.Height}@{format.Fps:0.##}, {viewer.Detail}");
                if (viewer.State != ViewerState.Open) { Say("  Se cortó: " + viewer.Problem); failed = true; }
                else if (fps.Average() < 1) { Say("  No llegan imágenes."); failed = true; }
                else
                {
                    Say($"  Imagen : {fps.Average():0.0} por segundo (mínimo {fps.Min():0.0}), LinkPulse añade {delay.Average():0.0} ms (peor {worst:0.0}){(end.Timed ? "" : ", sin contar la descompresión")}, descartadas {end.Skipped - start.Skipped}");
                    Say(viewer.AudioProblem is { } problem ? "  Sonido : " + problem : $"  Sonido : {sound.Average():0} ms, cortes {end.AudioCuts - start.AudioCuts}, {viewer.AudioDetail}, salida {(viewer.OutputIsBluetooth ? "Bluetooth" : "por cable o altavoces")}");
                    Say($"  Procesador: LinkPulse ocupa {(used.Own - cpu.Own) / passed:0.0} hilos; todo el equipo, {(used.All - cpu.All) / passed:0.0} de {Environment.ProcessorCount}{rate}. {PowerUse.Describe()}");
                    Say("  Color  : " + await colors.StepAsync($"{format.Name} {format.Width}x{format.Height}@{format.Fps:0.##}"));
                    if (viewer.Declared is { } said) Say("  Señal  : " + said);
                    if (viewer.Reduced) Say($"  Este equipo no pudo con el máximo: bajó a {viewer.Format}");
                }
                await viewer.CloseAsync();
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
        var file = Path.Combine(Path.GetTempPath(), "LinkPulse-consola.txt");
        File.WriteAllLines(file, report);
        Console.WriteLine($"\nInforme guardado en {file}");
        return failed ? 1 : 0;
    }

    private static string Name(string wanted) => wanted == "" ? "Automática, más fluidez" : wanted == ViewerFormats.Detail ? "Automática, más detalle" : "Formato elegido";

    private static unsafe Task<nint> OpenWindow(Monitor? on)
    {
        var ready = new TaskCompletionSource<nint>();
        new Thread(() =>
        {
            const int visible = 0x10000000, caption = 0x00C00000;
            var h = CreateWindowExW(0, "static", "LinkPulse: prueba de la consola", visible | caption, (on?.X ?? 0) + 40, (on?.Y ?? 0) + 40, 1280, 720, 0, 0, 0, 0);
            if (h == 0) { ready.SetException(new System.ComponentModel.Win32Exception()); return; }
            ready.SetResult(h);
            byte* message = stackalloc byte[48];
            while (GetMessageW(message, 0, 0, 0) > 0) DispatchMessageW(message);
        }) { IsBackground = true }.Start();
        return ready.Task;
    }
}
