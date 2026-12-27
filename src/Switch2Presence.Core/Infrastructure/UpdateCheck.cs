using System.Security.Cryptography;
using System.Text.Json;

namespace Switch2Presence.Core.Infrastructure;

/// <summary>Instalador publicado. La huella la calcula GitHub al subirlo.</summary>
public sealed record UpdateFile(string Version, long Size, string Sha256)
{
    /// <summary>Dirección fija a partir de la versión: nunca se descarga de una recibida de Internet.</summary>
    public string Url => $"https://github.com/RyLayn/LinkPulse/releases/download/v{Version}/{Name}";
    public string Name => $"LinkPulse-Setup-{Version}.exe";
}

/// <summary>Pregunta a GitHub cuál es la última versión publicada y, si el usuario lo pide, descarga su instalador y lo comprueba.</summary>
public static class UpdateCheck
{
    /// <summary>Página fija: nunca se abre una dirección recibida de Internet.</summary>
    public const string Page = "https://github.com/RyLayn/LinkPulse/releases/latest";
    private const string Api = "https://api.github.com/repos/RyLayn/LinkPulse/releases/latest";
    private const long MaxSize = 500L << 20;

    public static async Task<string> LatestAsync(HttpClient http, CancellationToken ct = default)
    {
        using var json = await AskAsync(http, ct);
        return Version(json) ?? throw new FormatException(Tr("GitHub no indicó la versión."));
    }

    /// <summary>Null si la última versión no trae un instalador que se pueda comprobar.</summary>
    public static async Task<UpdateFile?> FindAsync(HttpClient http, CancellationToken ct = default)
    {
        using var json = await AskAsync(http, ct);
        return Find(json);
    }

    private static async Task<JsonDocument> AskAsync(HttpClient http, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(20));
        return JsonDocument.Parse(await http.GetStringAsync(Api, limit.Token));
    }

    private static string? Version(JsonDocument json) =>
        Read(json.RootElement.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null)?.ToString(3);

    internal static UpdateFile? Find(JsonDocument json)
    {
        if (Version(json) is not { } version || !json.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        foreach (var a in assets.EnumerateArray())
        {
            if (!a.TryGetProperty("name", out var name) || name.GetString() != new UpdateFile(version, 0, "").Name) continue;
            if (!a.TryGetProperty("size", out var size) || !size.TryGetInt64(out var bytes) || bytes is <= 0 or > MaxSize) return null;
            if (!a.TryGetProperty("digest", out var digest) || digest.ValueKind != JsonValueKind.String || digest.GetString() is not { } d || !d.StartsWith("sha256:") || d.Length != 71) return null;
            return new(version, bytes, d[7..]);
        }
        return null;
    }

    /// <summary>Descarga el instalador y solo lo devuelve si su tamaño y su huella son los publicados.</summary>
    /// <param name="progress">De 0 a 1.</param>
    public static async Task<string> DownloadAsync(HttpClient http, UpdateFile update, string folder, IProgress<double>? progress, CancellationToken ct = default)
    {
        Directory.CreateDirectory(folder);
        var (file, part) = (Path.Combine(folder, update.Name), Path.Combine(folder, update.Name + ".part"));
        try
        {
            using var response = await http.GetAsync(update.Url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            long total = 0;
            await using (var from = await response.Content.ReadAsStreamAsync(ct))
            await using (var to = File.Create(part))
            {
                var buffer = new byte[128 * 1024];
                int n;
                while ((n = await from.ReadAsync(buffer, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct)) > 0)
                {
                    if ((total += n) > update.Size) break;
                    hash.AppendData(buffer, 0, n);
                    await to.WriteAsync(buffer.AsMemory(0, n), ct);
                    progress?.Report((double)total / update.Size);
                }
            }
            if (total != update.Size || !Convert.ToHexString(hash.GetHashAndReset()).Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(Tr("La descarga no coincide con la publicada en GitHub."));
            File.Move(part, file, overwrite: true);
            return file;
        }
        finally { try { File.Delete(part); } catch (IOException) { } }
    }

    public static bool IsNewer(string? latest, Version? current) => Read(latest) is { } v && current is not null && v > new Version(current.Major, current.Minor, Math.Max(0, current.Build));

    /// <summary>Admite «v1.8.0» y «1.8.0»; lo demás se ignora.</summary>
    private static Version? Read(string? tag) =>
        System.Version.TryParse(tag?.Trim().TrimStart('v', 'V'), out var v) && v.Build >= 0 ? new Version(v.Major, v.Minor, v.Build) : null;
}
