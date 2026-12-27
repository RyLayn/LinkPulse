using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Tests;

public class HistorySyncTests
{
    private static readonly Game Mario = new() { Id = "n:1", Title = "Mario", Platform = GamePlatform.Switch2 };
    private static void Play(HistoryRepository h, DateTimeOffset start, int minutes) => h.Save(h.Begin(Mario, start), start.AddMinutes(minutes), TimeSpan.FromMinutes(minutes), closed: true);

    [Fact]
    public void Una_base_anterior_recibe_identificadores_y_conserva_las_partidas()
    {
        using var folder = new TempFolder();
        var file = folder.File("a.db");
        var db = new Database(file);
        // Así estaba la versión 3: sin nada de lo que añade la 4.
        using (var c = db.Open())
            Database.Execute(c, """
                DROP TRIGGER session_new; DROP TRIGGER session_closed; DROP TRIGGER session_gone; DROP TABLE cards; DROP TABLE deleted; DROP TABLE sync; DROP INDEX ix_sessions_rev;
                ALTER TABLE sessions DROP COLUMN rev;
                INSERT INTO sessions(game_id,title,platform,started_utc,ended_utc,seconds,closed) VALUES('n:1','Mario',2,1000,1060,60,1),('n:1','Mario',2,1000,1030,30,1),('n:2','Zelda',2,5000,5060,60,1);
                INSERT INTO sessions(game_id,title,platform,started_utc,ended_utc,seconds,closed,uid) VALUES('n:1','Mario',2,9000,9060,60,1,'delmovil');
                PRAGMA user_version=3;
                """);
        var h = new HistoryRepository(new Database(file));
        var all = h.ChangesSince(0);
        Assert.Equal((4, 210), (all.Sessions.Count, (int)all.Sessions.Sum(s => s.Duration.TotalSeconds)));
        Assert.Equal(4, all.Sessions.Select(s => s.Uid).Distinct().Count());
        Assert.Contains("pc-n:2-5000", all.Sessions.Select(s => s.Uid)); // El mismo en dos equipos con la misma copia.
        Assert.Contains("delmovil", all.Sessions.Select(s => s.Uid));
        Assert.Empty(h.ChangesSince(all.Revision).Sessions);
    }

    [Fact]
    public void Borrar_todo_llega_al_movil_y_respeta_la_partida_en_marcha_y_las_fichas()
    {
        using var folder = new TempFolder();
        var h = new HistoryRepository(new Database(folder.File("a.db")));
        for (var i = 0; i < 450; i++) Play(h, DateTimeOffset.UtcNow.AddHours(-2 * i - 2), 5);
        h.SaveCard(new("n:1", "Mario", GamePlatform.Switch2, null, CardState.Playing, 5, ""));
        var live = h.Begin(Mario, DateTimeOffset.UtcNow);
        var old = h.Sessions(limit: 1)[0];
        var seen = h.Revision;

        Assert.Equal(450, h.DeleteAll());
        Assert.Equal((0, TimeSpan.Zero), (h.Summary().Sessions, h.Summary().Total));
        Assert.NotNull(h.Card("n:1"));
        var gone = new List<string>();
        for (HistoryChanges part; ; seen = part.Revision) { part = h.ChangesSince(seen); gone.AddRange(part.Deleted); if (!part.More) break; }
        Assert.Equal(450, gone.Distinct().Count());

        // Un móvil que aún la tenía por enviar no la trae de vuelta.
        Assert.Equal(0, h.Merge([], [new(old.Uid!, Mario, old.Started, old.Ended, old.Duration)], []));
        h.Save(live, DateTimeOffset.UtcNow.AddMinutes(9), TimeSpan.FromMinutes(9), closed: true);
        Assert.Equal(1, h.Summary().Sessions);
        Assert.Equal(1, h.DeleteAll());
        Assert.Equal(0, h.DeleteAll());
    }

    [Fact]
    public void Los_dias_de_un_juego_suman_lo_mismo_que_su_total()
    {
        SessionRecord S(DateTime start, int minutes, int played) => new(1, "n:1", "Mario", GamePlatform.Switch2, null, new(start), new(start.AddMinutes(minutes)), TimeSpan.FromMinutes(played));
        var day = new DateTime(2026, 3, 10);
        // Dos el mismo día, una con pausa que cruza la medianoche y otra sin duración.
        SessionRecord[] all = [S(day.AddHours(23), 120, 61), S(day.AddHours(10), 30, 30), S(day.AddDays(-3).AddHours(8), 0, 0), S(day.AddDays(-9).AddHours(20), 60 * 50, 60 * 50)];
        var days = PlayDay.Of(all);
        Assert.Equal(all.Sum(s => s.Duration.TotalSeconds), days.Sum(d => d.Total.TotalSeconds));
        Assert.Equal([day.AddDays(1), day, day.AddDays(-3), day.AddDays(-7), day.AddDays(-8), day.AddDays(-9)], days.Select(d => d.Day));
        Assert.Equal((2, day.AddHours(10), day.AddDays(1)), (days[1].Sessions, days[1].From, days[1].To));
        Assert.Equal(TimeSpan.FromSeconds(30 * 60 + 61 * 30), days[1].Total);
        Assert.Equal((day.AddDays(1), day.AddDays(1).AddHours(1)), (days[0].From, days[0].To));
        Assert.Equal((1, TimeSpan.Zero), (days[2].Sessions, days[2].Total));
        Assert.Equal(TimeSpan.FromHours(24), days[4].Total);
        // Acaba justo a medianoche: no cuenta para el día siguiente.
        Assert.Single(PlayDay.Of([S(day.AddHours(22), 120, 120)]));
        Assert.Empty(PlayDay.Of([]));
    }

    [Fact]
    public void Los_cambios_se_reparten_por_partes_sin_perder_ni_repetir()
    {
        using var folder = new TempFolder();
        var h = new HistoryRepository(new Database(folder.File("a.db")));
        for (var i = 0; i < 25; i++) Play(h, DateTimeOffset.UtcNow.AddHours(-30 + i), 10);
        h.Delete(h.Sessions()[0].Id);
        h.SaveCard(new("n:1", "Mario", GamePlatform.Switch2, null, CardState.Finished, 5, ""));
        var (rev, seen, gone, cards, turns) = (0L, new List<string?>(), 0, 0, 0);
        HistoryChanges part;
        do
        {
            part = h.ChangesSince(rev, 7);
            rev = part.Revision;
            seen.AddRange(part.Sessions.Select(s => s.Uid));
            (gone, cards, turns) = (gone + part.Deleted.Count, cards + part.Cards.Count, turns + 1);
        } while (part.More && turns < 20);
        Assert.Equal((24, 24, 1, 1, h.Revision), (seen.Count, seen.Distinct().Count(), gone, cards, rev));
    }

    [Fact]
    public void La_ficha_se_guarda_se_vacia_y_viaja_en_la_copia()
    {
        using var folder = new TempFolder();
        var db = new Database(folder.File("a.db"));
        var h = new HistoryRepository(db);
        h.SaveCard(new("n:1", "Mario", GamePlatform.Switch2, null, CardState.None, 0, "")); // Vacía y nueva: no hay nada que guardar.
        Assert.Null(h.Card("n:1"));
        h.SaveCard(new("n:1", "Mario", GamePlatform.Switch2, null, CardState.Dropped, 2, "difícil"));
        var settings = new SettingsStore(folder.File("c.json"));
        Backup.Export(db, settings.Current, folder.File("copia.json"));
        var other = new Database(folder.File("b.db"));
        Backup.Import(Backup.Open(folder.File("copia.json")), other, new SettingsStore(folder.File("d.json")));
        Assert.Equal((CardState.Dropped, 2, "difícil"), new HistoryRepository(other).Card("n:1") is { } k ? (k.State, k.Rating, k.Note) : default);
        var rev = h.Revision;
        h.SaveCard(h.Card("n:1")!); // Sin cambios no se envía nada.
        Assert.Equal(rev, h.Revision);
        h.SaveCard(h.Card("n:1")! with { State = CardState.None, Rating = 0, Note = "" });
        Assert.Empty(h.Cards());
        Assert.True(Assert.Single(h.ChangesSince(rev).Cards).IsEmpty); // El otro equipo también debe vaciarla.
    }

    [Fact]
    public void La_racha_y_los_datos_de_un_juego()
    {
        using var folder = new TempFolder();
        var h = new HistoryRepository(new Database(folder.File("a.db")));
        Assert.Equal((0, 0), (h.Streak(), h.StatsFor("n:1").Sessions));
        var noon = new DateTimeOffset(DateTime.Today.AddHours(12));
        foreach (var ago in new[] { 1, 2, 3, 5 }) Play(h, noon.AddDays(-ago), 30);
        Assert.Equal(3, h.Streak()); // Hoy aún no se ha jugado: la racha sigue viva.
        var s = h.StatsFor("n:1");
        Assert.Equal((4, 120.0, noon.AddDays(-5), noon.AddDays(-1)), (s.Sessions, s.Total.TotalMinutes, s.First!.Value.ToLocalTime(), s.Last!.Value.ToLocalTime()));
        Assert.Equal(2, h.SessionsOf("n:1", 2).Count);
    }

    [Fact]
    public void Una_copia_antigua_no_repite_lo_que_ya_tiene_el_movil()
    {
        using var folder = new TempFolder();
        var db = new Database(folder.File("a.db"));
        var h = new HistoryRepository(db);
        var copy = new BackupFile("LinkPulse", 1, DateTime.UtcNow, null, [], [new(null, "n:1", "Mario", 2, null, 1_700_000_000, 1_700_003_600, 3600)]);
        Backup.Import(copy, db, new SettingsStore(folder.File("c.json")));
        Assert.Equal("pc-n:1-1700000000", Assert.Single(h.Sessions()).Uid); // El mismo que recibió al actualizar a la 1.12.
        Assert.Equal(0, h.ImportRemote([new("pc-n:1-1700000000", new Game { Id = "n:1", Title = "Mario", Platform = GamePlatform.Switch2 }, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000), DateTimeOffset.FromUnixTimeSeconds(1_700_003_600), TimeSpan.FromHours(1))]));
    }

    [Fact]
    public void Un_borrado_llega_antes_que_la_partida()
    {
        using var folder = new TempFolder();
        var h = new HistoryRepository(new Database(folder.File("a.db")));
        var rev = h.Revision;
        h.Merge(["movil-0001"], [], []);
        Assert.Equal(["movil-0001"], h.ChangesSince(rev).Deleted);
        Assert.Equal(0, h.ImportRemote([new("movil-0001", new Game { Id = "n:1", Title = "Mario", Platform = GamePlatform.Switch2 }, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow, TimeSpan.FromHours(1))]));
        rev = h.Revision;
        h.Merge(["movil-0001"], [], []); // Repetido: no hay nada nuevo que contar.
        Assert.Equal(rev, h.Revision);
    }

    [Fact]
    public void Una_ficha_con_fecha_futura_no_bloquea_los_cambios()
    {
        using var folder = new TempFolder();
        var h = new HistoryRepository(new Database(folder.File("a.db")));
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        GameCard Of(int rating, long at) => new("n:1", "Mario", GamePlatform.Switch2, null, CardState.Playing, rating, "", at);
        h.Merge([], [], [Of(1, now + 86_400_000L * 30)]);
        Assert.Equal(1, h.Merge([], [], [Of(2, now - 5)]));
        Assert.Equal(0, h.Merge([], [], [Of(3, now - 10)])); // Con fechas normales gana la más reciente.
        Assert.Equal(2, h.Card("n:1")!.Rating);
    }

    [Fact]
    public async Task Las_portadas_que_ya_no_existen_no_frenan_a_las_demas()
    {
        using var folder = new TempFolder();
        var covers = new CoverCache(new HttpClient(new Images()), Directory.CreateDirectory(folder.File("p")).FullName);
        Assert.Equal(1, await covers.KeepAsync([.. Enumerable.Range(0, 8).Select(i => ((string?)$"https://a.com/rota{i}.jpg", (string?)null)), ("https://a.com/buena.jpg", null)]));
    }

    /// <summary>Servidor que se cae, corta imágenes a medias, se satura y ha perdido alguna portada.</summary>
    private sealed class Bad : HttpMessageHandler
    {
        public int Asked;
        public volatile bool Down;
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> Seen = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var n = Interlocked.Increment(ref Asked);
            var path = request.RequestUri!.AbsolutePath;
            var times = Seen.AddOrUpdate(path, 1, (_, k) => k + 1);
            if (n is > 100 and < 160 || Down) throw new HttpRequestException("sin red");
            if (path.Contains("rota")) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.NotFound));
            if (path.Contains("7.") && times == 1) return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.ServiceUnavailable));
            if (path.Contains("3.") && times == 1) throw new HttpIOException(HttpRequestError.ResponseEnded);
            byte[] ok = [0xFF, 0xD8, 0xFF, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(ok) });
        }
    }

    private sealed class Each(Action<(int Done, bool Waiting)> f) : IProgress<(int Done, bool Waiting)> { public void Report((int Done, bool Waiting) v) => f(v); }

    [Fact]
    public async Task La_descarga_completa_aguanta_cortes_y_al_repetir_solo_pide_lo_que_falta()
    {
        using var folder = new TempFolder();
        var net = new Bad();
        var covers = new CoverCache(new HttpClient(net), Directory.CreateDirectory(folder.File("p")).FullName) { RetryPause = TimeSpan.FromMilliseconds(5) };
        List<(string? Url, string? Alt)> all = [.. Enumerable.Range(0, 400).Select(i => ((string?)$"https://a.com/{i}.jpg", (string?)null)), ("https://a.com/rota1.jpg", null), ("https://a.com/rota2.jpg", "https://a.com/buena.jpg"), (null, null)];
        var missing = covers.Missing(all);
        Assert.Equal(402, missing.Count);
        var (waited, last) = (false, 0);
        Assert.Equal(401, await covers.KeepAllAsync(missing, new Each(p => { waited |= p.Waiting; last = Math.Max(last, p.Done); })));
        Assert.True(waited);
        Assert.Equal(402, last);

        // Otra vez, con dos juegos nuevos: nada de lo guardado se vuelve a pedir.
        var before = net.Asked;
        all.AddRange([("https://a.com/nueva1.jpg", null), ("https://a.com/nueva2.jpg", null)]);
        var rest = covers.Missing(all);
        Assert.Equal(["https://a.com/rota1.jpg", "https://a.com/nueva1.jpg", "https://a.com/nueva2.jpg"], rest.Select(c => c.Url));
        Assert.Equal(2, await covers.KeepAllAsync(rest, null));
        Assert.InRange(net.Asked - before, 2, 3);
    }

    [Fact]
    public async Task Sin_red_la_descarga_completa_espera_hasta_que_se_cancela()
    {
        using var folder = new TempFolder();
        var net = new Bad { Down = true };
        var covers = new CoverCache(new HttpClient(net), Directory.CreateDirectory(folder.File("p")).FullName) { RetryPause = TimeSpan.FromMilliseconds(5) };
        List<(string? Url, string? Alt)> all = [.. Enumerable.Range(0, 60).Select(i => ((string?)$"https://a.com/{i}.jpg", (string?)null))];
        using var stop = new CancellationTokenSource();
        var run = covers.KeepAllAsync(all, null, stop.Token);
        await Task.Delay(300);
        Assert.False(run.IsCompleted);
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run);
        net.Down = false;
        Assert.Equal(60, await covers.KeepAllAsync(all, null));
    }

    /// <summary>Lo que hay en «muerto.com» nunca contesta; lo demás llega bien.</summary>
    private sealed class Dead : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.Host == "muerto.com") throw new HttpRequestException("sin servidor");
            return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent([0xFF, 0xD8, 0xFF, .. new byte[64]]) });
        }
    }

    [Fact]
    public async Task Un_servidor_que_ya_no_existe_no_deja_la_descarga_sin_terminar()
    {
        using var folder = new TempFolder();
        var covers = new CoverCache(new HttpClient(new Dead()), Directory.CreateDirectory(folder.File("p")).FullName) { RetryPause = TimeSpan.FromMilliseconds(5), Online = () => true };
        List<(string? Url, string? Alt)> all = [.. Enumerable.Range(0, 25).Select(i => ((string?)$"https://muerto.com/{i}.jpg", (string?)null)), .. Enumerable.Range(0, 100).Select(i => ((string?)$"https://a.com/{i}.jpg", (string?)null))];
        Assert.Equal(100, await covers.KeepAllAsync(all, null).WaitAsync(TimeSpan.FromSeconds(20))); // Las rotas van delante y no cierran el paso.
        Assert.Equal(0, await covers.KeepAllAsync(covers.Missing(all), null).WaitAsync(TimeSpan.FromSeconds(20)));
        await Assert.ThrowsAsync<IOException>(() => covers.KeepAllAsync([.. Enumerable.Range(0, 60).Select(i => ((string?)$"https://muerto.com/x{i}.jpg", (string?)null))], null).WaitAsync(TimeSpan.FromSeconds(20)));
    }

    private sealed class Images : HttpMessageHandler
    {
        public int Asked;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked++;
            var bytes = new byte[600_000];
            new byte[] { 0xFF, 0xD8, 0xFF }.CopyTo(bytes, 0);
            return Task.FromResult(new HttpResponseMessage(request.RequestUri!.AbsolutePath.Contains("rota") ? System.Net.HttpStatusCode.NotFound : System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) });
        }
    }

    [Fact]
    public async Task Las_portadas_propias_se_guardan_y_no_se_borran_al_faltar_sitio()
    {
        using var folder = new TempFolder();
        var dir = Directory.CreateDirectory(folder.File("p")).FullName;
        var net = new Images();
        var covers = new CoverCache(new HttpClient(net), dir);
        const string Mine = "https://a.com/mia.jpg", Other = "https://a.com/otra.jpg", Broken = "https://a.com/rota.jpg";
        Assert.Equal(2, await covers.KeepAsync([(Mine, null), (Broken, Other), (null, null)]));
        Assert.Equal(0, await covers.KeepAsync([(Mine, null), (Broken, Other)])); // Ya están: no se vuelve a la red.
        Assert.Equal(3, net.Asked);
        covers.Trim(1, [Mine]); // 1,2 MB guardados.
        Assert.Single(Directory.GetFiles(dir));
        await covers.GetAsync(Mine);
        Assert.Equal(3, net.Asked);
    }
}
