using System.Net.Security;
using System.Net.Sockets;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Web;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Remote;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Tests;

public class RemoteTests
{
    private sealed class Rig : IAsyncDisposable
    {
        private readonly TempFolder _folder = new();
        public readonly SettingsStore Settings;
        public readonly HistoryRepository History;
        public readonly ActivityController Activity;
        public readonly RemoteServer Server;
        public readonly GameLibrary Library;
        private readonly DiscordPresenceService _discord;
        private readonly CaptureMonitor _capture;
        public Rig()
        {
            var db = new Database(_folder.File("a.db"));
            Settings = new(_folder.File("c.json"));
            Settings.Update(s => (s.RemoteEnabled, s.RemotePort) = (true, 0));
            History = new(db);
            var library = Library = new GameLibrary(db);
            library.Import([new("1", "Mario Kart World", 2, "https://www.nintendo.com/mk.jpg", null, null, null, null)], "2026-01-01");
            Activity = new(Settings, History, _ => { });
            _discord = new(Settings);
            _capture = new(Settings, () => []);
            Server = new(Settings, Activity, library, History, _discord, _capture, _folder.File("id.dat"));
        }
        public async ValueTask DisposeAsync()
        {
            await Server.DisposeAsync(); await _capture.DisposeAsync(); await _discord.DisposeAsync(); Activity.Dispose(); _folder.Dispose();
        }
    }

    /// <summary>Cliente mínimo equivalente al de Android: comprueba la huella del certificado.</summary>
    private sealed class Phone : IDisposable
    {
        private readonly TcpClient _tcp = new();
        private SslStream _tls = null!;
        private StreamReader _reader = null!;
        public readonly List<JsonObject> States = [];
        public static async Task<Phone> Connect(int port, string fingerprint)
        {
            var p = new Phone();
            await p._tcp.ConnectAsync(IPAddress.Loopback, port);
            p._tls = new(p._tcp.GetStream(), false, (_, c, _, _) => RemoteIdentity.Base64Url(SHA256.HashData(c!.GetRawCertData())) == fingerprint);
            await p._tls.AuthenticateAsClientAsync("pc");
            p._reader = new(p._tls, Encoding.UTF8);
            return p;
        }
        public Task Raw(string line) => _tls.WriteAsync(Encoding.UTF8.GetBytes(line + "\n")).AsTask();
        public async Task<JsonObject?> Read()
        {
            var line = await _reader.ReadLineAsync(new CancellationTokenSource(5000).Token);
            return line is null ? null : JsonNode.Parse(line)!.AsObject();
        }
        public async Task<JsonObject> Ask(JsonObject m)
        {
            m["n"] = 7;
            await Raw(m.ToJsonString());
            while (await Read() is { } a) { if (a["n"] is not null) return a; States.Add(a); }
            throw new IOException("cerrado");
        }
        public void Dispose() => _tcp.Dispose();
    }

    private static (string Fingerprint, string Code) Parse(string link)
    {
        var q = HttpUtility.ParseQueryString(new Uri(link).Query);
        return (q["f"]!, q["c"]!);
    }

    private static async Task<(Phone Phone, string Token, string Fingerprint)> Pair(Rig r)
    {
        var (f, c) = Parse(r.Server.CreatePairingLink());
        var phone = await Phone.Connect(r.Server.Port, f);
        await phone.Raw(new JsonObject { ["op"] = "pair", ["code"] = c, ["name"] = "Pixel" }.ToJsonString());
        var a = (await phone.Read())!;
        Assert.True((bool)a["ok"]!);
        return (phone, (string)a["token"]!, f);
    }

    [Fact]
    public async Task Vincula_controla_y_recibe_los_cambios()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (phone, token, f) = await Pair(r);
        using (phone)
        {
            var a = await phone.Ask(new() { ["op"] = "play", ["game"] = new JsonObject { ["id"] = "n:1", ["title"] = "x" } });
            Assert.Equal("Mario Kart World", (string?)a["state"]!["game"]!["title"]); // Manda la ficha del PC.
            Assert.Equal((ActivityStatus.Playing, true), (r.Activity.Status, r.Activity.Handheld));
            r.Activity.OnSignal(SignalTransition.Lost); // En modo portátil no hay señal y es normal.
            Assert.Equal(ActivityStatus.Playing, r.Activity.Status);
            r.Activity.OnSignal(SignalTransition.Restored); // De vuelta al dock.
            r.Activity.OnSignal(SignalTransition.Lost);
            Assert.Equal(ActivityStatus.Stopped, r.Activity.Status);
            for (var i = 0; i < 6; i++) { if ((string?)(await phone.Read())?["state"]?["status"] == "stopped") goto pushed; }
            Assert.Fail("El móvil no recibió el cambio hecho en el PC.");
        }
    pushed:
        Assert.DoesNotContain(token, File.ReadAllText(typeof(SettingsStore).GetField("_file", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(r.Settings)!.ToString()!));
        using var again = await Phone.Connect(r.Server.Port, f);
        await again.Raw(new JsonObject { ["op"] = "auth", ["token"] = token }.ToJsonString());
        Assert.True((bool)(await again.Read())!["ok"]!);
        r.Server.Unpair(r.Settings.Current.RemoteDevices[0].Id); // Desvincular corta en el acto.
        await Assert.ThrowsAnyAsync<Exception>(async () => { while (await again.Read() is not null) { } throw new IOException(); });
        using var denied = await Phone.Connect(r.Server.Port, f);
        await denied.Raw(new JsonObject { ["op"] = "auth", ["token"] = token }.ToJsonString());
        Assert.False((bool)(await denied.Read())!["ok"]!);
    }

    [Fact]
    public async Task El_movil_cambia_el_modo_de_consola_los_jugadores_y_el_mensaje()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (phone, _, _) = await Pair(r);
        using (phone)
        {
            var a = await phone.Ask(new() { ["op"] = "play", ["game"] = new JsonObject { ["id"] = "n:1", ["title"] = "x" } });
            Assert.Equal(("Auto", false), ((string?)a["state"]!["console"], (bool)a["state"]!["docked"]!));
            a = await phone.Ask(new() { ["op"] = "detail", ["console"] = "Handheld", ["players"] = 2, ["note"] = " Copa \n 150cc " });
            Assert.Equal(("Handheld", 2, "Copa 150cc"), ((string?)a["state"]!["console"], (int)a["state"]!["players"]!, (string?)a["state"]!["note"]));
            Assert.Equal("Modo portátil, 2 jugadores, Copa 150cc", r.Activity.DetailText);
            a = await phone.Ask(new() { ["op"] = "play", ["game"] = new JsonObject { ["id"] = "n:2", ["title"] = "y" }, ["elapsed"] = 3_600_000 });
            Assert.InRange((long)a["state"]!["elapsedMs"]!, 3_600_000, 3_660_000);
            a = await phone.Ask(new() { ["op"] = "detail", ["console"] = "Nevera", ["players"] = 900 });
            Assert.Equal(("Auto", 99, ""), ((string?)a["state"]!["console"], (int)a["state"]!["players"]!, (string?)a["state"]!["note"]));
        }
    }

    [Fact]
    public async Task Rechaza_codigos_usados_ordenes_sin_vincular_y_basura()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (f, code) = Parse(r.Server.CreatePairingLink());
        var pair = new JsonObject { ["op"] = "pair", ["code"] = code }.ToJsonString();
        using (var one = await Phone.Connect(r.Server.Port, f)) { await one.Raw(pair); Assert.True((bool)(await one.Read())!["ok"]!); }
        using (var two = await Phone.Connect(r.Server.Port, f)) { await two.Raw(pair); Assert.False((bool)(await two.Read())!["ok"]!); }
        using (var three = await Phone.Connect(r.Server.Port, f)) { await three.Raw("""{"op":"play","game":{"id":"n:1"}}"""); Assert.False((bool)(await three.Read())!["ok"]!); }
        Assert.Equal(ActivityStatus.Stopped, r.Activity.Status);
        await Assert.ThrowsAnyAsync<Exception>(() => Phone.Connect(r.Server.Port, "otra-huella"));
        var (phone, _, _) = await Pair(r);
        using (phone)
        {
            Assert.NotNull((await phone.Ask(new() { ["op"] = "play", ["game"] = new JsonObject { ["id"] = 5 } }))["error"]);
            Assert.NotNull((await phone.Ask(new() { ["op"] = "play" }))["error"]);
            Assert.NotNull((await phone.Ask(new() { ["op"] = "formatear" }))["error"]);
            Assert.True((bool)(await phone.Ask(new() { ["op"] = "ping" }))["ok"]!); // Sigue atendiendo.
        }
    }

    [Fact]
    public async Task El_historial_del_movil_se_une_sin_duplicados()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (phone, _, _) = await Pair(r);
        using var _p = phone;
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        JsonObject Batch(long seconds = 3000) => new() { ["op"] = "sessions", ["items"] = new JsonArray(new JsonObject { ["uid"] = "abcdef123456", ["id"] = "n:1", ["title"] = "Mario Kart World", ["start"] = now - 3600, ["end"] = now, ["seconds"] = seconds }) };
        await phone.Ask(Batch());
        await phone.Ask(Batch());
        Assert.Equal(TimeSpan.FromSeconds(3000), Assert.Single(r.History.Sessions()).Duration);
        // Una sesión dañada se descarta sin impedir que lleguen las demás.
        var mixed = Batch(seconds: 99999);
        mixed["items"]!.AsArray().Add(new JsonObject { ["uid"] = "fedcba654321", ["id"] = "n:1", ["start"] = now, ["end"] = now - 60, ["seconds"] = -60 });
        mixed["items"]!.AsArray().Add(new JsonObject { ["uid"] = "123456fedcba", ["id"] = "n:1", ["start"] = now - 60, ["end"] = now, ["seconds"] = 60 });
        Assert.Equal(1, (int)(await phone.Ask(mixed))["received"]!);
        Assert.Equal(2, r.History.Sessions().Count);
        var history = await phone.Ask(new() { ["op"] = "history" });
        Assert.Equal((2, 7, 2), (history["history"]!.AsArray().Count, history["days"]!.AsArray().Count, (int)history["sessions"]!));
        Assert.Equal((long)history["total"]!, history["top"]!.AsArray().Sum(g => (long)g!["seconds"]!));
        await phone.Ask(new() { ["op"] = "forget", ["sid"] = (long)history["history"]![0]!["sid"]! });
        Assert.Single(r.History.Sessions());
        Assert.NotNull((await phone.Ask(new() { ["op"] = "forget" }))["error"]);
    }

    [Fact]
    public async Task Los_favoritos_se_sincronizan_en_los_dos_sentidos()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (phone, _, _) = await Pair(r);
        using var _p = phone;
        var a = await phone.Ask(new() { ["op"] = "favorites", ["items"] = new JsonArray(new JsonObject { ["id"] = "n:1", ["fav"] = true, ["ago"] = 1000 }) });
        Assert.Equal("n:1", (string?)Assert.Single(a["favorites"]!.AsArray())!["id"]);
        Assert.True(r.Library.Find("n:1")!.IsFavorite);
        r.Library.SetFavorite(r.Library.Find("n:1")!, false); // El móvil se entera por el aviso de estado.
        for (var i = 0; i < 6; i++) if ((int?)(await phone.Read())?["state"]?["favRev"] == r.Library.FavoritesRevision) goto told;
        Assert.Fail("El móvil no supo que cambiaron los favoritos.");
    told:
        a = await phone.Ask(new() { ["op"] = "favorites", ["items"] = new JsonArray() });
        Assert.False((bool)a["favorites"]![0]!["fav"]!);
        Assert.NotNull((await phone.Ask(new() { ["op"] = "favorites", ["items"] = new JsonArray(new JsonObject()) }))["error"]);
    }

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("172.32.1.1", false)]
    [InlineData("8.8.8.8", false)]
    public void Solo_admite_la_red_local(string ip, bool ok) => Assert.Equal(ok, RemoteServer.IsLocal(IPAddress.Parse(ip)));
}
