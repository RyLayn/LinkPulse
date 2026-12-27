using System.Net;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Tests;

public class LibraryAndSessionTests
{
    private static readonly CatalogEntry Mk = new("1", "Mario Kart World", 2, "https://www.nintendo.com/mk.jpg", "https://www.nintendo.com/mk2.jpg", "Nintendo", "2025-06-05", null);
    private static readonly CatalogEntry Pk = new("2", "Pokémon™ Escarlata", 1, "https://www.nintendo.com/pk.jpg", null, "Nintendo", "2022-11-18", null);

    [Fact]
    public void El_catalogo_inicial_carga_y_busca()
    {
        using var t = new TempFolder();
        var lib = new GameLibrary(new Database(t.File("a.db")));
        lib.Load(Path.Combine(AppContext.BaseDirectory, "data", "catalog.json.gz"));
        Assert.True(lib.Count > 20000);
        var first = lib.Query("mario kart world", LibraryFilter.All, LibrarySort.TitleAscending)[0];
        Assert.Equal("Mario Kart World", first.Title);
        Assert.Equal(GamePlatform.Switch2, first.Platform);
        Assert.StartsWith("https://www.nintendo.com/", first.CoverUrl);
        Assert.All(lib.Query("", LibraryFilter.All, LibrarySort.TitleAscending).Where(g => g.CoverUrl is not null), g => Assert.True(CoverCache.ValidateUrl(g.CoverUrl).Ok, g.CoverUrl));
    }

    [Fact]
    public void Las_descripciones_en_otro_idioma_se_vuelven_a_pedir()
    {
        using var t = new TempFolder();
        var db = new Database(t.File("a.db"));
        var lib = new GameLibrary(db);
        lib.Import([Mk, Pk], "2026-01-01");
        lib.SaveDescription(lib.Find("n:1")!, "En español");
        lib.Edit(lib.Find("n:2")!, "Pokémon", GamePlatform.Switch, null, "La mía");
        lib.Load();
        Assert.Equal("En español", lib.Find("n:1")!.Description);
        using (var c = db.Open()) Database.Execute(c, "INSERT INTO meta VALUES('description_language','en')"); // Lo guardado es de cuando la app estaba en inglés.
        lib.Load();
        Assert.Null(lib.Find("n:1")!.Description);
        Assert.Equal("La mía", lib.Find("n:2")!.Description);
        lib.SaveDescription(lib.Find("n:1")!, "Otra vez");
        lib.Load();
        Assert.Equal("Otra vez", lib.Find("n:1")!.Description);
    }

    [Fact]
    public void Actualizar_el_catalogo_conserva_ediciones_y_favoritos()
    {
        using var t = new TempFolder();
        var db = new Database(t.File("a.db"));
        var lib = new GameLibrary(db);
        lib.Import([Mk, Pk], "2026-01-01");
        Assert.Single(lib.Query("pokemon escarlata", LibraryFilter.All, LibrarySort.TitleAscending));
        var mk = lib.Find("n:1")!;
        lib.SetFavorite(mk, true);
        lib.Edit(mk, "MK World", GamePlatform.Switch2, "https://ejemplo.com/x.png", null);
        var own = lib.AddCustom("Mi juego", GamePlatform.Switch, null, null);
        lib.Import([Mk with { Publisher = "Otro" }], "2026-02-01");
        mk = lib.Find("n:1")!;
        Assert.Equal(("MK World", "https://ejemplo.com/x.png", true, true, "Otro"), (mk.Title, mk.CoverUrl, mk.IsFavorite, mk.IsEdited, mk.Publisher));
        lib.SaveDescription(mk, "Original");
        lib.Edit(mk, "MK World", GamePlatform.Switch2, null, "");
        Assert.Equal("", lib.Find("n:1")!.Description); // Quitada a propósito: no vuelve sola.
        lib.RestoreOriginal(mk);
        Assert.Equal("Original", lib.Find("n:1")!.Description);
        Assert.Equal("Mario Kart World", lib.Find("n:1")!.Title);
        lib.Edit(lib.Find("n:1")!, "Mario Kart World", GamePlatform.Switch2, "", null);
        Assert.Equal((null, null, true), (lib.Find("n:1")!.CoverUrl, lib.Find("n:1")!.AltCoverUrl, lib.Find("n:1")!.IsEdited)); // Portada quitada a propósito.
        lib.RestoreOriginal(lib.Find("n:1")!);
        Assert.NotNull(lib.Find("n:1")!.CoverUrl);
        lib.DeleteCustom(lib.Find(own.Id)!);
        Assert.Null(lib.Find(own.Id));
        Assert.Throws<InvalidOperationException>(() => lib.DeleteCustom(lib.Find("n:1")!));
    }

    [Fact]
    public void La_busqueda_rapida_da_las_mismas_claves_que_la_completa()
    {
        using var t = new TempFolder();
        var lib = new GameLibrary(new Database(t.File("a.db")));
        lib.Load(Path.Combine(AppContext.BaseDirectory, "data", "catalog.json.gz"));
        Assert.All(lib.Query("", LibraryFilter.All, LibrarySort.TitleAscending), g => Assert.Equal(TextKey.NormalizeAny(g.Title), g.SearchKey));
        foreach (var x in new[] { "", " ", "'", "--A--b", "ZELDA: Breath_of [1]", "a'b", "É ñ ™" }) Assert.Equal(TextKey.NormalizeAny(x), TextKey.Normalize(x));
    }

    [Fact]
    public void Cambiar_un_juego_deja_la_biblioteca_igual_que_leerla_entera()
    {
        using var t = new TempFolder();
        var db = new Database(t.File("a.db"));
        var lib = new GameLibrary(db);
        lib.Import([Mk, Pk, Mk with { Id = "3", Title = "Animal Crossing" }, Mk with { Id = "4" }], "2026-01-01");
        void Same()
        {
            var full = new GameLibrary(db);
            full.Load();
            Assert.Equal(full.Query("", LibraryFilter.All, LibrarySort.TitleAscending).Select(g => (g.Id, g.Title, g.SearchKey, g.IsEdited, g.IsCustom)),
                lib.Query("", LibraryFilter.All, LibrarySort.TitleAscending).Select(g => (g.Id, g.Title, g.SearchKey, g.IsEdited, g.IsCustom)));
        }
        var own = lib.AddCustom("Zelda mío", GamePlatform.Switch, null, null); Same();
        lib.AddCustom("Aaa", GamePlatform.Switch, null, null); Same();
        lib.Edit(lib.Find("n:1")!, "Zzz", GamePlatform.Switch, null, "texto"); Same();
        lib.RestoreOriginal(lib.Find("n:1")!); Same();
        lib.DeleteCustom(own); Same();
    }

    [Fact]
    public async Task Las_portadas_a_la_vista_se_descargan_antes_que_las_que_ya_pasaron()
    {
        using var t = new TempFolder();
        var gate = new TaskCompletionSource();
        var order = new List<string>();
        using var http = new HttpClient(new SlowHandler(async r => { lock (order) order.Add(r.RequestUri!.Segments[^1]); await gate.Task; return new(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, .. new byte[20]]) }; }));
        var covers = new CoverCache(http, t.File(""));
        var all = Enumerable.Range(0, 20).Select(i => covers.GetAsync($"https://ejemplo.com/{i}")).ToArray();
        gate.SetResult();
        Assert.All(await Task.WhenAll(all), Assert.NotNull);
        Assert.Equal(20, order.Count);
        Assert.Equal("19", order[8]); // Las 8 primeras ya estaban en marcha.
    }

    private sealed class SlowHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => answer(r);
    }

    private sealed class Rig : IDisposable
    {
        public readonly TempFolder Folder = new();
        public readonly FakeTime Time = new();
        public readonly SettingsStore Settings;
        public readonly HistoryRepository History;
        public readonly GameLibrary Library;
        public readonly List<Presence?> Published = [];
        public readonly ActivityController Activity;
        public Rig()
        {
            var db = new Database(Folder.File("a.db"));
            Settings = new(Folder.File("c.json"));
            History = new(db);
            Library = new(db);
            Library.Import([Mk, Pk], "2026-01-01");
            Activity = new(Settings, History, Published.Add, null, Time);
        }
        public void Dispose() { Activity.Dispose(); Folder.Dispose(); }
    }

    [Fact]
    public void Cambiar_de_juego_guarda_la_sesion_y_reinicia_el_cronometro()
    {
        using var r = new Rig();
        r.Activity.Play(r.Library.Find("n:1")!);
        r.Time.Advance(TimeSpan.FromHours(30));
        r.Activity.Play(r.Library.Find("n:2")!);
        Assert.Equal(TimeSpan.Zero, r.Activity.Elapsed);
        r.Time.Advance(TimeSpan.FromMinutes(5));
        r.Activity.Stop();
        var s = r.History.Sessions();
        Assert.Equal(["Pokémon™ Escarlata", "Mario Kart World"], s.Select(x => x.Title));
        Assert.Equal([TimeSpan.FromMinutes(5), TimeSpan.FromHours(30)], s.Select(x => x.Duration));
        Assert.Equal("30:00:00", PlayClock.Format(s[1].Duration));
        Assert.Equal(["Mario Kart World", "Pokémon™ Escarlata", null], r.Published.Select(p => p?.GameTitle));
        Assert.Equal(2, r.History.Summary().Games);
        Assert.Equal("Mario Kart World", r.History.TopGames()[0].Title);
        Assert.Equal("Pokémon™ Escarlata", r.Library.Query("", LibraryFilter.Recent, LibrarySort.TitleAscending)[0].Title);
        r.Activity.Resume(); // Volver a publicar.
        Assert.Equal(ActivityStatus.Playing, r.Activity.Status);
        Assert.Equal("Pokémon™ Escarlata", r.Published[^1]!.GameTitle);
    }

    [Fact]
    public void La_pausa_no_cuenta_y_Discord_ve_el_mismo_tiempo()
    {
        using var r = new Rig();
        r.Activity.Play(r.Library.Find("n:1")!);
        r.Time.Advance(TimeSpan.FromMinutes(10));
        r.Activity.Pause();
        Assert.Null(r.Published[^1]);
        r.Time.Advance(TimeSpan.FromHours(1));
        r.Activity.Resume();
        Assert.Equal(TimeSpan.FromMinutes(10), r.Time.GetUtcNow() - r.Published[^1]!.Start);
        r.Time.Advance(TimeSpan.FromMinutes(1));
        r.Activity.Stop();
        Assert.Equal(TimeSpan.FromMinutes(11), r.History.Sessions()[0].Duration);
    }

    [Fact]
    public void Al_pasar_la_partida_del_movil_sigue_el_cronometro_sin_contarla_dos_veces()
    {
        using var r = new Rig();
        r.Activity.Play(r.Library.Find("n:1")!, handheld: true, carried: TimeSpan.FromHours(2));
        r.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(TimeSpan.FromMinutes(125), r.Activity.Elapsed);
        Assert.Equal(TimeSpan.FromHours(2), r.Published[^1]!.Start is { } s ? r.Time.GetUtcNow() - s - TimeSpan.FromMinutes(5) : default);
        r.Activity.Pause();
        r.Activity.Resume();
        r.Activity.Stop();
        Assert.Equal(TimeSpan.FromMinutes(5), r.History.Sessions()[0].Duration);
        r.Activity.Play(r.Library.Find("n:1")!);
        Assert.Equal(TimeSpan.Zero, r.Activity.Elapsed);
    }

    [Fact]
    public void La_suspension_del_PC_no_suma_tiempo()
    {
        using var r = new Rig();
        r.Activity.Play(r.Library.Find("n:1")!);
        r.Time.Advance(TimeSpan.FromMinutes(20));
        r.Activity.OnSystemSleep();
        r.Time.Advance(TimeSpan.FromHours(8));
        r.Activity.OnSystemWake();
        Assert.Equal((ActivityStatus.Playing, TimeSpan.FromMinutes(20)), (r.Activity.Status, r.Activity.Elapsed));
        r.Activity.Pause();
        r.Activity.OnSystemSleep();
        r.Activity.OnSystemWake();
        Assert.Equal(ActivityStatus.Paused, r.Activity.Status); // Una pausa manual se respeta.
    }

    [Fact]
    public void La_senal_detiene_y_recupera_pero_no_cambia_el_juego()
    {
        using var r = new Rig();
        r.Activity.Play(r.Library.Find("n:1")!);
        r.Activity.OnSignal(SignalTransition.DeviceRemoved);
        Assert.Equal(ActivityStatus.Playing, r.Activity.Status); // Quitar el USB no apaga la consola.
        r.Activity.OnSignal(SignalTransition.Lost);
        Assert.Equal(ActivityStatus.Stopped, r.Activity.Status);
        Assert.Single(r.History.Sessions());
        r.Activity.OnSignal(SignalTransition.Restored);
        Assert.Equal((ActivityStatus.Playing, "Mario Kart World"), (r.Activity.Status, r.Activity.Game!.Title));
        r.Activity.Stop();
        r.Activity.OnSignal(SignalTransition.Restored);
        Assert.Equal(ActivityStatus.Stopped, r.Activity.Status); // Parada manual: no se reactiva sola.
    }

    [Fact]
    public void Una_partida_olvidada_se_detiene_sola()
    {
        using var r = new Rig();
        var stopped = new List<(string, TimeSpan)>();
        r.Activity.AutoStopped += (g, t) => stopped.Add((g.Title, t));
        r.Settings.Update(s => s.AutoStopHours = 4);
        r.Activity.Play(r.Library.Find("n:1")!);
        r.Time.Advance(TimeSpan.FromHours(3));
        r.Activity.Minute();
        r.Activity.Pause();
        r.Activity.Resume(); // El usuario sigue ahí: la cuenta vuelve a empezar.
        r.Time.Advance(TimeSpan.FromHours(3));
        r.Activity.Minute();
        r.Activity.OnSystemSleep();
        r.Activity.OnSystemWake(); // Despertar el PC no cuenta como tocar la partida.
        Assert.Equal(ActivityStatus.Playing, r.Activity.Status);
        r.Time.Advance(TimeSpan.FromHours(1));
        r.Activity.Minute();
        Assert.Equal((ActivityStatus.Stopped, null), (r.Activity.Status, r.Published[^1]));
        Assert.Equal(("Mario Kart World", TimeSpan.FromHours(7)), Assert.Single(stopped));
        Assert.Equal(TimeSpan.FromHours(7), r.History.Sessions()[0].Duration);
        r.Settings.Update(s => s.AutoStopHours = 0);
        r.Activity.Resume();
        r.Time.Advance(TimeSpan.FromHours(90));
        r.Activity.Minute();
        Assert.Equal(ActivityStatus.Playing, r.Activity.Status);
    }

    [Fact]
    public void El_resumen_reparte_el_tiempo_por_dias()
    {
        using var r = new Rig();
        void Add(string id, int daysAgo, int minutes)
        {
            var start = new DateTimeOffset(DateTime.Today.AddDays(-daysAgo).AddMinutes(1));
            r.History.Save(r.History.Begin(r.Library.Find(id)!, start), start.AddMinutes(minutes), TimeSpan.FromMinutes(minutes), closed: true);
        }
        Add("n:1", 0, 30); Add("n:1", 0, 15); Add("n:2", 6, 60); Add("n:1", 7, 500);
        Add("n:2", 4, 47 * 60); // Pasa por dos medianoches.
        Assert.Equal([1439, 1381], r.History.Days().Skip(2).Take(2).Select(d => (int)d.TotalMinutes));
        r.History.Delete(r.History.Sessions().Single(s => s.Duration.TotalHours > 40).Id);
        var days = r.History.Days();
        Assert.Equal([60, 0, 0, 0, 0, 0, 45], days.Select(d => (int)d.TotalMinutes));
        Assert.Equal(days.Aggregate((a, b) => a + b), r.History.Summary().LastSevenDays);
        Assert.Equal((3, TimeSpan.FromMinutes(545)), r.History.TotalFor("n:1"));
        Assert.Equal((0, TimeSpan.Zero), r.History.TotalFor("n:9"));
        var told = 0;
        r.History.Changed += () => told++;
        r.History.Delete(r.History.Sessions()[0].Id);
        Assert.Equal((1, 3), (told, r.History.Sessions().Count));
    }

    [Theory]
    [InlineData(30, "30 s", "30 s")]
    [InlineData(2700, "45 min", "45 min")]
    [InlineData(3590, "59 min", "1 h")]
    [InlineData(5400, "1 h 30 min", "1,5 h")]
    [InlineData(7200, "2 h", "2 h")]
    [InlineData(93600, "26 h", "26 h")]
    public void El_tiempo_se_lee_de_un_vistazo(int seconds, string words, string brief) =>
        Assert.Equal((words, brief), (PlayClock.Words(TimeSpan.FromSeconds(seconds)), PlayClock.Short(TimeSpan.FromSeconds(seconds))));

    [Theory]
    [InlineData("v1.8.1", true)]
    [InlineData("1.10.0", true)]
    [InlineData("v1.8.0", false)]
    [InlineData("v1.6.1", false)]
    [InlineData("beta", false)]
    [InlineData(null, false)]
    public void Reconoce_una_version_nueva(string? tag, bool newer) => Assert.Equal(newer, UpdateCheck.IsNewer(tag, new Version(1, 8, 0, 0)));

    [Fact]
    public async Task La_version_se_lee_de_GitHub_y_se_rechaza_lo_que_no_lo_es()
    {
        static HttpClient Web(string body) => new(new Handler(_ => new(HttpStatusCode.OK) { Content = new StringContent(body) }));
        Assert.Equal("2.0.1", await UpdateCheck.LatestAsync(Web("""{"tag_name":"v2.0.1"}""")));
        await Assert.ThrowsAsync<FormatException>(() => UpdateCheck.LatestAsync(Web("""{"tag_name":"https://malo.com"}""")));
    }

    [Fact]
    public void Un_cierre_inesperado_conserva_la_sesion()
    {
        using var r = new Rig();
        var id = r.History.Begin(r.Library.Find("n:1")!, r.Time.GetUtcNow());
        r.History.Save(id, r.Time.GetUtcNow().AddMinutes(42), TimeSpan.FromMinutes(42), closed: false);
        Assert.Empty(r.History.Sessions());
        Assert.Equal(1, r.History.RecoverUnclosed());
        Assert.Equal(TimeSpan.FromMinutes(42), r.History.Sessions()[0].Duration);
    }

    [Theory]
    [InlineData("http://ejemplo.com/a.png", false)]
    [InlineData("https://192.168.1.5/a.png", false)]
    [InlineData("https://localhost/a.png", false)]
    [InlineData("C:\\foto.png", false)]
    [InlineData("https://ejemplo.com/a.png", true)]
    public void Valida_las_URL_de_portada(string url, bool ok) => Assert.Equal(ok, CoverCache.ValidateUrl(url).Ok);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> f) : HttpMessageHandler
    {
        public int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(30, ct);
            return f(r);
        }
    }

    [Fact]
    public async Task Las_portadas_se_descargan_una_vez_y_se_rechaza_lo_que_no_es_imagen()
    {
        using var t = new TempFolder();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        var h = new Handler(r => r.RequestUri!.AbsolutePath switch
        {
            "/ok.png" => new(HttpStatusCode.OK) { Content = new ByteArrayContent(png) },
            "/html.png" => new(HttpStatusCode.OK) { Content = new StringContent("<html>no es una imagen</html>") },
            _ => new(HttpStatusCode.NotFound)
        });
        var cache = new CoverCache(new HttpClient(h), t.Path);
        var files = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => cache.GetAsync("https://e.com/ok.png")));
        Assert.All(files, f => Assert.True(File.Exists(f)));
        await cache.GetAsync("https://e.com/ok.png");
        Assert.Equal(1, h.Calls);
        Assert.Null(await cache.GetAsync("https://e.com/html.png"));
        Assert.Null(await cache.GetAsync("https://e.com/404.png"));
        await cache.GetAsync("https://e.com/404.png");
        Assert.Equal(3, h.Calls);
        Assert.False(await cache.IsAvailableAsync("https://e.com/404.png"));
        // Lo ya guardado se encuentra sin tocar la red, también cuando solo está la portada alternativa.
        Assert.Equal(files[0], cache.Local("https://e.com/ok.png"));
        Assert.Null(cache.Local("https://e.com/404.png"));
        Assert.Null(cache.Local(null));
        Assert.Equal(4, h.Calls);
        cache.Clear();
        Assert.Equal(0, cache.SizeBytes());
    }

    [Fact]
    public async Task Una_portada_danada_por_un_apagon_se_descarga_otra_vez()
    {
        using var t = new TempFolder();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5, 6, 7, 8, 9];
        var h = new Handler(_ => new(HttpStatusCode.OK) { Content = new ByteArrayContent(png) });
        var cache = new CoverCache(new HttpClient(h), t.Path);
        var (a, b) = ((await cache.GetAsync("https://e.com/a.png"))!, (await cache.GetAsync("https://e.com/b.png"))!);
        Assert.False(cache.DropIfDamaged(a));
        File.WriteAllBytes(a, []);
        File.WriteAllBytes(b, new byte[5000]);
        Assert.Equal([("https://e.com/a.png", null)], cache.Missing([("https://e.com/a.png", null), ("https://e.com/b.png", null)])); // Vacía: falta.
        Assert.True(cache.DropIfDamaged(a));
        Assert.True(cache.DropIfDamaged(b)); // A ceros: se nota al abrirla.
        Assert.Equal(png, File.ReadAllBytes((await cache.GetAsync("https://e.com/b.png"))!));
        Assert.Equal(3, h.Calls);
    }

    [Fact]
    public void La_configuracion_espera_a_que_otro_programa_suelte_el_archivo()
    {
        using var t = new TempFolder();
        new SettingsStore(t.File("c.json")).Update(s => s.CustomHue = 77);
        using var busy = new FileStream(t.File("c.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        _ = Task.Delay(400).ContinueWith(_ => busy.Dispose(), TaskScheduler.Default);
        Assert.Equal(77, new SettingsStore(t.File("c.json")).Current.CustomHue);
        Assert.False(File.Exists(t.File("c.json.tmp")));
    }

    [Fact]
    public void Una_configuracion_danada_no_impide_arrancar()
    {
        using var t = new TempFolder();
        File.WriteAllText(t.File("c.json"), "{ roto");
        Assert.Equal(new AppSettings().DiscordApplicationId, new SettingsStore(t.File("c.json")).Current.DiscordApplicationId);
        Assert.True(File.Exists(t.File("c.json.danado")));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"DiscordApplicationId\":null}")]
    [InlineData("{\"DiscordApplicationId\":\"INCLUIDO\"}")] // Así lo guardaban las versiones anteriores.
    public void Discord_funciona_sin_configurar_nada(string json)
    {
        using var t = new TempFolder();
        File.WriteAllText(t.File("c.json"), json.Replace("INCLUIDO", AppSettings.LinkPulseApplicationId));
        var s = new SettingsStore(t.File("c.json")).Current;
        Assert.Equal(("", AppSettings.LinkPulseApplicationId), (s.DiscordApplicationId, s.ActiveApplicationId));
    }

    [Fact]
    public void Corregir_la_hora_de_Windows_no_cambia_el_tiempo_jugado()
    {
        var time = new FakeTime();
        var clock = new PlayClock(time);
        clock.Restart();
        time.Advance(TimeSpan.FromMinutes(10));
        time.Correct(TimeSpan.FromHours(2));
        Assert.Equal(TimeSpan.FromMinutes(10), clock.Elapsed);
        time.Correct(TimeSpan.FromHours(-5));
        time.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(TimeSpan.FromMinutes(11), clock.Elapsed);
        Assert.Equal(time.GetUtcNow() - TimeSpan.FromMinutes(11), clock.VirtualStart);
    }
}
