using System.Collections.Concurrent;
using System.Net;
using System.Text;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Tests;

public class AccountTests
{
    private const string AppId = "123456789012345678";
    private const string Token = """{"access_token":"ACCESO-1","refresh_token":"RENOVAR-1","expires_in":604800,"scope":"openid sdk.social_layer_presence","token_type":"Bearer"}""";

    private sealed class Server(Func<string, string, (int, string)> answer) : HttpMessageHandler
    {
        public ConcurrentQueue<(string Url, string Body)> Requests { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var body = r.Content is null ? "" : await r.Content.ReadAsStringAsync(ct);
            Requests.Enqueue((r.RequestUri!.ToString(), body));
            var (code, text) = answer(r.RequestUri.AbsolutePath, body);
            return new((HttpStatusCode)code) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
        }
    }

    private static (int, string) Good(string path, string body) => path.EndsWith("/userinfo") ? (200, """{"sub":"1","nickname":"Jugadora","picture":"https://cdn.discordapp.com/a.png"}""") : (200, Token);

    private static async Task<DiscordAccount> Signed(TempFolder t, HttpMessageHandler h, TimeProvider? time = null)
    {
        var a = new DiscordAccount(new HttpClient(h), t.File("cuenta.dat"), time);
        await a.SignInAsync(LoginAttempt.Create(AppId), "codigo", default);
        return a;
    }

    private sealed class Clock : TimeProvider { public TimeSpan Shift; public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow + Shift; }

    [Fact]
    public void La_direccion_de_inicio_pide_solo_presencia_y_usa_PKCE()
    {
        var a = LoginAttempt.Create(AppId);
        Assert.True(LoginAttempt.IsDiscord(a.Url));
        Assert.Contains("scope=openid%20sdk.social_layer_presence&", a.Url.AbsoluteUri);
        Assert.Contains("code_challenge_method=S256", a.Url.Query);
        Assert.DoesNotContain(a.Verifier, a.Url.AbsoluteUri);
        Assert.InRange(a.Verifier.Length, 43, 128);
        Assert.NotEqual(a.State, LoginAttempt.Create(AppId).State);
    }

    [Theory]
    [InlineData("https://discord.com/login", true)]
    [InlineData("https://support.discord.com/x", true)]
    [InlineData("http://discord.com/login", false)]
    [InlineData("https://discord.com.malo.net/login", false)]
    [InlineData("https://malodiscord.com/login", false)]
    [InlineData("https://discord.com@malo.net/", false)]
    [InlineData("https://discord.com:8443/", false)]
    public void La_ventana_solo_navega_por_Discord(string url, bool ok) => Assert.Equal(ok, LoginAttempt.IsDiscord(new Uri(url)));

    [Fact]
    public void Solo_acepta_la_respuesta_de_este_inicio()
    {
        var a = LoginAttempt.Create(AppId);
        Assert.Equal("abc", a.ReadCode(new Uri($"http://127.0.0.1/callback?code=abc&state={a.State}")));
        Assert.Null(a.ReadCode(new Uri($"http://127.0.0.1/callback?error=access_denied&error_description=no+quiso&state={a.State}")));
        Assert.Throws<InvalidOperationException>(() => a.ReadCode(new Uri("http://127.0.0.1/callback?code=abc&state=otro")));
        Assert.Throws<InvalidOperationException>(() => a.ReadCode(new Uri("http://127.0.0.1/callback?code=abc")));
        Assert.False(LoginAttempt.IsRedirect(new Uri("https://127.0.0.1/callback")));
        Assert.False(LoginAttempt.IsRedirect(new Uri("http://127.0.0.1.malo.net/callback")));
    }

    [Fact]
    public async Task Guarda_la_cuenta_cifrada_y_la_recupera()
    {
        using var t = new TempFolder();
        await Signed(t, new Server(Good));
        var raw = Encoding.UTF8.GetString(File.ReadAllBytes(t.File("cuenta.dat")));
        foreach (var secret in new[] { "ACCESO-1", "RENOVAR-1", "Jugadora" }) Assert.DoesNotContain(secret, raw);
        var again = new DiscordAccount(new HttpClient(new Server(Good)), t.File("cuenta.dat"));
        Assert.Equal((AccountState.SignedIn, "Jugadora"), (again.State, again.Name));
        Assert.True(again.Works(AppId));
        Assert.False(again.Works("999999999999999999"));
        Assert.Equal("ACCESO-1", await again.GetTokenAsync(false, default));
    }

    [Fact]
    public async Task Rechaza_un_permiso_sin_presencia()
    {
        using var t = new TempFolder();
        await Assert.ThrowsAsync<InvalidOperationException>(() => Signed(t, new Server((_, _) => (200, Token.Replace("sdk.social_layer_presence", "identify")))));
        Assert.False(File.Exists(t.File("cuenta.dat")));
    }

    [Fact]
    public async Task Renueva_antes_de_caducar_y_avisa_si_se_retiro_el_permiso()
    {
        using var t = new TempFolder();
        var clock = new Clock();
        var mode = "bien";
        var server = new Server((path, body) => !body.Contains("refresh_token&") ? Good(path, body) : mode switch
        {
            "bien" => (200, Token.Replace("-1", "-2")), "caido" => (503, ""), _ => (400, """{"error":"invalid_grant"}""")
        });
        var a = await Signed(t, server, clock);
        clock.Shift = TimeSpan.FromDays(5);
        Assert.Equal("ACCESO-1", await a.GetTokenAsync(false, default));
        clock.Shift = TimeSpan.FromDays(6.5);
        Assert.Equal("ACCESO-2", await a.GetTokenAsync(false, default));
        mode = "caido"; // Discord caído: el permiso actual todavía vale.
        clock.Shift = TimeSpan.FromDays(13);
        Assert.Equal("ACCESO-2", await a.GetTokenAsync(false, default));
        clock.Shift = TimeSpan.FromDays(14); // Ya caducado: es un fallo de red, no una cuenta perdida.
        await Assert.ThrowsAsync<HttpRequestException>(() => a.GetTokenAsync(false, default));
        Assert.Equal(AccountState.SignedIn, a.State);
        mode = "retirado";
        Assert.Null(await a.GetTokenAsync(false, default));
        Assert.Equal(AccountState.Expired, a.State);
        Assert.Equal(AccountState.Expired, new DiscordAccount(new HttpClient(server), t.File("cuenta.dat")).State);
    }

    [Fact]
    public async Task Desconectar_borra_el_permiso_y_lo_anula_en_Discord()
    {
        using var t = new TempFolder();
        var server = new Server((path, body) => path.EndsWith("/revoke") ? (200, "") : Good(path, body));
        var a = await Signed(t, server);
        Assert.True(await a.SignOutAsync());
        Assert.False(File.Exists(t.File("cuenta.dat")));
        Assert.Contains(server.Requests, r => r.Url.EndsWith("/token/revoke") && r.Body.Contains("RENOVAR-1"));
        Assert.Null(await a.GetTokenAsync(false, default));
    }

    private sealed class FakeSocial : ISocialClient
    {
        public string Token = "";
        public SocialStatus Status { get; set; }
        public string? Error { get; set; }
        public bool Unauthorized { get; set; }
        public string? UserName => "Jugadora";
        public Func<string, bool> Accepts = _ => true;
        public ConcurrentQueue<string> Log = [];
        private Action? _next;
        public void SetToken(string token, bool connect) { Token = token; Log.Enqueue("token " + token); if (connect) _next = () => { if (Accepts(token)) Status = SocialStatus.Ready; else (Status, Unauthorized) = (SocialStatus.Closed, true); }; }
        public void Update(Presence p, bool gameAsName, Action<string?> done) => _next = () => { Log.Enqueue("juego " + p.GameTitle); done(null); };
        public void Clear() => Log.Enqueue("quitar");
        public void Pump() { var n = _next; _next = null; n?.Invoke(); }
        public void Dispose() => Log.Enqueue("cerrar");
    }

    private static Presence P(string title) => new(title, "Jugando en Nintendo Switch 2", null, null, "Nintendo Switch 2", DateTimeOffset.UtcNow);

    [Fact]
    public async Task Con_la_cuenta_publica_sin_Discord_abierto()
    {
        using var t = new TempFolder();
        var settings = new SettingsStore(t.File("c.json"));
        settings.Update(s => s.DiscordApplicationId = AppId);
        var account = await Signed(t, new Server(Good));
        var clients = new ConcurrentQueue<FakeSocial>();
        var service = new DiscordPresenceService(settings, $"s2dp-{Guid.NewGuid():N}-", TimeSpan.FromMilliseconds(50), account, _ => { var c = new FakeSocial(); clients.Enqueue(c); return c; });
        service.Start();
        await Wait.Until(() => service.State == DiscordState.Connected);
        Assert.Empty(clients); // Sin juego no se conecta: no aparentas estar en línea.
        service.Set(P("Hades II"));
        await Wait.Until(() => service.Published?.GameTitle == "Hades II");
        service.Set(P("Splatoon 3"));
        await Wait.Until(() => service.Published?.GameTitle == "Splatoon 3");
        service.Set(null);
        await Wait.Until(() => service.Published is null);
        var client = Assert.Single(clients);
        Assert.Equal(["token ACCESO-1", "juego Hades II", "juego Splatoon 3", "quitar"], client.Log.Take(4));
        await service.DisposeAsync();
        Assert.Equal("cerrar", client.Log.Last());
    }

    [Fact]
    public async Task Vuelve_a_publicar_al_recuperar_la_conexion_y_renueva_un_permiso_rechazado()
    {
        using var t = new TempFolder();
        var settings = new SettingsStore(t.File("c.json"));
        settings.Update(s => s.DiscordApplicationId = AppId);
        var account = await Signed(t, new Server((path, body) => body.Contains("grant_type=refresh_token") ? (200, Token.Replace("-1", "-2")) : Good(path, body)));
        var clients = new ConcurrentQueue<FakeSocial>();
        await using var service = new DiscordPresenceService(settings, $"s2dp-{Guid.NewGuid():N}-", TimeSpan.FromMilliseconds(50), account, _ => { var c = new FakeSocial { Accepts = x => x == "ACCESO-2" }; clients.Enqueue(c); return c; });
        service.Start();
        service.Set(P("Hades II"));
        await Wait.Until(() => service.Published is not null);
        Assert.Equal(2, clients.Count);
        var live = clients.Last();
        live.Status = SocialStatus.Connecting; // Corte de red: el SDK se reconecta solo.
        await Wait.Until(() => service.State == DiscordState.Connecting);
        live.Status = SocialStatus.Ready;
        await Wait.Until(() => service.Published is not null && live.Log.Count(x => x == "juego Hades II") == 2);
    }

    /// <summary>Al conectar o desconectar la cuenta con un juego en marcha, la partida cambia de vía sin duplicarse.</summary>
    [Fact]
    public async Task Cambia_de_via_con_la_partida_en_marcha()
    {
        using var t = new TempFolder();
        var settings = new SettingsStore(t.File("c.json"));
        settings.Update(s => s.DiscordApplicationId = AppId);
        var prefix = $"s2dp-{Guid.NewGuid():N}-";
        await using var discord = new FakeDiscord(prefix);
        var account = new DiscordAccount(new HttpClient(new Server(Good)), t.File("cuenta.dat"));
        var clients = new ConcurrentQueue<FakeSocial>();
        await using var service = new DiscordPresenceService(settings, prefix, TimeSpan.FromMilliseconds(50), account, _ => { var c = new FakeSocial(); clients.Enqueue(c); return c; });
        service.Start();
        service.Set(P("Hades II"));
        await Wait.Until(() => service.Published is not null && discord.Activities.Count == 1);
        await account.SignInAsync(LoginAttempt.Create(AppId), "codigo", default);
        await Wait.Until(() => clients.Any(c => c.Log.Contains("juego Hades II")) && service.Published is not null);
        Assert.Null(discord.Activities.Last()); // Se retiró de la otra vía.
        await account.SignOutAsync();
        await Wait.Until(() => clients.Last().Log.Contains("cerrar"));
    }

    /// <summary>Carga la biblioteca oficial y recorre las llamadas sin cuenta. Solo si está en este equipo.</summary>
    [Fact]
    public async Task El_SDK_oficial_rechaza_un_permiso_falso_sin_fallar()
    {
        if (!SocialClient.Included) return;
        using var c = new SocialClient(123456789012345678);
        c.SetToken("permiso-falso", connect: true);
        for (var i = 0; i < 200 && c.Status == SocialStatus.Connecting; i++) { c.Pump(); await Task.Delay(50); }
        Assert.Equal(SocialStatus.Closed, c.Status);
        Assert.NotNull(c.Error);
        Assert.Null(c.UserName);
        c.Clear();
    }
}
