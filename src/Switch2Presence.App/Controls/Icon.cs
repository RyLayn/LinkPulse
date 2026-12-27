using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Personal;

namespace Switch2Presence.App.Controls;

/// <summary>Los dibujos de listas y perfiles. Cada trazo se interpreta una sola vez.</summary>
public static class Icon
{
    private static readonly Dictionary<string, Geometry> Ready = [];

    public static Geometry Of(string? id)
    {
        var key = id is not null && Glyph.All.ContainsKey(id) ? id : Glyph.Fallback;
        if (Ready.TryGetValue(key, out var g)) return g;
        g = Geometry.Parse(Glyph.Path(key));
        g.Freeze();
        return Ready[key] = g;
    }

    public static Path Make(string? id, double size, Brush? fill = null)
    {
        var p = new Path { Data = Of(id), Width = size, Height = size, Stretch = Stretch.Uniform, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        if (fill is not null) p.Fill = fill; else p.SetResourceReference(Shape.FillProperty, "AccentText");
        return p;
    }

    public static Brush Tint(string color) { var b = new SolidColorBrush(ThemeManager.ToColor(Swatch.Find(color).Main)); b.Freeze(); return b; }
}
