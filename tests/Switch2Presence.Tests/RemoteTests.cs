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
using Switch2Presence.Core.Personal;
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
        public readonly PersonalStore Personal;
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
            Personal = new(db);
            Activity = new(Settings, History, _ => { }, personal: Personal);
            _discord = new(Settings);
            _capture = new(Settings, () => []);
            Server = new(Settings, Activity, library, History, _discord, _capture, _folder.File("id.dat"), personal: Personal);
            Personal.Changed += Activity.OnPersonal;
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
    public async Task El_historial_y_las_fichas_se_sincronizan_en_los_dos_sentidos()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (phone, _, _) = await Pair(r);
        using var _p = phone;
        var mario = r.Library.Find("n:1")!;
        r.History.Save(r.History.Begin(mario, DateTimeOffset.UtcNow.AddHours(-2)), DateTimeOffset.UtcNow.AddHours(-1), TimeSpan.FromHours(1), closed: true);
        r.History.Begin(mario, DateTimeOffset.UtcNow); // En marcha: todavía no se comparte.
        r.History.SaveCard(new("n:1", mario.Title, mario.Platform, mario.CoverUrl, CardState.Playing, 4, "copa"));
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var a = await phone.Ask(new()
        {
            ["op"] = "sync", ["since"] = 99, ["store"] = "otro",
            ["sessions"] = new JsonArray(new JsonObject { ["uid"] = "abcdef123456", ["id"] = "n:1", ["title"] = "x", ["start"] = now - 60, ["end"] = now, ["seconds"] = 60 }, new JsonObject { ["uid"] = 5 }),
            ["cards"] = new JsonArray(new JsonObject { ["id"] = "n:1", ["status"] = 3, ["rating"] = 5, ["note"] = "antigua", ["ago"] = 3_600_000 }, new JsonObject { ["id"] = "n:9", ["title"] = "Zelda", ["platform"] = 2, ["status"] = 1, ["rating"] = 9, ["ago"] = 10 })
        });
        Assert.Equal((2, 3660L), (a["sessions"]!.AsArray().Count, a["sessions"]!.AsArray().Sum(s => (long)s!["seconds"]!)));
        Assert.All(a["sessions"]!.AsArray(), s => Assert.InRange(((string?)s!["uid"])!.Length, 8, 64));
        Assert.Equal((CardState.Playing, 4, "copa"), (r.History.Card("n:1")!.State, r.History.Card("n:1")!.Rating, r.History.Card("n:1")!.Note)); // Gana la más reciente.
        Assert.Equal((CardState.Pending, 5), (r.History.Card("n:9")!.State, r.History.Card("n:9")!.Rating));
        Assert.Equal(TimeSpan.FromSeconds(3660), r.History.TotalFor("n:1").Total);

        // Solo lo nuevo desde la última vez, y lo borrado en un lado se borra en el otro y no vuelve.
        JsonObject Next(JsonObject last, params string[] gone) => new() { ["op"] = "sync", ["since"] = (long)last["rev"]!, ["store"] = (string)last["store"]!, ["deleted"] = new JsonArray([.. gone.Select(u => new JsonObject { ["uid"] = u })]) };
        var b = await phone.Ask(Next(a));
        Assert.Equal((0, 0, 0, false), (b["sessions"]!.AsArray().Count, b["deleted"]!.AsArray().Count, b["cards"]!.AsArray().Count, (bool)b["more"]!));
        var mine = r.History.Sessions().Single(s => s.Uid != "abcdef123456");
        r.History.Delete(mine.Id);
        var c = await phone.Ask(Next(b, "abcdef123456"));
        Assert.Contains(mine.Uid, c["deleted"]!.AsArray().Select(d => (string?)d));
        Assert.Empty(r.History.Sessions());
        await phone.Ask(new() { ["op"] = "sessions", ["items"] = new JsonArray(new JsonObject { ["uid"] = "abcdef123456", ["id"] = "n:1", ["title"] = "x", ["start"] = now - 60, ["end"] = now, ["seconds"] = 60 }) });
        Assert.Empty(r.History.Sessions());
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

    [Fact]
    public async Task Lo_personalizado_se_sincroniza_en_los_dos_sentidos()
    {
        await using var r = new Rig();
        await r.Server.ApplyAsync();
        var (phone, _, _) = await Pair(r);
        using var _p = phone;
        static JsonObject Item(string id, string data) => new() { ["k"] = "list", ["i"] = id, ["d"] = data, ["ago"] = 1000 };
        var a = await phone.Ask(new() { ["op"] = "personal", ["last"] = false, ["items"] = new JsonArray(Item("a", """{"n":"Uno"}"""), new JsonObject { ["k"] = 3 }) });
        Assert.Null(a["personal"]);
        Assert.Equal("Uno", Assert.Single(r.Personal.Data.Lists).Name);
        r.Personal.Save(new GameList("b", "Dos", "mando", "azul")); // El móvil se entera por el aviso de estado.
        for (var i = 0; i < 6; i++) if ((int?)(await phone.Read())?["state"]?["ownRev"] == r.Personal.Revision) goto told;
        Assert.Fail("El móvil no supo que cambió lo personalizado.");
    told:
        a = await phone.Ask(new() { ["op"] = "personal", ["items"] = new JsonArray(Item("a", "")) });
        Assert.Equal((2, r.Personal.Revision), (a["personal"]!.AsArray().Count, (int)a["ownRev"]!));
        r.Personal.Remove(r.Personal.Data.Lists.Single(l => l.Id == "b"));
        a = await phone.Ask(new() { ["op"] = "personal", ["items"] = new JsonArray() });
        Assert.Contains(a["personal"]!.AsArray(), i => (string?)i!["i"] == "b" && (string?)i["d"] == "");
        a = await phone.Ask(new() { ["op"] = "play", ["game"] = new JsonObject { ["id"] = "n:1", ["title"] = "x" } });
        Assert.Equal("Modo portátil", (string?)a["state"]!["lines"]![1]);
    }

    [Theory]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.5", true)]
    [InlineData("172.20.1.1", true)]
    [InlineData("172.32.1.1", false)]
    [InlineData("8.8.8.8", false)]
    public void Solo_admite_la_red_local(string ip, bool ok) => Assert.Equal(ok, RemoteServer.IsLocal(IPAddress.Parse(ip)));
}
