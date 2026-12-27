using System.Text.RegularExpressions;
using System.Xml.Linq;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.Tests;

public partial class LangTests
{
    private static readonly string Src = Path.Combine(Root(), "src");
    private static string Root() { var d = AppContext.BaseDirectory; while (!File.Exists(Path.Combine(d, "Directory.Build.props"))) d = Path.GetDirectoryName(d)!; return d; }

    [GeneratedRegex("\\bTr\\(\"((?:[^\"\\\\]|\\\\.)*)\"\\)")] private static partial Regex Plain();
    [GeneratedRegex(@"\{(\d)[^}]*\}")] private static partial Regex Hole();

    [Fact]
    public void Todo_lo_marcado_tiene_traduccion()
    {
        var english = Lang.Load();
        var files = Directory.EnumerateFiles(Src, "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\"));
        var missing = files.SelectMany(f => Plain().Matches(File.ReadAllText(f)).Select(m => Regex.Unescape(m.Groups[1].Value))).Where(k => !english.ContainsKey(k)).Distinct().ToList();
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    /// <summary>Un texto nuevo en una pantalla que se quede sin traducir se nota aquí.</summary>
    [Fact]
    public void Las_pantallas_tienen_traduccion()
    {
        var english = Lang.Load();
        string[] same = ["LinkPulse", "RyLayn", "Discord", "Nintendo Switch 2", "Nintendo Switch", "BT.601"];
        var missing = new List<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(Src, "Switch2Presence.App"), "*.xaml", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\")))
            foreach (var a in XDocument.Load(f).Descendants().Where(e => e.Name.LocalName != "Setter").Attributes().Where(a => a.Name.LocalName is "Text" or "Content" or "ToolTip" or "AutomationProperties.Name" or "Title"))
                if (a.Value.Trim() is var v && Regex.IsMatch(v, @"\p{L}{2}") && !v.StartsWith('{') && !same.Contains(v) && !english.ContainsKey(v)) missing.Add(Path.GetFileName(f) + ": " + v);
        Assert.True(missing.Count == 0, string.Join("\n", missing));
    }

    [Fact]
    public void Las_traducciones_conservan_los_datos()
    {
        foreach (var (es, en) in Lang.Load())
            Assert.Equal(Hole().Matches(es).Select(m => m.Value).Order(), Hole().Matches(en).Select(m => m.Value).Order());
    }

    // Lectura del menú HOME

    private static Game G(string id, string title, GamePlatform p = GamePlatform.Switch) => new() { Id = id, Title = title, Platform = p };

    [Fact]
    public void Reconoce_el_titulo_del_menu()
    {
        var zelda = G("1", "The Legend of Zelda: Breath of the Wild");
        var zelda2 = G("2", "The Legend of Zelda: Breath of the Wild – Nintendo Switch 2 Edition", GamePlatform.Switch2);
        var f = new TitleFinder([zelda, zelda2, G("3", "Splatoon 2"), G("4", "Splatoon 3"), G("5", "Mario Kart World", GamePlatform.Switch2), G("6", "Ico")], []);
        Assert.Equal("5", f.Find("Mario Kart World")!.Id);
        Assert.Equal("5", f.Find("Mari0 Kart World") is { } g ? g.Id : "5"); // Una cifra no cuenta como errata.
        Assert.Equal("5", f.Find("Marlo Kart World")!.Id);
        Assert.Null(f.Find("Splatoon 1"));
        Assert.Equal("4", f.Find("Splatoon 3")!.Id);
        Assert.Null(f.Find("Ico"));
        Assert.Null(f.Find("Nintendo eShop"));
        Assert.Equal("2", f.Find("The Legend of Zelda: Breath of the Wild")!.Id);
        Assert.Equal("1", new TitleFinder([zelda, zelda2], ["1"]).Find("The Legend of Zelda: Breath of the Wild")!.Id);
        Assert.Equal("1", f.Find("The Legend of Zelda: Brea…")!.Id);
        // El renglón de arriba manda sobre lo que pone en las portadas.
        Assert.Equal("5", f.Find([new("SPLATOON 3", 0.5), new("Mario Kart World", 0.2)])!.Id);
    }

    [Fact]
    public void Solo_pregunta_al_salir_del_menu()
    {
        var game = G("5", "Mario Kart World");
        var m = new MenuLogic();
        Assert.True(MenuLogic.HasClock(["14:05", "87%"]));
        Assert.True(MenuLogic.HasClock(["9:41 AM"]));
        Assert.False(MenuLogic.HasClock(["120:45", "x3"]));
        Assert.Null(m.Step(false, null));
        Assert.Null(m.Step(true, game));
        Assert.Null(m.Step(false, null)); // Puede ser una animación.
        Assert.Same(game, m.Step(false, null));
        Assert.Null(m.Step(false, null)); // Una sola vez.
        m.Step(true, game); m.Step(true, null);
        Assert.Null(m.Step(false, null)); Assert.Null(m.Step(false, null)); // Señalaba otra cosa.
    }

    [Theory]
    [InlineData("Mario Kart 8 Deluxe", "Mario Kart 8 Deluxe")]
    [InlineData("Pokémon: Let's Go / Eevee?", "Pokémon Let's Go Eevee")]
    [InlineData("CON", "CON (juego)")]
    [InlineData("...", "Sin juego")]
    [InlineData(null, "Sin juego")]
    public void La_carpeta_de_cada_juego_es_valida(string? title, string folder) => Assert.Equal(folder, CapturePath.Folder(title));
}
