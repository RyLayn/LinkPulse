using System.Text.RegularExpressions;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Core.Discord;

/// <summary>Textos con piezas, como «{consola}, {modo}». La pieza que no tenga nada que decir desaparece con la coma o el guion que la separaba. Igual que en Android (Personal.kt).</summary>
public static partial class PresenceLines
{
    public const int MaxTemplate = 128;

    /// <summary>Nombre de cada pieza en los dos idiomas. Se guardan en español y se admiten los dos.</summary>
    public static readonly IReadOnlyList<(string Es, string En)> Pieces =
        [("juego", "game"), ("consola", "console"), ("modo", "mode"), ("jugadores", "players"), ("mensaje", "message"), ("horas", "hours"), ("codigo", "code")];

    [GeneratedRegex(@"\{\s*([\p{L}]+)\s*\}")] private static partial Regex Piece();
    [GeneratedRegex("[\uE000-\uF8FF]")] private static partial Regex Marks();
    [GeneratedRegex("[(\\[]\\s*\uF8FF\\s*[)\\]]")] private static partial Regex EmptyBrackets();
    [GeneratedRegex("[\\s,;:·•|/+&–—-]*\uF8FF")] private static partial Regex Before();
    [GeneratedRegex("^\uF8FF+[\\s,;:·•|/+&–—-]*")] private static partial Regex Start();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();

    private static int Find(string name)
    {
        var key = TextKey.Normalize(name);
        for (var i = 0; i < Pieces.Count; i++) if (Pieces[i].Es == key || Pieces[i].En == key) return i;
        return -1;
    }

    public static string Render(string template, Func<string, string> value)
    {
        var values = new List<(string Text, bool Lower)>();
        var text = Piece().Replace(Marks().Replace(template, ""), m =>
        {
            if (Find(m.Groups[1].Value) is var i && i < 0) return m.Value; // No es una pieza: se queda como está.
            var v = Marks().Replace(value(Pieces[i].Es), "").Trim();
            if (v.Length == 0) return "\uF8FF";
            values.Add((v, Pieces[i].Es == "modo"));
            return ((char)(0xE000 + values.Count - 1)).ToString();
        });
        // Los valores entran al final: un guion dentro del mensaje del usuario no es un separador.
        text = Start().Replace(Before().Replace(EmptyBrackets().Replace(text, "\uF8FF"), "\uF8FF"), "").Replace("\uF8FF", "");
        text = Marks().Replace(text, m =>
        {
            var (v, lower) = values[m.Value[0] - 0xE000];
            // «Nintendo Switch 2, modo dock»: a mitad de frase va en minúscula.
            return lower && text.AsSpan(0, m.Index).TrimEnd() is { Length: > 0 } before && ".!?:".IndexOf(before[^1]) < 0 ? char.ToLower(v[0]) + v[1..] : v;
        });
        return Spaces().Replace(text, " ").Trim();
    }

    /// <summary>Con el nombre de las piezas en el idioma pedido, para enseñarlo al editar o para guardarlo.</summary>
    public static string Named(string template, bool english) =>
        Piece().Replace(template, m => Find(m.Groups[1].Value) is >= 0 and var i ? "{" + (english ? Pieces[i].En : Pieces[i].Es) + "}" : m.Value);

    /// <summary>Las dos líneas de un perfil. Vacías si no hay nada que decir.</summary>
    public static (string First, string Second) Of(PresenceProfile profile, string title, GamePlatform platform, PlayDetail detail, bool docked, TimeSpan played, string code)
    {
        string Value(string piece) => piece switch
        {
            "juego" => title,
            "consola" => platform == GamePlatform.Switch2 ? "Nintendo Switch 2" : "Nintendo Switch",
            "modo" => detail.Mode == ConsoleMode.Hidden ? "" : detail.Mode == ConsoleMode.Dock || detail.Mode == ConsoleMode.Auto && docked ? Tr("Modo dock") : Tr("Modo portátil"),
            "jugadores" => detail.Players > 1 ? Tf($"{detail.Players} jugadores") : "",
            "mensaje" => detail.Note,
            "horas" => Hours(played),
            "codigo" => code,
            _ => ""
        };
        return (Render(Tr(profile.First), Value), Render(Tr(profile.Second), Value));
    }

    /// <summary>Horas enteras: con minutos, el texto quedaría viejo enseguida. Con menos de una hora no dice nada.</summary>
    private static string Hours(TimeSpan played) => played.TotalHours < 1 ? "" : (int)played.TotalHours == 1 ? Tr("1 hora jugada") : Tf($"{(int)played.TotalHours} horas jugadas");
}
