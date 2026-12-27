using Switch2Presence.Core.Data;
using Switch2Presence.Core.Library;

namespace Switch2Presence.Core.Sessions;

public sealed record SessionRecord(long Id, string GameId, string Title, GamePlatform Platform, string? CoverUrl, DateTimeOffset Started, DateTimeOffset Ended, TimeSpan Duration, string? Uid = null);
/// <summary>Sesión registrada por el móvil mientras el PC estaba apagado.</summary>
public sealed record RemoteSession(string Uid, Game Game, DateTimeOffset Started, DateTimeOffset Ended, TimeSpan Duration);
public sealed record GameTotal(string GameId, string Title, string? CoverUrl, int Sessions, TimeSpan Total, DateTimeOffset LastPlayed);
public sealed record HistorySummary(int Sessions, int Games, TimeSpan Total, TimeSpan LastSevenDays, TimeSpan Longest);

/// <summary>Historial de sesiones. Guarda copia de nombre y portada para que no dependa de la biblioteca.</summary>
public sealed class HistoryRepository(Database db)
{
    /// <summary>Se borraron sesiones o llegaron del móvil.</summary>
    public event Action? Changed;

    public void NotifyChanged() => Changed?.Invoke();

    public long Begin(Game g, DateTimeOffset start)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, "INSERT INTO sessions(game_id,title,platform,cover,started_utc,ended_utc) VALUES($g,$t,$p,$c,$s,$s) RETURNING id",
            ("$g", g.Id), ("$t", g.Title), ("$p", (int)g.Platform), ("$c", g.CoverUrl), ("$s", start.ToUnixTimeSeconds()));
        return (long)cmd.ExecuteScalar()!;
    }

    /// <summary>Guarda el progreso. Se llama cada minuto, así un corte de luz pierde como mucho ese minuto.</summary>
    public void Save(long id, DateTimeOffset end, TimeSpan duration, bool closed)
    {
        using var c = db.Open();
        Database.Execute(c, "UPDATE sessions SET ended_utc=MAX(started_utc,$e), seconds=$s, closed=$c WHERE id=$id",
            ("$e", end.ToUnixTimeSeconds()), ("$s", (long)duration.TotalSeconds), ("$c", closed ? 1 : 0), ("$id", id));
    }

    /// <summary>Cierra las sesiones que quedaron abiertas por un cierre inesperado, con el último progreso guardado.</summary>
    public int RecoverUnclosed()
    {
        using var c = db.Open();
        return Database.Execute(c, "UPDATE sessions SET closed=1 WHERE closed=0");
    }

    public IReadOnlyList<SessionRecord> Sessions(string? search = null, int limit = 500)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT id,game_id,title,platform,cover,started_utc,ended_utc,seconds,uid FROM sessions WHERE closed=1 ORDER BY started_utc DESC, id DESC");
        using var r = cmd.ExecuteReader();
        var words = TextKey.Normalize(search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var list = new List<SessionRecord>();
        while (r.Read() && list.Count < limit)
        {
            var title = r.GetString(2);
            if (words.Length > 0 && TextKey.Normalize(title) is var key && !words.All(key.Contains)) continue;
            list.Add(new(r.GetInt64(0), r.GetString(1), title, (GamePlatform)r.GetInt32(3), r.IsDBNull(4) ? null : r.GetString(4),
                DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5)), DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(6)), TimeSpan.FromSeconds(r.GetInt64(7)), r.IsDBNull(8) ? null : r.GetString(8)));
        }
        return list;
    }

    public IReadOnlyList<GameTotal> TopGames(int limit = 50)
    {
        using var c = db.Open();
        // Con MAX(), SQLite toma title y cover de la fila de la sesión más reciente.
        using var cmd = Database.Command(c, "SELECT game_id,title,cover,COUNT(*),SUM(seconds) s,MAX(started_utc) FROM sessions WHERE closed=1 GROUP BY game_id ORDER BY s DESC LIMIT $l", ("$l", limit));
        using var r = cmd.ExecuteReader();
        var list = new List<GameTotal>();
        while (r.Read())
            list.Add(new(r.GetString(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetInt32(3), TimeSpan.FromSeconds(r.GetInt64(4)), DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5))));
        return list;
    }

    /// <summary>Tiempo jugado en cada uno de los últimos días, el de hoy al final. Suman lo mismo que <see cref="HistorySummary.LastSevenDays"/>.</summary>
    public IReadOnlyList<TimeSpan> Days(int count = 7)
    {
        var first = DateTime.Today.AddDays(1 - count);
        var days = new TimeSpan[count];
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT started_utc,MAX(COALESCE(ended_utc,0),started_utc+seconds),seconds FROM sessions WHERE closed=1 AND MAX(COALESCE(ended_utc,0),started_utc+seconds) >= $f", ("$f", new DateTimeOffset(first).ToUnixTimeSeconds()));
        using var r = cmd.ExecuteReader();
        // Una partida que pasa de medianoche se reparte entre los días que duró.
        var edges = Enumerable.Range(0, count + 1).Select(i => new DateTimeOffset(first.AddDays(i)).ToUnixTimeSeconds()).ToArray();
        while (r.Read())
        {
            var (start, end, seconds) = (r.GetInt64(0), r.GetInt64(1), r.GetInt64(2));
            for (var i = 0; i < count; i++)
                if (Math.Min(end, edges[i + 1]) - Math.Max(start, edges[i]) is > 0 and var part) days[i] += TimeSpan.FromSeconds(Math.Round(seconds * ((double)part / (end - start))));
        }
        return days;
    }

    /// <summary>Partidas y tiempo de un juego, sin contar la que esté en marcha.</summary>
    public (int Sessions, TimeSpan Total) TotalFor(string gameId)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT COUNT(*),COALESCE(SUM(seconds),0) FROM sessions WHERE closed=1 AND game_id=$g", ("$g", gameId));
        using var r = cmd.ExecuteReader();
        r.Read();
        return (r.GetInt32(0), TimeSpan.FromSeconds(r.GetInt64(1)));
    }

    public HistorySummary Summary()
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, """
            SELECT COUNT(*), COUNT(DISTINCT game_id), COALESCE(SUM(seconds),0),
                   COALESCE(MAX(seconds),0)
            FROM sessions WHERE closed=1
            """);
        using var r = cmd.ExecuteReader();
        r.Read();
        return new(r.GetInt32(0), r.GetInt32(1), TimeSpan.FromSeconds(r.GetInt64(2)), Days().Aggregate(TimeSpan.Zero, (a, d) => a + d), TimeSpan.FromSeconds(r.GetInt64(3)));
    }

    /// <summary>Añade las sesiones del móvil. Las ya recibidas se ignoran.</summary>
    public int ImportRemote(IReadOnlyCollection<RemoteSession> items)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction();
        var added = 0;
        foreach (var s in items)
        {
            using var cmd = Database.Command(c, "INSERT OR IGNORE INTO sessions(uid,game_id,title,platform,cover,started_utc,ended_utc,seconds,closed) VALUES($u,$g,$t,$p,$c,$s,$e,$n,1)",
                ("$u", s.Uid), ("$g", s.Game.Id), ("$t", s.Game.Title), ("$p", (int)s.Game.Platform), ("$c", s.Game.CoverUrl),
                ("$s", s.Started.ToUnixTimeSeconds()), ("$e", s.Ended.ToUnixTimeSeconds()), ("$n", (long)s.Duration.TotalSeconds));
            cmd.Transaction = tx;
            added += cmd.ExecuteNonQuery();
        }
        tx.Commit();
        if (added > 0) Changed?.Invoke();
        return added;
    }

    public void Delete(long id)
    {
        using var c = db.Open();
        Database.Execute(c, "DELETE FROM sessions WHERE id=$id AND closed=1", ("$id", id));
        Changed?.Invoke();
    }
}
