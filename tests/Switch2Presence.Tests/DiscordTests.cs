using System.Text;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Tests;

public class DiscordTests
{
    [Fact]
    public void Detener_funciona_aunque_no_se_pueda_guardar()
    {
        using var t = new TempFolder();
        List<Presence?> sent = [];
        var db = new Switch2Presence.Core.Data.Database(t.File("a.db"));
        using var a = new Switch2Presence.Core.Sessions.ActivityController(new(t.File("c.json")), new(db), sent.Add);
        a.Play(new() { Id = "c:1", Title = "Uno" });
        using (var c = db.Open()) Switch2Presence.Core.Data.Database.Execute(c, "DROP TABLE sessions");
        a.Stop();
        Assert.Equal(Switch2Presence.Core.Sessions.ActivityStatus.Stopped, a.Status);
        Assert.Null(sent[^1]);
    }

    private const string AppId = "123456789012345678";
    private static Presence P(string title, string cover = "https://www.nintendo.com/a.jpg") => new(title, "Jugando en Nintendo Switch 2", cover, null, "Nintendo Switch 2", DateTimeOffset.UtcNow);
    private static (SettingsStore, string) Setup(TempFolder t)
    {
        var s = new SettingsStore(t.File("c.json"));
        s.Update(x => x.DiscordApplicationId = AppId);
        return (s, $"s2dp-{Guid.NewGuid():N}-");
    }

    [Fact]
    public async Task Publica_cambia_y_retira_la_actividad()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var discord = new FakeDiscord(prefix);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        service.Set(P("Mario Kart World", "https://www.nintendo.com/mk.jpg"));
        await Wait.Until(() => service.Published?.GameTitle == "Mario Kart World");
        Assert.True(service.LastResult!.CoverRegistered);
        service.Set(P("Donkey Kong Bananza", "https://www.nintendo.com/dk.jpg"));
        await Wait.Until(() => service.Published?.GameTitle == "Donkey Kong Bananza");
        service.Set(null);
        await Wait.Until(() => discord.Activities.Count == 3 && service.Published is null);
        var a = discord.Activities.ToArray();
        Assert.Equal("Mario Kart World", (string?)a[0]!["name"]);
        Assert.Equal("https://www.nintendo.com/dk.jpg", (string?)a[1]!["assets"]!["large_image"]);
        Assert.Equal("Jugando en Nintendo Switch 2", (string?)a[1]!["details"]);
        Assert.True((long)a[1]!["timestamps"]!["start"]! > 1_600_000_000_000);
        Assert.Null(a[2]);
    }

    [Fact]
    public void El_detalle_va_en_su_propia_linea()
    {
        var p = P("Mario Kart World") with { Detail = new PlayDetail(ConsoleMode.Dock, 4, "Copa Champiñón").Text(false) };
        var a = p.ToActivity(gameAsName: true);
        Assert.Equal(("Jugando en Nintendo Switch 2", "Modo dock, 4 jugadores, Copa Champiñón"), ((string?)a["details"], (string?)a["state"]));
        Assert.Null(a["buttons"]);
        Assert.Equal("Jugando en Nintendo Switch 2, modo dock, 4 jugadores, Copa Champiñón", (string?)p.ToActivity(gameAsName: false)["state"]);
        a = (p with { Detail = new PlayDetail(ConsoleMode.Hidden).Text(true), ShowTime = false, LinkButton = true }).ToActivity(true);
        Assert.True(a["state"] is null && a["timestamps"] is null);
        Assert.Equal(UpdateCheck.Page, (string?)a["buttons"]![0]!["url"]);
        Assert.Equal("SW-1234-5678-9012", PlayDetail.FriendCode("sw 1234 5678 9012"));
        Assert.Equal("", PlayDetail.FriendCode(" "));
        Assert.All(["123", "XX-1234-5678-9012", "hola"], x => Assert.Null(PlayDetail.FriendCode(x)));
    }

    [Fact]
    public void Verla_en_LinkPulse_tambien_demuestra_el_dock_si_la_capturadora_lo_permite()
    {
        using var t = new TempFolder();
        var (settings, _) = Setup(t);
        var sent = new List<Presence?>();
        using var a = new Switch2Presence.Core.Sessions.ActivityController(settings, new(new Switch2Presence.Core.Data.Database(t.File("a.db"))), sent.Add);
        var game = new Switch2Presence.Core.Library.Game { Id = "Zelda", Title = "Zelda", Platform = Switch2Presence.Core.Library.GamePlatform.Switch2 };
        a.OnCapture(SignalState.Viewing, true);
        a.Play(game, handheld: true);
        Assert.Equal("Modo portátil", sent[^1]!.Detail);
        a.OnCapture(SignalState.Viewing, true, proven: true);
        Assert.Equal("Modo dock", sent[^1]!.Detail);
    }

    /// <summary>Dock con señal o capturadora; portátil si no la hay o si la partida viene del móvil. Lo elegido a mano manda.</summary>
    [Fact]
    public void El_modo_de_la_consola_se_deduce_solo()
    {
        using var t = new TempFolder();
        var (settings, _) = Setup(t);
        settings.Update(s => s.StopOnSignalLost = false);
        var sent = new List<Presence?>();
        using var a = new Switch2Presence.Core.Sessions.ActivityController(settings, new(new Switch2Presence.Core.Data.Database(t.File("a.db"))), sent.Add);
        Switch2Presence.Core.Library.Game G(string id) => new() { Id = id, Title = id, Platform = Switch2Presence.Core.Library.GamePlatform.Switch2 };
        a.Play(G("Zelda"));
        Assert.Equal("Modo portátil", sent[^1]!.Detail);
        a.OnCapture(SignalState.Signal, true);
        Assert.Equal("Modo dock", sent[^1]!.Detail);
        Assert.Equal(sent[0]!.Start, sent[^1]!.Start, TimeSpan.FromMilliseconds(1)); // El tiempo no se reinicia.
        a.OnCapture(SignalState.NoSignal, true); // Un corte breve, por ejemplo al cambiar de resolución.
        Assert.Equal("Modo dock", sent[^1]!.Detail);
        a.OnSignal(SignalTransition.Lost);
        Assert.Equal("Modo portátil", sent[^1]!.Detail);

        a.OnCapture(SignalState.InUse, true); // OBS está usando la capturadora.
        Assert.Equal("Modo dock", sent[^1]!.Detail);
        a.Play(G("Mario"), handheld: true); // Desde el móvil, sin señal confirmada.
        Assert.Equal("Modo portátil", sent[^1]!.Detail);
        a.OnCapture(SignalState.Signal, true);
        Assert.Equal(("Modo dock", false), (sent[^1]!.Detail, a.Handheld));

        a.OnCapture(SignalState.DeviceDisconnected, false); // Desconectar la capturadora no toca la partida en curso...
        Assert.Equal("Modo dock", sent[^1]!.Detail);
        a.Play(G("Pikmin")); // ...pero la siguiente ya no la tiene.
        Assert.Equal("Modo portátil", sent[^1]!.Detail);
        a.OnCapture(SignalState.Signal, true);

        a.SetDetail(new(ConsoleMode.Handheld, 2, "Templo"));
        Assert.Equal("Modo portátil, 2 jugadores, Templo", sent[^1]!.Detail);
        a.Play(G("Zelda"));
        Assert.Equal(new PlayDetail(ConsoleMode.Handheld), a.Detail); // El modo se recuerda; el mensaje es de cada juego.
        Assert.Equal(ConsoleMode.Handheld, new SettingsStore(t.File("c.json")).Current.ConsoleMode);
        a.OnSignal(SignalTransition.Restored); // La señal demuestra que ya no está en portátil.
        Assert.Equal((ConsoleMode.Auto, "Modo dock"), (a.Detail.Mode, sent[^1]!.Detail));
    }

    [Fact]
    public async Task Si_Discord_ignora_el_titulo_usa_el_modo_compatible()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var discord = new FakeDiscord(prefix, honorsName: false);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        service.Set(P("Hades II"));
        await Wait.Until(() => service.Published is not null);
        var last = discord.Activities.Last()!;
        Assert.Equal(2, discord.Activities.Count);
        Assert.Equal("Hades II", (string?)last["details"]);
        Assert.Equal("Jugando en Nintendo Switch 2", (string?)last["state"]);
        Assert.Equal(2, (int)last["status_display_type"]!);
        service.Set(P("Metroid Prime 4"));
        await Wait.Until(() => service.Published?.GameTitle == "Metroid Prime 4");
        Assert.Equal(3, discord.Activities.Count); // Ya no reintenta el título.
    }

    [Fact]
    public async Task Tras_reiniciar_Discord_vuelve_a_publicar()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        await Wait.Until(() => service.State == DiscordState.DiscordNotRunning);
        service.Set(P("Splatoon 3"));
        await using (var first = new FakeDiscord(prefix)) await Wait.Until(() => service.Published is not null);
        await Wait.Until(() => service.State == DiscordState.DiscordNotRunning && service.Published is null);
        await using var second = new FakeDiscord(prefix);
        await Wait.Until(() => service.Published?.GameTitle == "Splatoon 3");
    }

    /// <summary>Discord abierto con el canal local colgado: no es lo mismo que cerrado, y hay que recuperarse solo.</summary>
    [Fact]
    public async Task Distingue_un_Discord_que_no_responde_de_uno_cerrado()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        using (var stuck = new System.IO.Pipes.NamedPipeServerStream(prefix + "0", System.IO.Pipes.PipeDirection.InOut, 1, System.IO.Pipes.PipeTransmissionMode.Byte, System.IO.Pipes.PipeOptions.Asynchronous))
        using (var other = new System.IO.Pipes.NamedPipeClientStream(".", prefix + "0", System.IO.Pipes.PipeDirection.InOut))
        {
            other.Connect(2000);
            service.Start();
            service.Set(P("Splatoon 3"));
            await Wait.Until(() => service.State == DiscordState.NotResponding);
            Assert.Null(service.Published);
        }
        await Wait.Until(() => service.State == DiscordState.DiscordNotRunning);
        await using var discord = new FakeDiscord(prefix);
        await Wait.Until(() => service.Published?.GameTitle == "Splatoon 3");
    }

    /// <summary>El PONG y la primera actividad se cruzan: antes podía bloquear la conexión.</summary>
    [Fact]
    public async Task La_conexion_no_se_bloquea_al_cruzarse_PING_y_actividad()
    {
        for (var i = 0; i < 60; i++)
        {
            using var t = new TempFolder();
            var (settings, prefix) = Setup(t);
            await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(20));
            service.Start();
            service.Set(P("Splatoon 3"));
            await using var discord = new FakeDiscord(prefix);
            await Wait.Until(() => service.Published is not null, 5);
        }
    }

    [Fact]
    public async Task Informa_de_un_Application_ID_rechazado()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var discord = new FakeDiscord(prefix, rejectId: true);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        await Wait.Until(() => service.State == DiscordState.InvalidApplicationId);
    }

    [Fact]
    public async Task Los_cambios_rapidos_se_agrupan_y_gana_el_ultimo()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var discord = new FakeDiscord(prefix);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        await Wait.Until(() => service.State == DiscordState.Connected);
        for (var i = 0; i < 12; i++) { service.Set(P("Juego " + i)); await Task.Delay(40); }
        await Wait.Until(() => service.Published?.GameTitle == "Juego 11", 30);
        Assert.True(discord.Activities.Count <= 5);
    }

    [Fact]
    public async Task Detener_es_inmediato_y_no_se_reenvia_lo_mismo()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var discord = new FakeDiscord(prefix);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        for (var i = 0; i < 4; i++) { var n = "Juego " + i; service.Set(P(n)); await Wait.Until(() => service.Published?.GameTitle == n); }
        service.Set(service.Published! with { Start = service.Published!.Start.AddMilliseconds(5) });
        await Task.Delay(200);
        Assert.Equal(4, discord.Activities.Count);
        service.Set(null); // Con el límite de envíos agotado.
        await Wait.Until(() => service.Published is null && discord.Activities.Count == 5, 2);
    }

    [Fact]
    public async Task Detener_interrumpe_un_cambio_en_espera()
    {
        using var t = new TempFolder();
        var (settings, prefix) = Setup(t);
        await using var discord = new FakeDiscord(prefix);
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(100));
        service.Start();
        for (var i = 0; i < 4; i++) { var n = "Juego " + i; service.Set(P(n)); await Wait.Until(() => service.Published?.GameTitle == n); }
        service.Set(P("Quinto")); // Queda esperando el límite de envíos.
        await Task.Delay(300);
        Assert.Equal(4, discord.Activities.Count);
        service.Set(null);
        await Wait.Until(() => service.Published is null && discord.Activities.Count == 5, 2);
        await Task.Delay(300);
        Assert.Equal(5, discord.Activities.Count); // Retirada una sola vez y sin publicar el juego descartado.
    }

    [Theory]
    [InlineData("A")]
    [InlineData("ゼルダの伝説 ゼルダの伝説 ゼルダの伝説 ゼルダの伝説 ゼルダの伝説 ゼルダの伝説 ゼルダの伝説 ゼルダの伝説")]
    public void Los_textos_respetan_los_limites(string text) =>
        Assert.InRange(Encoding.UTF8.GetByteCount(Presence.Fit(text)), 2, 128);
}
