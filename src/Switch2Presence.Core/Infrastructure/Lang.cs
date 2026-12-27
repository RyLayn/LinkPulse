using System.Globalization;
using System.Text.Json;

namespace Switch2Presence.Core.Infrastructure;

public enum AppLanguage { Automatic, Spanish, English }

/// <summary>Textos en dos idiomas. El español está en el código y hace de clave; data/en.json tiene su traducción.</summary>
public static class Lang
{
    private static Dictionary<string, string>? _english;
    public static bool English { get; private set; }
    /// <summary>Para los nombres de días y meses.</summary>
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(English ? "en-GB" : "es-ES");

    /// <summary>En automático, español si Windows está en español y, si no, inglés.</summary>
    public static void Use(AppLanguage language)
    {
        var english = language == AppLanguage.English || language == AppLanguage.Automatic && CultureInfo.InstalledUICulture is var c && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != "es" && c.TwoLetterISOLanguageName != "es";
        if (english) _english ??= Load(); // Antes de activarlo: otros hilos pueden estar traduciendo.
        English = english;
    }

    internal static Dictionary<string, string> Load()
    {
        using var s = typeof(Lang).Assembly.GetManifestResourceStream("en.json")!;
        return JsonSerializer.Deserialize(s, LangJson.Default.DictionaryStringString)!;
    }

    public static string Tr(string text) => English && _english!.TryGetValue(text, out var t) ? t : text;
    /// <summary>Con datos en medio: la clave lleva {0}, {1}… en su lugar.</summary>
    public static string Tf(FormattableString text) => string.Format(CultureInfo.CurrentCulture, Tr(text.Format), text.GetArguments());
}

[System.Text.Json.Serialization.JsonSerializable(typeof(Dictionary<string, string>))]
internal sealed partial class LangJson : System.Text.Json.Serialization.JsonSerializerContext;
