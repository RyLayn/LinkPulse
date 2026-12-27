using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Library;

namespace Switch2Presence.Tests;

public class AppearanceTests
{
    [Fact]
    public void La_ventana_siempre_cabe_en_la_pantalla()
    {
        Area laptop = new(0, 0, 1366, 720), second = new(1366, 0, 1920, 1040);
        void Inside(Area w, Area s) => Assert.True(w.X >= s.X && w.Y >= s.Y && w.X + w.Width <= s.X + s.Width + 0.01 && w.Y + w.Height <= s.Y + s.Height + 0.01, w.ToString());
        Inside(WindowFit.Place(null, [laptop], 1180, 780), laptop);
        Inside(WindowFit.Place(null, [new(0, 0, 640, 440)], 1180, 780), new(0, 0, 640, 440)); // Pantalla pequeña con mucha escala.
        var saved = new Area(1500, 40, 1700, 950);
        Assert.Equal(saved, WindowFit.Place(saved, [laptop, second], 1180, 780));
        Inside(WindowFit.Place(saved, [laptop], 1180, 780), laptop); // Se quitó el segundo monitor.
        Inside(WindowFit.Place(new(-300, 500, 1200, 700), [laptop], 1180, 780), laptop);
        // A toda la altura, con la barra de tareas arriba y escalas con decimales: el redondeo no debe impedir abrir la aplicación.
        foreach (var scale in new[] { 1.25, 1.5, 1.75, 2.25 })
            for (var top = 0; top <= 120; top += 8)
            {
                var area = new Area(3840 / scale, top / scale, 1920 / scale, (1440 - top) / scale);
                Inside(WindowFit.Place(area, [area], 1180, 780), area);
            }
    }

    [Fact]
    public void Todos_los_temas_son_legibles()
    {
        var swatches = Swatch.All.Concat(Enumerable.Range(0, 36).Select(i => Swatch.FromHue(i * 10))).ToList();
        foreach (var tone in new[] { ThemeTone.Light, ThemeTone.Dark, ThemeTone.Black })
            foreach (var s in swatches)
            {
                var p = Palette.Create(tone, s);
                foreach (var back in new[] { p.Bg, p.Surface, p.Raised })
                    foreach (var (name, ink) in new[] { ("texto", p.Text), ("suave", p.Muted), ("acento", p.AccentText), ("bien", p.Good), ("aviso", p.Warn), ("mal", p.Bad) })
                        Assert.True(ink.Contrast(back) >= 4.5, $"{tone} {s.Id} {name}: {ink.Contrast(back):0.0}");
                Assert.True(p.OnAccent.Contrast(p.Accent) >= 4.5, $"{tone} {s.Id} botón");
                Assert.True(p.OnAccent.Contrast(p.AccentHover) >= 4.5, $"{tone} {s.Id} botón señalado");
                Assert.True(p.Text.Contrast(p.AccentSoft) >= 4.5, $"{tone} {s.Id} selección");
                // La barra de título se funde con la página: a la altura del primer texto suave queda como mucho un 45 %.
                Assert.True(p.Muted.Contrast(p.Bg.Mix(p.AccentSoft, 0.45)) >= 4.5, $"{tone} {s.Id} bajo la barra de título: {p.Muted.Contrast(p.Bg.Mix(p.AccentSoft, 0.45)):0.0}");
                Assert.True(p.Text.Contrast(p.WarnSoft) >= 4.5, $"{tone} {s.Id} banda de aviso");
                Assert.True(p.Text.Contrast(p.Hover) >= 4.5, $"{tone} {s.Id} señalado");
            }
    }

    [Fact]
    public void El_color_del_juego_sale_de_su_portada()
    {
        var green = Enumerable.Repeat(new Rgb(30, 140, 60), 300);
        var gold = Enumerable.Repeat(new Rgb(220, 180, 60), 120);
        var grey = Enumerable.Repeat(new Rgb(128, 128, 128), 600);
        var s = Swatch.FromPixels(green.Concat(gold).Concat(grey))!;
        Assert.InRange(s.Main.ToHsv().Hue, 125, 150);
        Assert.InRange(s.Second.ToHsv().Hue, 35, 55);
        Assert.Null(Swatch.FromPixels(grey));
        var (h, sat, v) = Rgb.FromHsv(275, 0.6, 0.8).ToHsv();
        Assert.Equal((275, 0.6, 0.8), (Math.Round(h), Math.Round(sat, 1), Math.Round(v, 1)));
    }

    [Fact]
    public void Los_favoritos_se_unen_y_gana_el_ultimo_cambio()
    {
        using var folder = new TempFolder();
        var lib = new GameLibrary(new Database(folder.File("a.db")));
        lib.Import([.. Enumerable.Range(1, 4).Select(i => new CatalogEntry(i.ToString(), "Juego " + i, 2, null, null, null, null, null))], "2026-01-01");
        lib.SetFavorite(lib.Find("n:1")!, true);
        lib.SetFavorite(lib.Find("n:2")!, true);
        var revision = lib.FavoritesRevision;
        var all = lib.SyncFavorites([new("n:2", false, 3_600_000), new("n:3", true, 5000), new("c:movil", true, 0)]);
        Assert.True(lib.Find("n:2")!.IsFavorite); // El cambio del móvil era más antiguo.
        Assert.True(lib.Find("n:3")!.IsFavorite);
        Assert.Equal(["n:1", "n:2", "n:3"], all.Where(f => f.Favorite).Select(f => f.Id).Order());
        Assert.Equal(revision + 1, lib.FavoritesRevision);
        Thread.Sleep(5);
        lib.SyncFavorites([new("n:1", false, 0)]);
        Assert.False(lib.Find("n:1")!.IsFavorite);
        revision = lib.FavoritesRevision;
        lib.SyncFavorites([new("n:1", false, 0), new("n:3", true, 0)]); // Sin cambios no avisa: evita un bucle con el móvil.
        Assert.Equal(revision, lib.FavoritesRevision);
    }

    [Fact]
    public void Novedades_y_proximos_se_ordenan_por_fecha()
    {
        using var folder = new TempFolder();
        var lib = new GameLibrary(new Database(folder.File("a.db")));
        CatalogEntry E(string id, int days) => new(id, "Juego " + id, 2, null, null, null, DateTime.Today.AddDays(days).ToString("yyyy-MM-dd"), null);
        lib.Import([E("1", -200), E("2", -30), E("3", 0), E("4", 12), E("5", 3)], "2026-01-01");
        Assert.Equal(["n:3", "n:2"], lib.Query(null, LibraryFilter.NewReleases, LibrarySort.TitleAscending).Select(g => g.Id));
        Assert.Equal(["n:5", "n:4"], lib.Query(null, LibraryFilter.Upcoming, LibrarySort.TitleAscending).Select(g => g.Id));
        Assert.Equal(new DateTime(2026, 1, 1), lib.CatalogDate());
        Assert.Equal((0, 0), lib.Import([], "2026-02-01"));
    }

    private sealed class Web(Func<Uri, string> answer) : HttpMessageHandler
    {
        public readonly List<string> Asked = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            Asked.Add(Uri.UnescapeDataString(r.RequestUri!.Query));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer(r.RequestUri), Encoding.UTF8, "application/json") });
        }
    }

    [Fact]
    public async Task Las_novedades_piden_solo_lo_cambiado()
    {
        var doc = new JsonObject { ["fs_id"] = "9", ["title"] = "Nuevo", ["playable_on_txt"] = new JsonArray("BEE"), ["image_url_sq_s"] = "https://assets.nintendo.eu/a b" };
        var web = new Web(_ => new JsonObject { ["response"] = new JsonObject { ["numFound"] = 1, ["docs"] = new JsonArray(doc.DeepClone()) } }.ToJsonString());
        var catalog = new NintendoCatalog(new HttpClient(web));
        var e = Assert.Single(await catalog.DownloadAsync(null, new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc), default));
        Assert.Equal(("Nuevo", 2, "https://assets.nintendo.eu/a%20b"), (e.Title, e.Platform, e.Cover));
        await catalog.DownloadAsync(null, null, default);
        Assert.Contains("change_date:[2026-12-20T00:00:00Z TO *]", web.Asked[0]);
        Assert.DoesNotContain("change_date", web.Asked[1]);
    }
}
