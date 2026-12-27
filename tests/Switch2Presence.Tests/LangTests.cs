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

    [Theory]
    [InlineData("Mario Kart 8 Deluxe", "Mario Kart 8 Deluxe")]
    [InlineData("Pokémon: Let's Go / Eevee?", "Pokémon Let's Go Eevee")]
    [InlineData("CON", "CON (juego)")]
    [InlineData("...", "Sin juego")]
    [InlineData(null, "Sin juego")]
    public void La_carpeta_de_cada_juego_es_valida(string? title, string folder) => Assert.Equal(folder, CapturePath.Folder(title));
}
