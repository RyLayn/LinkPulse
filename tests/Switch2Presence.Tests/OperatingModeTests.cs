using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Tests;

/// <summary>Los módulos reales juntos (captura, actividad, historial y ajustes), con dispositivos y reloj simulados.</summary>
public class OperatingModeTests
{
    private sealed class Rig : IAsyncDisposable
    {
        private readonly TempFolder _folder = new();
        public readonly FakeTime Time = new();
        public readonly SettingsStore Settings;
        public readonly HistoryRepository History;
        public readonly ActivityController Activity;
        public readonly CaptureMonitor Capture;
        public readonly Game Game;
        public readonly List<Presence?> Published = [];
        public readonly List<bool> Notices = [];
        public IReadOnlyList<CaptureDevice> Devices = [];
        public bool Signal = true;
        public int Probes;

        public Rig(string? remembered = null)
        {
            var db = new Database(_folder.File("a.db"));
            Settings = new(_folder.File("c.json"));
            if (remembered is not null) Settings.Update(s => s.CaptureDevicePath = remembered);
            History = new(db);
            var library = new GameLibrary(db);
            library.Import([new("1", "Mario Kart World", 2, "https://www.nintendo.com/mk.jpg", null, "Nintendo", "2025-06-05", null)], "2026-01-01");
            Game = library.Find("n:1")!;
            Activity = new(Settings, History, Published.Add, null, Time);
            Capture = new(Settings, () => Devices, (_, _) =>
            {
                Probes++;
                return Task.FromResult(new ProbeResult(ProbeOutcome.Frames, new("MJPEG", 640, 480, 30, 0), 60, 1, 2, 1.5, 7, DecoderLocked: Signal));
            }, Time);
            Capture.Transition += Activity.OnSignal;
            Capture.Changed += () => Activity.OnCapture(Capture.State, Capture.Mode == OperatingMode.WithCard);
            Capture.CardChanged += Notices.Add;
        }

        public async Task Step(int seconds = 0)
        {
            Time.Advance(TimeSpan.FromSeconds(seconds));
            Capture.NotifyDevicesChanged();
            await Capture.StepAsync(default);
        }

        public async ValueTask DisposeAsync() { await Capture.DisposeAsync(); Activity.Dispose(); _folder.Dispose(); }
    }

    private static CaptureDevice Card(string port = "1") =>
        CaptureEnumerator.Classify($@"\\?\usb#vid_1234&pid_0001&mi_00#{port}", "UGREEN 25173", null, null, $@"USB\VID_1234&PID_0001&MI_00\{port}", true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // Otro día se usó una capturadora: arrancar sin ella no es una desconexión.
    public async Task Sin_capturadora_todo_funciona_y_nada_se_retira_solo(bool usedBefore)
    {
        await using var r = new Rig(usedBefore ? Card().Path : null);
        await r.Step();
        Assert.Equal((OperatingMode.WithoutCard, SignalState.NoDevice), (r.Capture.Mode, r.Capture.State));
        r.Activity.Play(r.Game);
        for (var i = 0; i < 10; i++) await r.Step(3600);
        Assert.Equal((ActivityStatus.Playing, TimeSpan.FromHours(10)), (r.Activity.Status, r.Activity.Elapsed));
        Assert.Equal(r.Game.CoverUrl, Assert.Single(r.Published)!.CoverUrl);
        r.Activity.Stop();
        Assert.Null(r.Published[^1]);
        Assert.Equal(TimeSpan.FromHours(10), Assert.Single(r.History.Sessions()).Duration);
        Assert.Empty(r.Notices);
        Assert.Equal(0, r.Probes);
    }

    [Fact]
    public async Task Desconectar_y_reconectar_no_toca_la_sesion()
    {
        await using var r = new Rig { Devices = [Card()] };
        await r.Step();
        Assert.Equal(OperatingMode.WithCard, r.Capture.Mode);
        r.Activity.Play(r.Game);
        await r.Step(600);

        r.Devices = [];
        await r.Step();
        Assert.Equal(OperatingMode.WithoutCard, r.Capture.Mode);
        await r.Step(5);
        Assert.Equal([false], r.Notices);
        await r.Step(3600);
        Assert.Equal((ActivityStatus.Playing, TimeSpan.FromSeconds(4205)), (r.Activity.Status, r.Activity.Elapsed));
        Assert.Empty(r.History.Sessions()); // No se guarda como terminada.

        r.Devices = [Card(port: "7")]; // Otro puerto USB, y la señal tarda en aparecer.
        r.Signal = false;
        await r.Step();
        await r.Step(120);
        Assert.Equal((OperatingMode.WithCard, SignalState.NoSignal), (r.Capture.Mode, r.Capture.State));
        r.Signal = true;
        await r.Step(5);
        Assert.Equal([false, true], r.Notices);
        Assert.Equal((ActivityStatus.Playing, r.Game.Id, TimeSpan.FromSeconds(4330)), (r.Activity.Status, r.Activity.Game!.Id, r.Activity.Elapsed));
        Assert.Single(r.Published); // Ni una sola republicación.

        r.Signal = false; // Con la señal vista de nuevo, apagar la consola sí la retira.
        await r.Step(5);
        await r.Step(31);
        Assert.Equal(ActivityStatus.Stopped, r.Activity.Status);
        Assert.Null(r.Published[^1]);
    }

    [Fact]
    public async Task Un_reenganche_breve_del_USB_no_avisa_ni_detiene()
    {
        await using var r = new Rig { Devices = [Card()] };
        await r.Step();
        r.Activity.Play(r.Game);
        r.Devices = [];
        await r.Step(1);
        r.Devices = [Card()];
        r.Signal = false;
        await r.Step(2);
        await r.Step(300);
        Assert.Empty(r.Notices);
        Assert.Equal(ActivityStatus.Playing, r.Activity.Status);
    }

    [Fact]
    public async Task Siempre_manual_ignora_la_senal_y_es_reversible()
    {
        await using var r = new Rig { Devices = [Card()] };
        Assert.True(r.Settings.Current.CaptureEnabled); // Automático por defecto.
        await r.Step();
        r.Activity.Play(r.Game);
        r.Settings.Update(s => s.CaptureEnabled = false);
        r.Signal = false;
        var probes = r.Probes;
        for (var i = 0; i < 5; i++) await r.Step(60);
        Assert.Equal((OperatingMode.Manual, ActivityStatus.Playing, probes), (r.Capture.Mode, r.Activity.Status, r.Probes));
        r.Settings.Update(s => s.CaptureEnabled = true);
        r.Signal = true;
        await r.Step(5);
        Assert.Equal((OperatingMode.WithCard, ActivityStatus.Playing), (r.Capture.Mode, r.Activity.Status));
        Assert.Single(r.Published);
        Assert.Empty(r.Notices);
    }

    [Fact]
    public async Task Si_Windows_no_ofrece_captura_se_sigue_sin_capturadora()
    {
        using var t = new TempFolder();
        await using var m = new CaptureMonitor(new SettingsStore(t.File("c.json")), () => throw new DllNotFoundException("mfplat.dll"));
        m.Start();
        await Wait.Until(() => m.State == SignalState.NoDevice);
        Assert.Equal(OperatingMode.WithoutCard, m.Mode);
    }
}
