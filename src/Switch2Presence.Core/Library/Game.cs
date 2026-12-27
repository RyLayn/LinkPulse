using System.Globalization;
using System.Text;

namespace Switch2Presence.Core.Library;

public enum GamePlatform { Switch = 1, Switch2 = 2 }

public sealed class Game
{
    private string _title = "";

    public required string Id { get; init; }
    public required string Title { get => _title; set { _title = value; SearchKey = TextKey.Normalize(value); } }
    public GamePlatform Platform { get; set; }
    public string? CoverUrl { get; set; }
    /// <summary>Imagen oficial alternativa si la portada principal deja de estar disponible.</summary>
    public string? AltCoverUrl { get; set; }
    public string? Publisher { get; set; }
    public string? Released { get; set; }
    public string? Description { get; set; }
    public bool IsCustom { get; init; }
    public bool IsEdited { get; set; }
    public bool IsFavorite { get; set; }
    /// <summary>Título sin acentos ni símbolos, para buscar y ordenar.</summary>
    public string SearchKey { get; private set; } = "";
    /// <summary>Consola o, si aún no ha salido, su fecha.</summary>
    public string Caption => Released is { } r && string.CompareOrdinal(r, DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)) > 0 && DateTime.TryParse(r, System.Globalization.CultureInfo.InvariantCulture, out var d) ? Tf($"Sale el {d.ToString("d MMM yyyy", Infrastructure.Lang.Culture)}") : PlatformName;
    public string PlatformName => Platform == GamePlatform.Switch2 ? "Nintendo Switch 2" : "Nintendo Switch";
}

public static class TextKey
{
    public static string Normalize(string text) => text.Length <= 256 && Ascii.IsValid(text) ? NormalizeAscii(text) : NormalizeAny(text);

    /// <summary>La mayoría de los títulos no lleva acentos: sin ellos no hace falta descomponer el texto.</summary>
    private static string NormalizeAscii(string text)
    {
        Span<char> output = stackalloc char[text.Length];
        var n = 0;
        var space = false;
        foreach (var ch in text)
        {
            if (ch == '\'') continue;
            if (!char.IsAsciiLetterOrDigit(ch)) { space = true; continue; }
            if (space && n > 0) output[n++] = ' ';
            output[n++] = char.IsAsciiLetterUpper(ch) ? (char)(ch | 0x20) : ch;
            space = false;
        }
        return new string(output[..n]);
    }

    internal static string NormalizeAny(string text)
    {
        var sb = new StringBuilder(text.Length);
        var space = false;
        foreach (var ch in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark || ch is '\'' or '’' or '™' or '®') continue;
            if (char.IsLetterOrDigit(ch))
            {
                if (space && sb.Length > 0) sb.Append(' ');
                sb.Append(char.ToLowerInvariant(ch));
                space = false;
            }
            else space = true;
        }
        return sb.ToString();
    }
}
