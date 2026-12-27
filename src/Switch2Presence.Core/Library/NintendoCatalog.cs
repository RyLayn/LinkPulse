using System.Globalization;
using System.Text.Json;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Library;

/// <summary>
/// Lee el buscador público de la web de Nintendo Europa. No necesita credenciales, pero Nintendo no lo documenta
/// como API: si cambia, la biblioteca local sigue funcionando y solo dejan de llegar títulos nuevos.
/// </summary>
public sealed class NintendoCatalog(HttpClient http)
{
    private const string Endpoint = "https://searching.nintendo-europe.com/es/select", EnglishEndpoint = "https://searching.nintendo-europe.com/en/select";
    private const int PageSize = 5000;
    private const string Fields = "fs_id,title,url,publisher,playable_on_txt,image_url_sq_s,image_url_h2x1_s,image_url_h16x9_s,dates_released_dts";

    /// <summary>Catálogo completo o, con <paramref name="since"/>, solo las fichas añadidas o cambiadas desde entonces.</summary>
    public async Task<List<CatalogEntry>> DownloadAsync(IProgress<string>? progress, DateTime? since, CancellationToken ct)
    {
        var result = new List<CatalogEntry>(since is null ? 22000 : 100);
        var filter = "type:GAME AND system_type:nintendoswitch*" + (since is { } day ? $" AND change_date:[{day.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)} TO *]" : "");
        for (var start = 0; ; start += PageSize)
        {
            using var doc = await GetAsync(filter, Fields, start, PageSize, ct);
            var response = doc.RootElement.GetProperty("response");
            foreach (var d in response.GetProperty("docs").EnumerateArray()) if (Parse(d) is { } e) result.Add(e);
            var total = response.GetProperty("numFound").GetInt32();
            progress?.Report(since is null ? Tf($"Descargando catálogo: {Math.Min(start + PageSize, total)} de {total}") : Tr("Buscando novedades…"));
            if (start + PageSize >= total) return result;
        }
    }

    public async Task<string?> GetDescriptionAsync(string gameId, CancellationToken ct)
    {
        if (!gameId.StartsWith("n:", StringComparison.Ordinal) || !gameId.AsSpan(2).ContainsOnlyDigits()) return null;
        using var doc = await GetAsync("fs_id:" + gameId[2..], "excerpt,product_catalog_description_s", 0, 1, ct, Lang.English ? EnglishEndpoint : Endpoint);
        foreach (var d in doc.RootElement.GetProperty("response").GetProperty("docs").EnumerateArray())
            return Text(d, "excerpt") ?? Text(d, "product_catalog_description_s");
        return null;
    }

    private async Task<JsonDocument> GetAsync(string filter, string fields, int start, int rows, CancellationToken ct, string endpoint = Endpoint)
    {
        var url = $"{endpoint}?q=*&fq={Uri.EscapeDataString(filter)}&fl={Uri.EscapeDataString(fields)}&sort={Uri.EscapeDataString("fs_id asc")}&start={start}&rows={rows}&wt=json";
        // El límite de HttpClient solo cuenta hasta las cabeceras: sin este, una conexión cortada a media descarga esperaría para siempre.
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            await using var stream = await http.GetStreamAsync(url, limit.Token);
            return await JsonDocument.ParseAsync(stream, cancellationToken: limit.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(Tr("Nintendo tardó demasiado en responder.")); }
    }

    private static CatalogEntry? Parse(JsonElement d)
    {
        var id = Text(d, "fs_id");
        var title = string.Join(' ', (Text(d, "title") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (id is null || title.Length == 0) return null;
        var covers = new[] { "image_url_sq_s", "image_url_h2x1_s", "image_url_h16x9_s" }.Select(k => Text(d, k)?.Replace(" ", "%20"))
            .Where(u => u?.StartsWith("https://", StringComparison.Ordinal) == true).ToArray();
        var isSwitch2 = d.TryGetProperty("playable_on_txt", out var on) && on.ValueKind == JsonValueKind.Array && on.EnumerateArray().Any(x => x.GetString() == "BEE");
        var date = d.TryGetProperty("dates_released_dts", out var dates) && dates.ValueKind == JsonValueKind.Array && dates.GetArrayLength() > 0 ? dates[0].GetString() : null;
        return new CatalogEntry(id, title, isSwitch2 ? 2 : 1, covers.ElementAtOrDefault(0), covers.ElementAtOrDefault(1),
            Text(d, "publisher"), date is { Length: >= 10 } ? date[..10] : null, Text(d, "url"));
    }

    private static string? Text(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
}

internal static class SpanExtensions
{
    public static bool ContainsOnlyDigits(this ReadOnlySpan<char> s) => s.Length > 0 && !s.ContainsAnyExceptInRange('0', '9');
}
