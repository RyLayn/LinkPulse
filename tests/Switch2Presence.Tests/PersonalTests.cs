using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Tests;

public class PersonalTests
{
    private static readonly PlayDetail Plain = new(ConsoleMode.Dock, 3, "Copa - final");
    private static Game G(string id, GamePlatform p = GamePlatform.Switch2, bool favorite = false) => new() { Id = id, Title = "Juego " + id, Platform = p, IsFavorite = favorite };

    [Theory]
    [InlineData("{modo}, {jugadores}, {mensaje}", "Modo dock, 3 jugadores, Copa - final")]
    [InlineData("{ MODE } · {players}", "Modo dock · 3 jugadores")]
    [InlineData("{codigo}, {modo}", "Modo dock")]
    [InlineData("{consola}, {modo}", "Nintendo Switch 2, modo dock")]
    [InlineData("Hola. {modo}", "Hola. Modo dock")]
    [InlineData("{modo} - {código} - {consola}", "Modo dock - Nintendo Switch 2")]
    [InlineData("{juego} ({codigo})", "Zelda")]
    [InlineData("{codigo}", "")]
    [InlineData("Con {otra} cosa", "Con {otra} cosa")]
    [InlineData("  Hola   {horas} ", "Hola 12 horas jugadas")]
    public void Las_piezas_vacias_se_van_con_su_separador(string template, string text) =>
        Assert.Equal((text, ""), PresenceLines.Of(new("x", "x", "mando", template, ""), "Zelda", GamePlatform.Switch2, Plain, true, TimeSpan.FromHours(12.9), ""));

    [Fact]
    public void Las_piezas_se_guardan_en_espanol_y_se_ensenan_en_cada_idioma()
    {
        Assert.Equal("{mode}, {code} {x}", PresenceLines.Named("{modo}, {código} {x}", true));
        Assert.Equal("{modo}, {codigo} {x}", PresenceLines.Named("{mode}, { code } {x}", false));
        // Lo que escribe el usuario no se vuelve a interpretar como pieza.
        Assert.Equal(("{horas}", ""), PresenceLines.Of(new("x", "x", "mando", "{mensaje}", ""), "Z", GamePlatform.Switch, new(ConsoleMode.Hidden, 1, "{horas}"), false, TimeSpan.FromHours(9), ""));
    }

    [Fact]
    public void De_serie_se_publica_lo_mismo_que_antes()
    {
        using var t = new TempFolder();
        var (sent, db) = (new List<Presence?>(), new Database(t.File("a.db")));
        using var a = new ActivityController(new(t.File("a.json")), new(db), sent.Add, personal: new PersonalStore(db));
        a.Play(G("1"));
        Assert.Equal(("Jugando en Nintendo Switch 2", "Modo portátil", true, false), (sent[^1]!.PlatformText, sent[^1]!.Detail, sent[^1]!.ShowTime, sent[^1]!.LinkButton));
        Assert.Equal("Jugando en Nintendo Switch 2, modo portátil", sent[^1]!.PlatformLine);
    }

    [Fact]
    public void Un_perfil_vacio_no_envia_lineas()
    {
        var a = new Presence("Zelda", "", null, null, "", DateTimeOffset.UnixEpoch).ToActivity(true);
        Assert.True(a["details"] is null && a["state"] is null);
        Assert.Null(new Presence("Zelda", "", null, null, "", DateTimeOffset.UnixEpoch).ToActivity(false)["state"]);
        Assert.Equal("Solo Esto", new Presence("Zelda", "", null, null, "", DateTimeOffset.UnixEpoch, "Solo Esto").PlatformLine);
    }

    [Fact]
    public void Cada_juego_puede_tener_su_perfil_su_modo_y_su_mensaje()
    {
        using var t = new TempFolder();
        var (sent, db, settings) = (new List<Presence?>(), new Database(t.File("a.db")), new SettingsStore(t.File("a.json")));
        var personal = new PersonalStore(db);
        using var a = new ActivityController(settings, new(db), sent.Add, personal: personal);
        personal.Changed += a.OnPersonal;
        personal.Save("1", new OwnGame([], PresenceProfile.Discreet, ConsoleMode.Dock, "Con mi hermano"));
        a.Play(G("1"));
        Assert.Equal((ConsoleMode.Dock, "Con mi hermano", false), (a.Detail.Mode, a.Detail.Note, sent[^1]!.ShowTime));
        Assert.Equal(("Nintendo Switch 2", null), (sent[^1]!.PlatformText, sent[^1]!.Detail));
        a.SetDetail(a.Detail with { Mode = ConsoleMode.Hidden });
        Assert.Equal(ConsoleMode.Auto, settings.Current.ConsoleMode); // Lo de este juego no se queda para los demás.
        a.Play(G("2"));
        Assert.Equal(new PlayDetail(), a.Detail);
        Assert.True(sent[^1]!.ShowTime);
        personal.Save("2", new OwnGame([], null, null, "Hola")); // A media partida también cuenta.
        Assert.Equal("Modo portátil, Hola", sent[^1]!.Detail);
        personal.Save("2", OwnGame.None);
        Assert.Equal("Modo portátil", sent[^1]!.Detail);
    }

    [Fact]
    public void El_codigo_de_amigo_solo_se_publica_si_se_pide()
    {
        using var t = new TempFolder();
        var (sent, db) = (new List<Presence?>(), new Database(t.File("a.db")));
        var personal = new PersonalStore(db);
        using var a = new ActivityController(new(t.File("a.json")), new(db), sent.Add, personal: personal);
        personal.Changed += a.OnPersonal;
        a.Play(G("1"));
        personal.Save(new FriendCard("SW-1234-5678-9012"));
        Assert.DoesNotContain("SW-", sent[^1]!.PlatformLine);
        personal.Save(new FriendCard("SW-1234-5678-9012", true));
        Assert.EndsWith("SW-1234-5678-9012", sent[^1]!.Detail);
        personal.Use(personal.Data.Profiles.Single(p => p.Id == PresenceProfile.Discreet));
        Assert.DoesNotContain("SW-", sent[^1]!.PlatformLine);
    }

    [Fact]
    public void Lo_de_la_version_anterior_se_conserva_una_sola_vez()
    {
        using var t = new TempFolder();
        File.WriteAllText(t.File("a.json"), """{ "FriendCode": "SW-1234-5678-9012", "PlatformText": "En mi consola", "ShowTime": false, "LinkButton": true }""");
        var settings = new SettingsStore(t.File("a.json"));
        var store = new PersonalStore(new Database(t.File("a.db")));
        store.Adopt(settings);
        Assert.Equal(new FriendCard("SW-1234-5678-9012", true), store.Data.Friend);
        Assert.Equal(("En mi consola", PresenceProfile.DefaultSecond, false, true), (store.Data.Active.First, store.Data.Active.Second, store.Data.Active.ShowTime, store.Data.Active.LinkButton));
        store.Remove(store.Data.Active);
        store.Save(new FriendCard());
        store.Adopt(new SettingsStore(t.File("a.json")));
        Assert.Equal((new FriendCard(), PresenceProfile.BuiltIn[0]), (store.Data.Friend, store.Data.Active));
    }

    [Fact]
    public void Se_guarda_se_borra_y_se_vuelve_a_leer()
    {
        using var t = new TempFolder();
        var db = new Database(t.File("a.db"));
        var s = new PersonalStore(db);
        var list = new GameList("l1", "Con  mi\nhermano", "amigos", "azul", 5);
        s.Save(list);
        s.Save("n:1", new OwnGame(["l1", "borrada"]));
        s.Save(new GameFilter("f1", "Pendientes buenos", 2, CardState.Pending, 4, "l1", true, 3));
        s.Save(new SavedLook("t1", "Noche", new(ThemeTone.Dark, "azul", 10, BackdropStyle.Plain, Corners.Round, Glass.Clear, Pace.Fast), 9));
        s.Save(new PresenceProfile("p1", "Mío", "luna", "{mode}", "{hours}"));
        var d = new PersonalStore(db).Data;
        Assert.Equal(list with { Name = "Con mi hermano" }, Assert.Single(d.Lists));
        Assert.Equal("l1", Assert.Single(d.ListsOf("n:1")).Id);
        Assert.Equal(new GameFilter("f1", "Pendientes buenos", 2, CardState.Pending, 4, "l1", true, 3), Assert.Single(d.Filters));
        Assert.Equal((Corners.Round, 9), (Assert.Single(d.Looks).Look.Corners, d.Looks[0].Order));
        Assert.Equal(("{modo}", "{horas}"), (d.Profiles[3].First, d.Profiles[3].Second));
        var revision = s.Revision;
        s.Save(list); // Sin cambios no hay nada que avisar.
        Assert.Equal(revision, s.Revision);
        s.Remove(list);
        Assert.Empty(new PersonalStore(db).Data.ListsOf("n:1"));
    }

    [Fact]
    public void Entre_dos_equipos_gana_el_ultimo_cambio_y_lo_borrado_se_queda_borrado()
    {
        using var t = new TempFolder();
        var (a, b) = (new PersonalStore(new Database(t.File("a.db"))), new PersonalStore(new Database(t.File("b.db"))));
        a.Save(new GameList("l1", "Uno", "mando", "azul"));
        Assert.Equal(1, b.Merge(a.All()));
        Assert.Equal(0, b.Merge(a.All()));
        b.Save(b.Data.Lists[0] with { Name = "Dos" });
        a.Merge(b.All());
        Assert.Equal("Dos", a.Data.Lists[0].Name);
        a.Remove(a.Data.Lists[0]);
        b.Merge(a.All());
        a.Merge(b.All());
        Assert.Empty(a.Data.Lists.Concat(b.Data.Lists));
        // Lo que no se entiende no entra, y no estropea lo demás.
        Assert.Equal(1, b.Merge([new("raro", "x", "{}", 5), new("list", "", "{}", 5), new("list", "x", "no", 5), new("list", "x", new string('a', 5000), 5), new("list", "l2", """{"n":"Tres","z":1}""", 5)]));
        Assert.Equal((Glyph.Fallback, "Tres"), (b.Data.Lists[0].Icon, b.Data.Lists[0].Name));
        b.Merge([new("filter", "f", """{"n":["a"]}""", 5)]);
        Assert.Empty(b.Data.Filters);
    }

    [Fact]
    public void Los_filtros_combinan_condiciones()
    {
        var cards = new[] { ("a", CardState.Pending, 4), ("b", CardState.Pending, 2), ("c", CardState.Finished, 5) }.ToDictionary(x => x.Item1, x => new GameCard(x.Item1, "x", GamePlatform.Switch2, null, x.Item2, x.Item3, "", 1));
        var own = new Dictionary<string, OwnGame> { ["a"] = new(["l"]), ["c"] = new(["l"]) };
        var games = new[] { G("a"), G("b", GamePlatform.Switch), G("c", favorite: true), G("d") };
        string Of(GameFilter f) => string.Concat(games.Where(f.Matches(cards, own)).Select(g => g.Id));
        Assert.Equal("abcd", Of(new()));
        Assert.Equal("a", Of(new(Platform: 2, State: CardState.Pending)));
        Assert.Equal("ac", Of(new(Stars: 4)));
        Assert.Equal("c", Of(new(List: "l", Favorites: true)));
        Assert.Equal("d", Of(new(State: CardState.None)));
        Assert.Equal("", Of(new(State: CardState.None, Stars: 1)));
    }

    [Fact]
    public void Un_tema_viaja_en_una_palabra()
    {
        var look = new Look(ThemeTone.Light, Swatch.Custom, 300, BackdropStyle.Cover, Corners.Straight, Glass.Soft, Pace.Calm);
        var code = look.Share("Mi tema ñ");
        Assert.Matches("^LP1\\.[A-Za-z0-9_-]+$", code);
        Assert.Equal((look, "Mi tema ñ"), Look.FromShared($"Mira: {code}\nChulo"));
        Assert.All(["", null, "LP1.", "LP1.abcdefghijk", "LP1." + new string('A', 3000), "hola"], x => Assert.Null(Look.FromShared(x)));
        // De una versión más nueva: lo desconocido queda como de serie.
        Assert.Equal((ThemeTone.Dark, "rojo", 359, Corners.Soft), Look.Parse("""{"n":"x","t":"neon","c":"nada","h":99999,"e":7,"zz":[1]}""") is { } p ? (p.Look.Tone, p.Look.Color, p.Look.Hue, p.Look.Corners) : default);
    }

    [Fact]
    public void Inicio_conserva_el_orden_y_admite_bloques_nuevos()
    {
        Assert.Equal(HomeLayout.Default.Select(d => (d, true)), HomeLayout.Of(null, []));
        var blocks = HomeLayout.Of(["nuevos", "-semana", "lista:a", "lista:borrada", "x", "nuevos", ""], ["a", "b"]);
        Assert.Equal(("nuevos", true), blocks[0]);
        Assert.Contains(("semana", false), blocks);
        Assert.Contains(("lista:a", true), blocks);
        Assert.Contains(("lista:b", false), blocks);
        Assert.Equal(HomeLayout.Default.Count + 2, blocks.Count);
        Assert.Equal(blocks, HomeLayout.Of(HomeLayout.Save(blocks), ["a", "b"]));
    }

    [Fact]
    public void La_copia_lleva_lo_personalizado()
    {
        using var t = new TempFolder();
        var (db, settings) = (new Database(t.File("a.db")), new SettingsStore(t.File("a.json")));
        new PersonalStore(db).Save(new GameList("l1", "Uno", "mando", "azul"));
        settings.Update(s => (s.HomeBlocks, s.Corners) = (["-semana"], Corners.Round));
        Backup.Export(db, settings.Current, t.File("copia"));
        var (db2, settings2) = (new Database(t.File("b.db")), new SettingsStore(t.File("b.json")));
        var there = new PersonalStore(db2);
        Backup.Import(Backup.Open(t.File("copia")), db2, settings2);
        there.Reload();
        Assert.Equal("Uno", there.Data.Lists[0].Name);
        Assert.Equal((Corners.Round, "-semana"), (settings2.Current.Corners, settings2.Current.HomeBlocks[0]));
    }
}
