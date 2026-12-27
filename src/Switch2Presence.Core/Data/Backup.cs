using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Core.Data;

public sealed record BackupGame(string Id, string Title, int Platform, string? Cover, string? AltCover, string? Publisher, string? Released, string? Page, string? Description, bool Custom,
    bool Favorite, long FavoriteAt, string? UserTitle, int? UserPlatform, string? UserCover, string? UserDescription);
public sealed record BackupSession(string? Uid, string GameId, string Title, int Platform, string? Cover, long Started, long Ended, long Seconds);
public sealed record BackupFile(string App, int Format, DateTime CreatedUtc, AppSettings? Settings, List<BackupGame> Games, List<BackupSession> Sessions, List<GameCard>? Cards = null, List<PersonalItem>? Personal = null);
public readonly record struct BackupResult(int Sessions, int Games);

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(BackupFile))]
internal sealed partial class BackupJson : JsonSerializerContext;

/// <summary>Copia de lo que es del usuario: historial, fichas, ajustes, favoritos, juegos propios y ediciones. El catálogo no hace falta y la cuenta de Discord nunca se incluye.</summary>
public static class Backup
{
    private const string App = "LinkPulse";
    private const int Format = 1;
    private const long MaxSize = 200L << 20;

    /// <summary>Solo valen en el equipo donde se guardaron.</summary>
    private static readonly HashSet<string> Local =
    [
        nameof(AppSettings.RemoteDevices), nameof(AppSettings.RemoteEnabled), nameof(AppSettings.RemotePort), nameof(AppSettings.CaptureDevicePath), nameof(AppSettings.ViewerInput), nameof(AppSettings.ViewerOutput),
        nameof(AppSettings.ViewerFormat), nameof(AppSettings.Window), nameof(AppSettings.WindowMaximized), nameof(AppSettings.MiniWindow), nameof(AppSettings.CapturesFolder), nameof(AppSettings.LastUpdateCheckUtc), nameof(AppSettings.LatestVersion), nameof(AppSettings.DismissedVersion),
        nameof(AppSettings.LastCatalogUpdateUtc), nameof(AppSettings.LastFullCatalogUtc), nameof(AppSettings.KeepAllCovers), nameof(AppSettings.CoverCacheLimitMb)
    ];

    public static void Export(Database db, AppSettings settings, string file)
    {
        var shared = new AppSettings();
        Copy(settings, shared);
        using var c = db.Open();
        var games = Read(c, """
            SELECT id,title,platform,cover,alt_cover,publisher,released,page,description,custom,favorite,favorite_at,user_title,user_platform,user_cover,user_description FROM games
            WHERE custom=1 OR favorite=1 OR favorite_at>0 OR user_title IS NOT NULL OR user_platform IS NOT NULL OR user_cover IS NOT NULL OR user_description IS NOT NULL ORDER BY id
            """, r => new BackupGame(r.GetString(0), r.GetString(1), r.GetInt32(2), S(r, 3), S(r, 4), S(r, 5), S(r, 6), S(r, 7), S(r, 8), r.GetBoolean(9), r.GetBoolean(10), r.GetInt64(11), S(r, 12), r.IsDBNull(13) ? null : r.GetInt32(13), S(r, 14), S(r, 15)));
        var sessions = Read(c, "SELECT uid,game_id,title,platform,cover,started_utc,COALESCE(ended_utc,started_utc+seconds),seconds FROM sessions WHERE closed=1 ORDER BY started_utc",
            r => new BackupSession(S(r, 0), r.GetString(1), r.GetString(2), r.GetInt32(3), S(r, 4), r.GetInt64(5), r.GetInt64(6), r.GetInt64(7)));
        var cards = Read(c, HistoryRepository.CardColumns, HistoryRepository.ReadCard);
        var temp = file + ".tmp";
        using (var to = File.Create(temp)) JsonSerializer.Serialize(to, new BackupFile(App, Format, DateTime.UtcNow, shared, games, sessions, cards, PersonalStore.Read(c)), BackupJson.Default.BackupFile);
        File.Move(temp, file, overwrite: true);
    }

    /// <summary>Diez años: más tiempo seguido no cabe en una partida y desbordaría las sumas del historial.</summary>
    private const long MaxSeconds = 315_360_000;

    /// <summary>Lee y comprueba una copia sin cambiar nada.</summary>
    public static BackupFile Open(string file)
    {
        BackupFile? copy;
        try
        {
            using var from = File.OpenRead(file);
            if (from.Length > MaxSize) throw new InvalidDataException(Tr("Este archivo no es una copia de LinkPulse."));
            copy = JsonSerializer.Deserialize(from, BackupJson.Default.BackupFile);
        }
        catch (JsonException) { throw new InvalidDataException(Tr("Este archivo no es una copia de LinkPulse.")); }
        if (copy is not { App: App, Games: not null, Sessions: not null }) throw new InvalidDataException(Tr("Este archivo no es una copia de LinkPulse."));
        if (copy.Format > Format) throw new InvalidDataException(Tr("La copia es de una versión más nueva. Actualiza LinkPulse y vuelve a intentarlo."));
        if (copy.Games.Any(g => g is null || string.IsNullOrEmpty(g.Id) || string.IsNullOrWhiteSpace(g.Title) || g.Platform is < 1 or > 2) ||
            copy.Games.Any(g => g.UserPlatform is < 1 or > 2 || g.UserTitle is { } t && string.IsNullOrWhiteSpace(t)) || copy.Sessions.Sum(s => (decimal)(s?.Seconds ?? 0)) > MaxSeconds * 100m ||
            copy.Sessions.Any(s => s is null || s.GameId is not { Length: > 0 and <= 80 } || s.Title is null || s.Platform is < 1 or > 2 || s.Started < 0 || s.Seconds is < 0 or > MaxSeconds || s.Ended < s.Started || s.Ended > 253402300799) ||
            copy.Cards?.Any(x => x is null || x.GameId is not { Length: > 0 and <= 80 } || string.IsNullOrWhiteSpace(x.Title) || (int)x.Platform is < 1 or > 2 || !Enum.IsDefined(x.State) || x.Rating is < 0 or > 5 || x.Note is not { Length: <= GameCard.MaxNote }) == true)
            throw new InvalidDataException(Tr("La copia está dañada."));
        return copy;
    }

    /// <summary>Las copias anteriores a la 1.12 no lo llevan: se deduce igual que al actualizar, para que la misma partida no se repita al sincronizar.</summary>
    private static string? Uid(BackupSession s) => s.Uid is { Length: >= 8 and <= 64 } u ? u : s.GameId.Length <= 48 ? $"pc-{s.GameId}-{s.Started}" : null;
    private static string Short(string title) => title.Length <= 200 ? title : title[..200];

    /// <summary>Añade lo que falte sin borrar nada: importar dos veces la misma copia no duplica partidas. Los ajustes sí se sustituyen.</summary>
    public static BackupResult Import(BackupFile copy, Database db, SettingsStore settings)
    {
        int sessions = 0, games = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using (var c = db.Open())
        using (var tx = c.BeginTransaction())
        {
            int Run(string sql, params (string, object?)[] args) { using var cmd = Database.Command(c, sql, args); cmd.Transaction = tx; return cmd.ExecuteNonQuery(); }
            foreach (var g in copy.Games)
            {
                games += Run("INSERT OR IGNORE INTO games(id,title,platform,cover,alt_cover,publisher,released,page,description,custom) VALUES($id,$t,$p,$c,$a,$b,$r,$u,$d,$k)",
                    ("$id", g.Id), ("$t", g.Title), ("$p", g.Platform), ("$c", g.Cover), ("$a", g.AltCover), ("$b", g.Publisher), ("$r", g.Released), ("$u", g.Page), ("$d", g.Description), ("$k", g.Custom ? 1 : 0));
                Run("UPDATE games SET favorite=$f, favorite_at=$at WHERE id=$id AND ($at>favorite_at OR favorite_at=0 AND $f=1)", ("$f", g.Favorite ? 1 : 0), ("$at", Math.Clamp(g.FavoriteAt, 0, now)), ("$id", g.Id));
                Run("UPDATE games SET user_title=COALESCE(user_title,$t), user_platform=COALESCE(user_platform,$p), user_cover=COALESCE(user_cover,$c), user_description=COALESCE(user_description,$d) WHERE id=$id AND custom=0",
                    ("$t", g.UserTitle), ("$p", g.UserPlatform), ("$c", g.UserCover), ("$d", g.UserDescription), ("$id", g.Id));
            }
            foreach (var s in copy.Sessions)
                sessions += Run("INSERT OR IGNORE INTO sessions(uid,game_id,title,platform,cover,started_utc,ended_utc,seconds,closed) SELECT $u,$g,$t,$p,$c,$s,$e,$n,1 WHERE NOT EXISTS(SELECT 1 FROM sessions WHERE game_id=$g AND started_utc=$s)",
                    ("$u", Uid(s)), ("$g", s.GameId), ("$t", Short(s.Title)), ("$p", s.Platform), ("$c", s.Cover), ("$s", s.Started), ("$e", s.Ended), ("$n", s.Seconds));
            foreach (var x in copy.Cards ?? [])
            {
                using var known = Database.Command(c, "SELECT at FROM cards WHERE game_id=$g", ("$g", x.GameId));
                known.Transaction = tx;
                var when = Math.Clamp(x.At, 1, now);
                if (known.ExecuteScalar() is long at && at >= when) continue; // Gana la más reciente.
                HistoryRepository.Write(c, tx, x with { At = when, Title = Short(x.Title) });
            }
            var mine = PersonalStore.Read(c).ToDictionary(i => (i.Kind, i.Id));
            foreach (var i in (copy.Personal ?? []).Where(PersonalStore.IsValid).Select(i => i with { At = Math.Clamp(i.At, 1, now) }).GroupBy(i => (i.Kind, i.Id)).Select(g => g.MaxBy(i => i.At)!).Take(PersonalStore.MaxItems))
                if (PersonalStore.Replaces(mine.GetValueOrDefault((i.Kind, i.Id)), i, now)) PersonalStore.Write(c, tx, i);
            tx.Commit();
        }
        if (copy.Settings is { } from) settings.Update(s => { Copy(from, s); SettingsStore.Clean(s); });
        return new(sessions, games);
    }

    private static void Copy(AppSettings from, AppSettings to)
    {
        foreach (var p in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p is { CanWrite: true, CanRead: true } && !Local.Contains(p.Name)) p.SetValue(to, p.GetValue(from));
    }

    private static string? S(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static List<T> Read<T>(SqliteConnection c, string sql, Func<SqliteDataReader, T> row)
    {
        using var cmd = Database.Command(c, sql);
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(row(r));
        return list;
    }
}
