using System.Text;
using System.Text.Json.Nodes;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;

namespace Switch2Presence.Core.Discord;

/// <summary>Actividad que se quiere mostrar, independiente del formato de Discord.</summary>
public sealed record Presence(string GameTitle, string PlatformText, string? CoverUrl, string? SmallImage, string SmallText, DateTimeOffset Start, string? Detail = null, bool ShowTime = true, bool LinkButton = false)
{
    public static Presence For(Game game, AppSettings s, DateTimeOffset start) =>
        new(game.Title, s.ShownPlatformText, game.CoverUrl, string.IsNullOrWhiteSpace(s.SmallImage) ? null : s.SmallImage.Trim(), "Nintendo Switch 2", start);

    /// <summary>
    /// Construye el objeto "activity" de SET_ACTIVITY.
    /// Con <paramref name="gameAsName"/> el juego es el título ("name"); si no, va en "details" y
    /// status_display_type=2 hace que la lista de miembros muestre ese campo.
    /// </summary>
    public JsonObject ToActivity(bool gameAsName)
    {
        var activity = new JsonObject { ["type"] = 0 };
        if (gameAsName)
        {
            activity["name"] = Fit(GameTitle);
            activity["details"] = Fit(PlatformText);
            if (Detail is not null) activity["state"] = Fit(Detail);
        }
        else
        {
            activity["details"] = Fit(GameTitle);
            activity["state"] = Fit(PlatformLine);
            activity["status_display_type"] = 2;
        }
        if (ShowTime) activity["timestamps"] = new JsonObject { ["start"] = Start.ToUnixTimeMilliseconds() };
        var assets = new JsonObject();
        if (CoverUrl is not null)
        {
            assets["large_image"] = CoverUrl;
            assets["large_text"] = Fit(GameTitle);
        }
        if (SmallImage is not null)
        {
            assets["small_image"] = SmallImage;
            assets["small_text"] = Fit(SmallText);
        }
        if (assets.Count > 0) activity["assets"] = assets;
        if (LinkButton) activity["buttons"] = new JsonArray(new JsonObject { ["label"] = ButtonLabel, ["url"] = UpdateCheck.Page });
        activity["instance"] = false;
        return activity;
    }

    public static string ButtonLabel => Tr("Conseguir LinkPulse");
    /// <summary>En el modo compatible solo queda una línea para la consola y los detalles.</summary>
    public string PlatformLine => Detail is null ? PlatformText : $"{PlatformText}, {char.ToLower(Detail[0])}{Detail[1..]}";

    /// <summary>Ajusta a los límites prácticos de Discord: entre 2 y 128 bytes, sin partir caracteres.</summary>
    public static string Fit(string text)
    {
        text = text.Trim();
        if (text.Length < 2) return text.PadRight(2, '\u200B');
        if (Encoding.UTF8.GetByteCount(text) <= 128) return text;
        var sb = new StringBuilder();
        var bytes = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (bytes + rune.Utf8SequenceLength > 125) break;
            bytes += rune.Utf8SequenceLength;
            sb.Append(rune.ToString());
        }
        return sb.ToString().TrimEnd() + "…";
    }
}
