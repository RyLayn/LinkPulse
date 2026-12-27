using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Library;

public enum LibraryFilter { All, Switch2, Switch, Favorites, Recent, MostUsed, Custom, NewReleases, Upcoming }

/// <summary>Favorito con la antigüedad de su último cambio: así no importa que los relojes del PC y del móvil difieran.</summary>
public sealed record FavoriteMark(string Id, bool Favorite, long AgoMs);
public enum LibrarySort { TitleAscending, TitleDescending, Newest }

/// <summary>Entrada del catálogo distribuido o descargado. Nombres cortos para reducir el archivo inicial.</summary>
public sealed record CatalogEntry(
    [property: JsonPropertyName("i")] string Id, [property: JsonPropertyName("t")] string Title,
    [property: JsonPropertyName("p")] int Platform, [property: JsonPropertyName("c")] string? Cover,
    [property: JsonPropertyName("a")] string? AltCover, [property: JsonPropertyName("b")] string? Publisher,
    [property: JsonPropertyName("r")] string? Released, [property: JsonPropertyName("u")] string? Page);

public sealed record CatalogFile([property: JsonPropertyName("version")] string Version, [property: JsonPropertyName("games")] List<CatalogEntry> Games);

[JsonSerializable(typeof(CatalogFile))]
internal sealed partial class CatalogJson : JsonSerializerContext;

/// <summary>Biblioteca local: catálogo oficial, juegos propios, ediciones y favoritos.</summary>
public sealed class GameLibrary(Database db)
{
    private readonly Lock _gate = new();
    /// <summary>Evita que una lectura completa, empezada antes, pise un cambio recién hecho.</summary>
    private readonly Lock _reading = new();
    private Dictionary<string, Game> _games = [];
    private Game[] _sorted = [];

    public event Action? Changed;
    public event Action? FavoritesChanged;
    /// <summary>Cambia con cada favorito nuevo o quitado; el móvil lo usa para saber si debe sincronizar.</summary>
    public int FavoritesRevision { get; private set; }
    /// <summary>Los favoritos cambiaron directamente en la base de datos.</summary>
    public void NotifyFavorites() { FavoritesRevision++; FavoritesChanged?.Invoke(); }
    public int Count => _sorted.Length;
    /// <summary>Cambia cada vez que se releen los juegos.</summary>
    public int Revision { get; private set; }
    /// <summary>False mientras se lee por primera vez, en segundo plano, al arrancar.</summary>
    public bool Loaded { get; private set; }

    /// <summary>Importa el catálogo inicial si es más reciente que el guardado y carga la biblioteca.</summary>
    public void Load(string? seedFile = null)
    {
        if (seedFile is not null && File.Exists(seedFile)) ImportSeed(seedFile);
        ForgetOtherDescriptions();
        Reload();
    }

    /// <summary>Al cambiar el idioma de la app.</summary>
    public void UseLanguage()
    {
        if (ForgetOtherDescriptions() && Loaded) Reload();
    }

    /// <summary>Las descripciones de Nintendo se guardan en un solo idioma: si es otro, se borran y se vuelven a pedir al mostrar cada juego. Las escritas por el usuario no se tocan.</summary>
    private bool ForgetOtherDescriptions()
    {
        var language = Infrastructure.Lang.English ? "en" : "es";
        using var c = db.Open();
        using (var cmd = Database.Command(c, "SELECT value FROM meta WHERE key='description_language'"))
            if ((cmd.ExecuteScalar() as string ?? "es") == language) return false;
        using var tx = c.BeginTransaction();
        foreach (var sql in new[] { "UPDATE games SET description=NULL WHERE custom=0 AND description IS NOT NULL", "INSERT INTO meta VALUES('description_language',$l) ON CONFLICT(key) DO UPDATE SET value=excluded.value" })
        {
            using var cmd = Database.Command(c, sql, ("$l", language));
            cmd.Transaction = tx;
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }

    public Game? Find(string? id)
    {
        lock (_gate) return id is not null && _games.TryGetValue(id, out var g) ? g : null;
    }

    public IReadOnlyList<Game> Query(string? text, LibraryFilter filter, LibrarySort sort)
    {
        Game[] all;
        lock (_gate) all = _sorted;
        IEnumerable<Game> q = filter switch
        {
            LibraryFilter.Switch2 => all.Where(g => g.Platform == GamePlatform.Switch2),
            LibraryFilter.Switch => all.Where(g => g.Platform == GamePlatform.Switch),
            LibraryFilter.Favorites => all.Where(g => g.IsFavorite),
            LibraryFilter.Custom => all.Where(g => g.IsCustom),
            LibraryFilter.Recent => FromHistory("MAX(started_utc) DESC"),
            LibraryFilter.MostUsed => FromHistory("SUM(seconds) DESC"),
            LibraryFilter.NewReleases => ByRelease(all, DateTime.Today.AddDays(-90), DateTime.Today).Reverse(),
            LibraryFilter.Upcoming => ByRelease(all, DateTime.Today.AddDays(1), DateTime.MaxValue),
            _ => all
        };
        var key = TextKey.Normalize(text ?? "");
        if (key.Length > 0)
        {
            var words = key.Split(' ');
            // Primero los títulos que empiezan por lo escrito; dentro de cada grupo se conserva el orden.
            return [.. q.Where(g => Array.TrueForAll(words, w => g.SearchKey.Contains(w, StringComparison.Ordinal)))
                        .OrderBy(g => g.SearchKey == key ? 0 : g.SearchKey.StartsWith(key, StringComparison.Ordinal) ? 1 : g.SearchKey.Contains(key, StringComparison.Ordinal) ? 2 : 3)];
        }
        if (filter is LibraryFilter.Recent or LibraryFilter.MostUsed or LibraryFilter.NewReleases or LibraryFilter.Upcoming) return [.. q];
        return sort switch
        {
            LibrarySort.TitleDescending => [.. q.Reverse()],
            LibrarySort.Newest => [.. q.OrderByDescending(g => g.Released, StringComparer.Ordinal)],
            _ => [.. q]
        };
    }

    /// <summary>De la fecha más antigua a la más reciente. Las fechas ISO se ordenan como texto.</summary>
    private static IEnumerable<Game> ByRelease(Game[] all, DateTime from, DateTime to)
    {
        var (first, last) = (from.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), to.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        return all.Where(g => g.Released is { } r && string.CompareOrdinal(r, first) >= 0 && string.CompareOrdinal(r, last) <= 0).OrderBy(g => g.Released, StringComparer.Ordinal);
    }

    private List<Game> FromHistory(string order)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, $"SELECT game_id FROM sessions GROUP BY game_id ORDER BY {order} LIMIT 200");
        using var r = cmd.ExecuteReader();
        var list = new List<Game>();
        while (r.Read()) if (Find(r.GetString(0)) is { } g) list.Add(g);
        return list;
    }

    public void SetFavorite(Game game, bool favorite)
    {
        SaveFavorite(game, favorite, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        FavoritesRevision++;
        FavoritesChanged?.Invoke();
    }

    private void SaveFavorite(Game game, bool favorite, long at)
    {
        using (var c = db.Open()) Database.Execute(c, "UPDATE games SET favorite=$f, favorite_at=$at WHERE id=$id", ("$f", favorite ? 1 : 0), ("$at", at), ("$id", game.Id));
        lock (_reading) { game.IsFavorite = favorite; if (Find(game.Id) is { } now) now.IsFavorite = favorite; }
    }

    /// <summary>Une los favoritos del móvil con los del PC: en cada juego gana el último cambio. Devuelve el resultado completo.</summary>
    public IReadOnlyList<FavoriteMark> SyncFavorites(IEnumerable<FavoriteMark> remote)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var mine = Favorites();
        var changed = false;
        foreach (var r in remote)
        {
            if (Find(r.Id) is not { } game) continue; // Un juego propio del móvil no existe aquí.
            var at = Math.Max(1, now - Math.Max(0, r.AgoMs));
            var known = mine.TryGetValue(r.Id, out var m) ? m : (Favorite: false, At: 0L);
            if (at <= known.At && known.At <= now || r.Favorite == known.Favorite) continue; // Una fecha futura la puso un reloj adelantado.
            SaveFavorite(game, r.Favorite, at);
            mine[r.Id] = (r.Favorite, at);
            changed = true;
        }
        if (changed) { FavoritesRevision++; FavoritesChanged?.Invoke(); }
        return [.. mine.Select(p => new FavoriteMark(p.Key, p.Value.Favorite, Math.Max(0, now - p.Value.At)))];
    }

    private Dictionary<string, (bool Favorite, long At)> Favorites()
    {
        var list = new Dictionary<string, (bool, long)>();
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT id, favorite, favorite_at FROM games WHERE favorite=1 OR favorite_at>0");
        using var r = cmd.ExecuteReader();
        while (r.Read()) list[r.GetString(0)] = (r.GetBoolean(1), r.GetInt64(2));
        return list;
    }

    public Game AddCustom(string title, GamePlatform platform, string? cover, string? description)
    {
        var id = "c:" + Guid.NewGuid().ToString("N");
        using (var c = db.Open())
            Database.Execute(c, "INSERT INTO games(id,title,platform,cover,description,custom) VALUES($id,$t,$p,$c,$d,1)",
                ("$id", id), ("$t", title.Trim()), ("$p", (int)platform), ("$c", NullIfEmpty(cover)), ("$d", NullIfEmpty(description)));
        Reload(id);
        return Find(id)!;
    }

    public void Edit(Game game, string title, GamePlatform platform, string? cover, string? description)
    {
        using (var c = db.Open())
        {
            var set = game.IsCustom
                ? "title=$t, platform=$p, cover=$c, description=$d"
                // En los juegos del catálogo solo se guarda lo que difiere del original. Portada o descripción vacías = quitadas a propósito.
                : "user_title=NULLIF($t,title), user_platform=NULLIF($p,platform), user_cover=CASE WHEN $c IS NULL AND cover IS NOT NULL THEN '' ELSE NULLIF($c,cover) END, user_description=CASE WHEN $d IS NULL AND description IS NOT NULL THEN '' ELSE NULLIF($d,description) END";
            Database.Execute(c, $"UPDATE games SET {set} WHERE id=$id", ("$id", game.Id), ("$t", title.Trim()),
                ("$p", (int)platform), ("$c", NullIfEmpty(cover)), ("$d", NullIfEmpty(description)));
        }
        Reload(game.Id);
    }

    public void RestoreOriginal(Game game)
    {
        using (var c = db.Open())
            Database.Execute(c, "UPDATE games SET user_title=NULL,user_platform=NULL,user_cover=NULL,user_description=NULL WHERE id=$id", ("$id", game.Id));
        Reload(game.Id);
    }

    /// <summary>Elimina un juego personalizado. El historial conserva su nombre y portada.</summary>
    public void DeleteCustom(Game game)
    {
        if (!game.IsCustom) throw new InvalidOperationException(Tr("Solo se pueden eliminar los juegos personalizados."));
        using (var c = db.Open()) Database.Execute(c, "DELETE FROM games WHERE id=$id AND custom=1", ("$id", game.Id));
        Reload(game.Id);
    }

    public void SaveDescription(Game game, string description)
    {
        game.Description = description;
        using var c = db.Open();
        Database.Execute(c, "UPDATE games SET description=$d WHERE id=$id", ("$d", description), ("$id", game.Id));
    }

    /// <summary>Añade o actualiza entradas del catálogo sin tocar favoritos, ediciones ni juegos propios.</summary>
    public (int Added, int Total) Import(IReadOnlyCollection<CatalogEntry> entries, string version)
    {
        if (entries.Count == 0) return (0, 0); // Sin novedades no hay nada que releer.
        var before = CountRows();
        using (var c = db.Open())
        using (var tx = c.BeginTransaction())
        {
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO games(id,title,platform,cover,alt_cover,publisher,released,page) VALUES($i,$t,$p,$c,$a,$b,$r,$u)
                ON CONFLICT(id) DO UPDATE SET title=excluded.title, platform=excluded.platform, cover=excluded.cover,
                    alt_cover=excluded.alt_cover, publisher=excluded.publisher, released=excluded.released, page=excluded.page
                """;
            var p = new[] { "$i", "$t", "$p", "$c", "$a", "$b", "$r", "$u" }.Select(n => cmd.Parameters.Add(n, n == "$p" ? SqliteType.Integer : SqliteType.Text)).ToArray();
            foreach (var e in entries)
            {
                object?[] values = ["n:" + e.Id, e.Title, e.Platform, e.Cover, e.AltCover, e.Publisher, e.Released, e.Page];
                for (var i = 0; i < p.Length; i++) p[i].Value = values[i] ?? DBNull.Value;
                cmd.ExecuteNonQuery();
            }
            using var meta = Database.Command(c, "INSERT INTO meta VALUES('catalog_version',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$v", version));
            meta.Transaction = tx;
            meta.ExecuteNonQuery();
            tx.Commit();
        }
        Reload();
        return (CountRows() - before, entries.Count);
    }

    /// <summary>Día al que corresponden los datos guardados.</summary>
    public DateTime CatalogDate()
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT value FROM meta WHERE key='catalog_version'");
        return DateTime.TryParse(cmd.ExecuteScalar() as string, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : new DateTime(2017, 1, 1);
    }

    private void ImportSeed(string file)
    {
        using (var c = db.Open())
        using (var cmd = Database.Command(c, "SELECT value FROM meta WHERE key='catalog_version'"))
        {
            var current = cmd.ExecuteScalar() as string;
            var seedDate = File.GetLastWriteTimeUtc(file).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            // Las versiones son fechas ISO: el orden alfabético es el cronológico.
            if (current is not null && string.CompareOrdinal(current, seedDate) >= 0) return;
        }
        using var stream = new GZipStream(File.OpenRead(file), CompressionMode.Decompress);
        var seed = JsonSerializer.Deserialize(stream, CatalogJson.Default.CatalogFile) ?? throw new InvalidDataException("Catálogo inicial vacío.");
        using (var c = db.Open())
        using (var cmd = Database.Command(c, "SELECT value FROM meta WHERE key='catalog_version'"))
            if (cmd.ExecuteScalar() is string v && string.CompareOrdinal(v, seed.Version) >= 0) return;
        var (added, total) = Import(seed.Games, seed.Version);
        Log.Info($"Catálogo inicial {seed.Version}: {total} juegos, {added} nuevos");
    }

    private int CountRows()
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT COUNT(*) FROM games");
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    private const string Columns = """
        SELECT id, COALESCE(user_title,title), COALESCE(user_platform,platform), NULLIF(COALESCE(user_cover,cover),''), CASE WHEN user_cover='' THEN NULL ELSE alt_cover END, publisher,
               released, COALESCE(user_description,description), custom, favorite,
               user_title IS NOT NULL OR user_platform IS NOT NULL OR user_cover IS NOT NULL OR user_description IS NOT NULL
        FROM games
        """;
    private static readonly Comparison<Game> ByTitle = (a, b) => string.CompareOrdinal(a.SearchKey, b.SearchKey) is not 0 and var order ? order : string.CompareOrdinal(a.Id, b.Id);

    private static Game Read(SqliteDataReader r)
    {
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return new Game
        {
            Id = r.GetString(0), Title = r.GetString(1), Platform = (GamePlatform)r.GetInt32(2), CoverUrl = S(3), AltCoverUrl = S(4),
            // Editoras y fechas se repiten mucho: se guarda una sola copia de cada texto.
            Publisher = S(5) is { } p ? string.Intern(p) : null, Released = S(6) is { } d ? string.Intern(d) : null, Description = S(7),
            IsCustom = r.GetBoolean(8), IsFavorite = r.GetBoolean(9), IsEdited = r.GetBoolean(10)
        };
    }

    private void Reload()
    {
        lock (_reading)
        {
            var games = new Dictionary<string, Game>(22000);
            using (var c = db.Open())
            using (var cmd = Database.Command(c, Columns))
            using (var r = cmd.ExecuteReader())
                while (r.Read()) { var g = Read(r); games[g.Id] = g; }
            var sorted = games.Values.ToArray();
            Array.Sort(sorted, ByTitle);
            lock (_gate) (_games, _sorted) = (games, sorted);
        }
        Loaded = true;
        Revision++;
        Changed?.Invoke();
    }

    /// <summary>Tras cambiar un solo juego no hace falta volver a leer los 20.000.</summary>
    private void Reload(string id)
    {
        lock (_reading) Replace(id);
        Revision++;
        Changed?.Invoke();
    }

    private void Replace(string id)
    {
        Game? game = null;
        using (var c = db.Open())
        using (var cmd = Database.Command(c, Columns + " WHERE id=$id", ("$id", id)))
        using (var r = cmd.ExecuteReader())
            if (r.Read()) game = Read(r);
        lock (_gate)
        {
            // Lista nueva: quien esté recorriendo la anterior no se ve afectado.
            var sorted = new List<Game>(_sorted.Length + 1);
            foreach (var g in _sorted) if (g.Id != id) sorted.Add(g);
            _games.Remove(id);
            if (game is not null)
            {
                _games[id] = game;
                var at = sorted.BinarySearch(game, Comparer<Game>.Create(ByTitle));
                sorted.Insert(at < 0 ? ~at : at, game);
            }
            _sorted = [.. sorted];
        }
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
