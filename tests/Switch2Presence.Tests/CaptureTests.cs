using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Tests;

public class CaptureTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromSeconds(30);
    private static CaptureDevice Dev(string name, string? model = null, string vid = "1234", string pid = "0001", bool audio = false, string port = "1") =>
        CaptureEnumerator.Classify($@"\\?\usb#vid_{vid}&pid_{pid}&mi_00#{port}", name, "Microsoft", model, $@"USB\VID_{vid}&PID_{pid}&MI_00\{port}", audio);
    private static ProbeResult Mjpeg(int min, int max) => new(ProbeOutcome.Frames, new("MJPEG", 640, 480, 30, 0), 60, min, max, (min + max) / 2.0, 7);

    [Fact]
    public void Distingue_capturadoras_de_camaras()
    {
        Assert.True(Dev("UGREEN 25173", audio: true).IsCaptureCard);
        Assert.True(Dev("USB Video", vid: "534D").IsCaptureCard);
        Assert.True(Dev("Cam Link 4K", vid: "0FD9").IsCaptureCard);
        Assert.True(Dev("USB3.0 Video", audio: true).IsCaptureCard);
        Assert.False(Dev("Integrated Camera").IsCaptureCard);
        Assert.False(Dev("USB Video Device", audio: true).IsCaptureCard); // Nombre genérico de Windows.
        Assert.False(Dev("UGREEN Camera 2K", audio: true).IsCaptureCard);
        Assert.False(Dev("Logi C920", audio: true).IsCaptureCard);
    }

    [Fact]
    public void Elige_solo_cuando_no_hay_duda()
    {
        var cam = Dev("Integrated Camera", pid: "0009");
        var a = Dev("UGREEN 25173", pid: "000A");
        var b = Dev("HDMI Capture", pid: "000B");
        Assert.Null(CaptureEnumerator.Choose([cam], null));
        Assert.Equal(a, CaptureEnumerator.Choose([cam, a], null));
        Assert.Null(CaptureEnumerator.Choose([a, b], null));
        Assert.Equal(b, CaptureEnumerator.Choose([a, b], b.Path));
        Assert.Equal(b, CaptureEnumerator.Choose([a, b], Dev("HDMI Capture", pid: "000B", port: "7").Path)); // Otro puerto USB.
    }

    [Fact]
    public void Sin_calibrar_no_afirma_que_haya_senal()
    {
        Assert.Equal(SignalState.Unverified, SignalEvaluator.Evaluate(Mjpeg(100, 200), null));
        Assert.Equal(SignalState.NoSignal, SignalEvaluator.Evaluate(new(ProbeOutcome.NoFrames), null));
        Assert.Equal(SignalState.InUse, SignalEvaluator.Evaluate(new(ProbeOutcome.InUse), null));
    }

    [Fact]
    public void La_calibracion_elige_un_criterio_valido_o_reconoce_que_no_lo_hay()
    {
        var on = Mjpeg(40000, 60000);
        Assert.Equal(SignalCriterion.FramesStop, SignalEvaluator.Calibrate(on, new(ProbeOutcome.NoFrames)).Criterion);
        Assert.Equal(SignalCriterion.FormatsChange, SignalEvaluator.Calibrate(on, Mjpeg(40000, 60000) with { FormatsHash = 8 }).Criterion);
        var size = SignalEvaluator.Calibrate(on, Mjpeg(9000, 9010));
        Assert.Equal(SignalCriterion.CompressedSize, size.Criterion);
        Assert.Equal(SignalState.NoSignal, SignalEvaluator.Evaluate(Mjpeg(9005, 9005), size));
        Assert.Equal(SignalState.Signal, SignalEvaluator.Evaluate(Mjpeg(3000, 3000), size)); // Pantalla negra del juego.
        Assert.Equal(SignalCriterion.NotDetectable, SignalEvaluator.Calibrate(on, Mjpeg(41000, 59000)).Criterion);
        Assert.Throws<InvalidOperationException>(() => SignalEvaluator.Calibrate(new(ProbeOutcome.NoFrames), on));
    }

    [Fact]
    public void Un_corte_breve_no_cuenta_y_uno_largo_si()
    {
        var time = new FakeTime();
        var m = new SignalStateMachine(time);
        SignalTransition Step(SignalState s, int seconds) { time.Advance(TimeSpan.FromSeconds(seconds)); return m.Update(s, Delay); }
        Assert.Equal(SignalTransition.None, Step(SignalState.Signal, 0));
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 5));
        Assert.Equal(SignalTransition.None, Step(SignalState.Signal, 10));
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 5));
        Assert.Equal(SignalTransition.None, Step(SignalState.InUse, 20)); // OBS abre la capturadora: no demuestra nada.
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 20));
        Assert.Equal(SignalTransition.Lost, Step(SignalState.NoSignal, 31));
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 60));
        Assert.Equal(SignalTransition.Restored, Step(SignalState.Signal, 5));
        Assert.Equal(SignalTransition.None, Step(SignalState.DeviceDisconnected, 5));
        Assert.Equal(SignalTransition.DeviceRemoved, Step(SignalState.DeviceDisconnected, 5));
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 5)); // Reconectada: aún no se ha vuelto a ver la señal.
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 300));
        Assert.Equal(SignalTransition.None, Step(SignalState.Signal, 5));
        Assert.Equal(SignalTransition.None, Step(SignalState.NoSignal, 5));
        Assert.Equal(SignalTransition.Lost, Step(SignalState.NoSignal, 31));
    }

    [Fact]
    public void Sin_senal_previa_no_se_retira_la_actividad()
    {
        var m = new SignalStateMachine(new FakeTime());
        Assert.Equal(SignalTransition.None, m.Update(SignalState.NoSignal, TimeSpan.Zero));
        Assert.Equal(SignalTransition.None, m.Update(SignalState.DeviceDisconnected, Delay));
    }

    [Fact]
    public void Sin_calibrar_tambien_detecta_que_dejan_de_llegar_fotogramas()
    {
        var time = new FakeTime();
        var m = new SignalStateMachine(time);
        Assert.Equal(SignalTransition.None, m.Update(SignalState.Unverified, Delay));
        Assert.Equal(SignalTransition.None, m.Update(SignalState.NoSignal, Delay));
        time.Advance(Delay);
        Assert.Equal(SignalTransition.Lost, m.Update(SignalState.NoSignal, Delay));
        Assert.Equal(SignalTransition.Restored, m.Update(SignalState.Unverified, Delay));
    }

    [Fact]
    public async Task El_monitor_selecciona_mide_y_detecta_la_desconexion()
    {
        using var t = new TempFolder();
        var time = new FakeTime();
        var settings = new SettingsStore(t.File("c.json"));
        IReadOnlyList<CaptureDevice> devices = [Dev("Integrated Camera", pid: "0009"), Dev("UGREEN 25173")];
        var probe = new ProbeResult(ProbeOutcome.Frames, new("MJPEG", 640, 480, 30, 0), 60, 1, 2, 1.5, 7, DecoderLocked: true);
        var seen = new List<SignalTransition>();
        await using var m = new CaptureMonitor(settings, () => devices, (_, _) => Task.FromResult(probe), time);
        m.Transition += seen.Add;
        await m.StepAsync(default);
        Assert.Equal(("UGREEN 25173", SignalState.Signal), (m.Selected!.Name, m.State));
        Assert.Equal(m.Selected.Path, settings.Current.CaptureDevicePath);
        probe = probe with { DecoderLocked = false };
        await m.StepAsync(default);
        time.Advance(TimeSpan.FromSeconds(31));
        await m.StepAsync(default);
        devices = [];
        m.NotifyDevicesChanged();
        await m.StepAsync(default);
        Assert.Equal(SignalState.DeviceDisconnected, m.State);
        Assert.Equal([SignalTransition.Lost], seen);
    }

    [Fact]
    public async Task Un_fallo_pasajero_al_abrir_no_detiene_la_vigilancia()
    {
        using var t = new TempFolder();
        var settings = new SettingsStore(t.File("c.json"));
        settings.Update(s => s.ProbeIntervalSeconds = 1);
        var calls = 0;
        var good = new ProbeResult(ProbeOutcome.Frames, new("MJPEG", 640, 480, 30, 0), 60, 1, 2, 1.5, 7, DecoderLocked: true);
        // Windows sigue enumerando el dispositivo, pero la primera apertura dice que no existe. No llega ningún aviso de hardware.
        await using var m = new CaptureMonitor(settings, () => [Dev("UGREEN 25173")],
            (_, _) => Task.FromResult(Interlocked.Increment(ref calls) == 1 ? good with { Outcome = ProbeOutcome.Missing } : good));
        m.Start();
        await Wait.Until(() => m.State == SignalState.Signal);
    }

    [Fact]
    public void Elige_el_formato_mas_ligero()
    {
        VideoFormat[] f = [new("YUY2", 1920, 1080, 60, 0), new("MJPEG", 3840, 2160, 60, 1), new("MJPEG", 640, 480, 30, 2), new("NV12", 640, 480, 30, 3)];
        Assert.Equal(2, SignalProbe.ChooseLightest(f)!.Index);
        Assert.Equal(3, SignalProbe.ChooseLightest([f[0], f[3]])!.Index);
    }

    /// <summary>Ejercita de verdad la interoperabilidad con Media Foundation usando un archivo de Windows.</summary>
    [Fact]
    public async Task El_lector_de_Media_Foundation_cuenta_muestras_reales()
    {
        var wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
        if (!File.Exists(wav)) return;
        var r = await SignalProbe.RunFileAsync(wav, TimeSpan.FromMilliseconds(300));
        Assert.Equal(ProbeOutcome.Frames, r.Outcome);
        Assert.True(r is { Frames: > 0, MinBytes: > 0 } && r.MaxBytes >= r.MinBytes);
    }

    [Fact]
    public async Task Un_dispositivo_inexistente_figura_como_desconectado()
    {
        var r = await SignalProbe.RunAsync(@"\\?\usb#vid_ffff&pid_ffff&mi_00#0#{e5323777-f976-4f5b-9b55-b94699c46e44}\global", TimeSpan.Zero);
        Assert.True(r.Outcome == ProbeOutcome.Missing, $"{r.Outcome} 0x{r.HResult:X8}");
    }

    [Fact]
    public void La_enumeracion_real_no_falla() => Assert.NotNull(CaptureEnumerator.Enumerate());
}
