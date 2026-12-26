using System.Text.Json;

namespace Switch2Presence.Core.Infrastructure;

/// <summary>Pregunta a GitHub cuál es la última versión publicada. Solo avisa: no descarga ni instala nada.</summary>
public static class UpdateCheck
{
    /// <summary>Página fija: nunca se abre una dirección recibida de Internet.</summary>
    public const string Page = "https://github.com/RyLayn/LinkPulse/releases/latest";
    private const string Api = "https://api.github.com/repos/RyLayn/LinkPulse/releases/latest";

    public static async Task<string> LatestAsync(HttpClient http, CancellationToken ct = default)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        using var json = JsonDocument.Parse(await http.GetStringAsync(Api, limit.Token));
        return Read(json.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null)?.ToString(3) ?? throw new FormatException("GitHub no indicó la versión.");
    }

    public static bool IsNewer(string? latest, Version? current) => Read(latest) is { } v && current is not null && v > new Version(current.Major, current.Minor, Math.Max(0, current.Build));

    /// <summary>Admite «v1.8.0» y «1.8.0»; lo demás se ignora.</summary>
    private static Version? Read(string? tag) =>
        Version.TryParse(tag?.Trim().TrimStart('v', 'V'), out var v) && v.Build >= 0 ? new Version(v.Major, v.Minor, v.Build) : null;
}
