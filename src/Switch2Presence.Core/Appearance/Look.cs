using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Appearance;

/// <summary>Redondeo de las esquinas.</summary>
public enum Corners { Straight, Soft, Round }
/// <summary>Cuánto se ve el fondo a través de los paneles.</summary>
public enum Glass { Solid, Soft, Clear }
/// <summary>Ritmo de las animaciones.</summary>
public enum Pace { Calm, Normal, Fast }

public enum TextSize { Small, Normal, Large, Huge }
/// <summary>Cómo se ve la biblioteca: fichas, filas compactas o solo portadas.</summary>
public enum LibraryView { Grid, List, Covers }

/// <summary>Un tema completo: lo que se guarda con nombre y se comparte. El tamaño de letra y el de las portadas no viajan: dependen de la vista y de la pantalla de cada uno.</summary>
public sealed partial record Look(ThemeTone Tone, string Color, int Hue, BackdropStyle Backdrop, Corners Corners, Glass Glass, Pace Pace)
{
    public const string Prefix = "LP1.";
    [GeneratedRegex(@"LP1\.[A-Za-z0-9_-]{8,2000}")] private static partial Regex Code();

    public static Look Of(AppSettings s) => new(s.Tone, s.ThemeColor, s.CustomHue, s.Backdrop, s.Corners, s.Glass, s.Pace);
    public void ApplyTo(AppSettings s) => (s.Tone, s.ThemeColor, s.CustomHue, s.Backdrop, s.Corners, s.Glass, s.Pace) = (Tone, Color, Hue, Backdrop, Corners, Glass, Pace);

    public static string Json(Look l, string name, long order = 0)
    {
        using var to = new MemoryStream();
        using (var w = new Utf8JsonWriter(to))
        {
            static string Low<T>(T v) where T : struct, Enum => v.ToString().ToLowerInvariant();
            w.WriteStartObject();
            w.WriteString("n", name); w.WriteString("t", Low(l.Tone)); w.WriteString("c", l.Color); w.WriteNumber("h", l.Hue); w.WriteString("b", Low(l.Backdrop));
            w.WriteString("e", Low(l.Corners)); w.WriteString("g", Low(l.Glass)); w.WriteString("v", Low(l.Pace));
            if (order > 0) w.WriteNumber("o", order);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(to.ToArray());
    }

    /// <summary>Lo que falte o no se reconozca queda como de serie: un tema de una versión más nueva también vale.</summary>
    public static (Look Look, string Name, long Order)? Parse(string json)
    {
        try
        {
            using var d = JsonDocument.Parse(json);
            var o = d.RootElement;
            string? S(string key) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            long N(string key, long other) => o.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : other;
            T E<T>(string key, T other) where T : struct, Enum => Enum.TryParse<T>(S(key), true, out var v) && Enum.IsDefined(v) ? v : other;
            if (o.ValueKind != JsonValueKind.Object || Personal.PersonalStore.Name(S("n")) is not { Length: > 0 } name) return null;
            var color = S("c") is { } c && (c is Swatch.OfGame or Swatch.Custom || Swatch.All.Any(w => w.Id == c)) ? c : Swatch.All[0].Id;
            return (new(E("t", ThemeTone.Dark), color, (int)Math.Clamp(N("h", 210), 0, 359), E("b", BackdropStyle.Gradient), E("e", Corners.Soft), E("g", Glass.Solid), E("v", Pace.Normal)), name, N("o", 0));
        }
        catch (JsonException) { return null; }
    }

    /// <summary>Una sola palabra que se puede pegar en cualquier chat.</summary>
    public string Share(string name) => Prefix + Convert.ToBase64String(Encoding.UTF8.GetBytes(Json(this, name))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Busca un tema en lo que se haya pegado, aunque venga con más texto alrededor.</summary>
    public static (Look Look, string Name)? FromShared(string? text)
    {
        foreach (Match m in Code().Matches(text is { Length: > 100_000 } ? text[..100_000] : text ?? ""))
        {
            var b = m.Value[Prefix.Length..].Replace('-', '+').Replace('_', '/');
            try { if (Parse(Encoding.UTF8.GetString(Convert.FromBase64String(b.PadRight((b.Length + 3) / 4 * 4, '=')))) is { } t) return (t.Look, t.Name); }
            catch (FormatException) { }
        }
        return null;
    }
}

/// <summary>Bloques de Inicio en el orden elegido. Se guarda «id», o «-id» si está oculto; lo que no se nombre ocupa su sitio de serie.</summary>
public static class HomeLayout
{
    public const string Week = "semana", Status = "estado", Preview = "discord", Recent = "recientes", Code = "codigo", Pending = "pendientes", New = "nuevos", Soon = "proximos", ListPrefix = "lista:";
    public static readonly IReadOnlyList<string> Default = [Week, Status, Preview, Recent, Code, Pending, New, Soon];

    /// <param name="lists">Listas del usuario: solo salen si se han pedido.</param>
    public static IReadOnlyList<(string Id, bool Visible)> Of(IEnumerable<string>? saved, IEnumerable<string> lists)
    {
        var own = lists.Select(l => ListPrefix + l).ToHashSet();
        var all = new List<(string Id, bool Visible)>();
        foreach (var s in saved ?? [])
        {
            if (string.IsNullOrEmpty(s)) continue;
            var (id, visible) = (s.TrimStart('-'), s[0] != '-');
            if ((Default.Contains(id) || own.Contains(id)) && all.All(x => x.Id != id)) all.Add((id, visible));
        }
        // Uno que llegó con una versión nueva entra detrás del que lo precede de serie.
        for (var i = 0; i < Default.Count; i++)
            if (all.All(x => x.Id != Default[i])) all.Insert(i == 0 ? 0 : all.FindIndex(x => x.Id == Default[i - 1]) + 1, (Default[i], true));
        foreach (var l in own.Where(l => all.All(x => x.Id != l))) all.Add((l, false));
        return all;
    }

    public static List<string> Save(IEnumerable<(string Id, bool Visible)> blocks) => [.. blocks.Select(b => b.Visible ? b.Id : "-" + b.Id)];
}
