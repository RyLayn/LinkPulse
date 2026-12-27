using Microsoft.Data.Sqlite;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Library;

namespace Switch2Presence.Core.Sessions;

public enum CardState { None, Pending, Playing, Finished, Dropped }

/// <summary>Lo que el usuario apunta de un juego. Guarda copia de nombre y portada, como las sesiones, porque el juego puede venir de otro equipo.</summary>
/// <param name="Rating">De 1 a 5; 0 = sin nota.</param>
/// <param name="At">Último cambio (ms Unix): entre dos equipos gana el más reciente.</param>
public sealed record GameCard(string GameId, string Title, GamePlatform Platform, string? CoverUrl, CardState State, int Rating, string Note, long At = 0)
{
    public const int MaxNote = 500;
    public bool IsEmpty => State == CardState.None && Rating == 0 && Note.Length == 0;
    public bool SaysSame(GameCard o) => (State, Rating, Note) == (o.State, o.Rating, o.Note);
    public static string Label(CardState s) => s switch { CardState.Pending => Tr("Pendiente"), CardState.Playing => Tr("Jugando"), CardState.Finished => Tr("Terminado"), CardState.Dropped => Tr("Abandonado"), _ => Tr("Sin marcar") };
}

/// <summary>Lo jugado a un juego, contando este PC y los móviles.</summary>
public sealed record GameStats(int Sessions, TimeSpan Total, DateTimeOffset? First, DateTimeOffset? Last);

/// <summary>Cambios posteriores a un número de revisión. Con <see cref="More"/>, quedan más por pedir desde <see cref="Revision"/>.</summary>
public sealed record HistoryChanges(long Revision, bool More, IReadOnlyList<SessionRecord> Sessions, IReadOnlyList<string> Deleted, IReadOnlyList<GameCard> Cards);

public sealed partial class HistoryRepository
{
    /// <summary>Distingue esta base de datos de la de otro PC: el móvil sabe así si debe empezar de cero.</summary>
    public string StoreId { get { using var c = db.Open(); using var cmd = Database.Command(c, "SELECT store FROM sync"); return (string)cmd.ExecuteScalar()!; } }

    /// <summary>Crece con cada sesión cerrada, borrada o recibida y con cada ficha guardada.</summary>
    public long Revision { get { using var c = db.Open(); using var cmd = Database.Command(c, "SELECT rev FROM sync"); return (long)cmd.ExecuteScalar()!; } }

    public HistoryChanges ChangesSince(long since, int limit = 200)
    {
        using var c = db.Open();
        using var tx = c.BeginTransaction(deferred: true); // Las cuatro lecturas ven los mismos datos.
        T Run<T>(string sql, Func<SqliteDataReader, T> read, params (string, object?)[] args)
        {
            using var cmd = Database.Command(c, sql, args);
            cmd.Transaction = tx;
            using var r = cmd.ExecuteReader();
            return read(r);
        }
        var now = Run("SELECT rev FROM sync", r => { r.Read(); return r.GetInt64(0); });
        if (since > now || since < 0) since = 0;
        var (count, last) = Run("""
            SELECT COUNT(*), COALESCE(MAX(rev),0) FROM (
                SELECT rev FROM sessions WHERE closed=1 AND rev>$s UNION ALL SELECT rev FROM deleted WHERE rev>$s UNION ALL SELECT rev FROM cards WHERE rev>$s ORDER BY rev LIMIT $l)
            """, r => { r.Read(); return (r.GetInt32(0), r.GetInt64(1)); }, ("$s", since), ("$l", limit));
        var more = count == limit && last < now;
        var to = more ? last : now;
        (string, object?)[] range = [("$s", since), ("$t", to)];
        return new(to, more,
            Run(SessionColumns + " WHERE closed=1 AND rev>$s AND rev<=$t ORDER BY rev", ReadAll(ReadSession), range),
            Run("SELECT uid FROM deleted WHERE rev>$s AND rev<=$t ORDER BY rev", ReadAll(r => r.GetString(0)), range),
            Run(CardColumns + " WHERE rev>$s AND rev<=$t ORDER BY rev", ReadAll(ReadCard), range));
    }

    /// <summary>Une lo que trae un móvil: borrados, sesiones y fichas.</summary>
    /// <returns>Cuántas cosas cambiaron aquí.</returns>
    public int Merge(IEnumerable<string> deleted, IEnumerable<RemoteSession> sessions, IEnumerable<GameCard> cards)
    {
        var changed = 0;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        using (var c = db.Open())
        using (var tx = c.BeginTransaction())
        {
            foreach (var uid in deleted)
            {
                if (Run(c, tx, "DELETE FROM sessions WHERE uid=$u AND closed=1", ("$u", uid)) is > 0 and var n) { changed += n; continue; }
                // Aún no ha llegado aquí: se apunta, para que otro móvil no la traiga de vuelta.
                if (Run(c, tx, "INSERT OR IGNORE INTO deleted(uid,rev) SELECT $u,rev+1 FROM sync WHERE NOT EXISTS(SELECT 1 FROM sessions WHERE uid=$u)", ("$u", uid)) > 0) Run(c, tx, "UPDATE sync SET rev=rev+1");
            }
            foreach (var s in sessions) changed += Insert(c, tx, s);
            foreach (var card in cards)
            {
                using var known = Database.Command(c, CardColumns + " WHERE game_id=$g", ("$g", card.GameId));
                known.Transaction = tx;
                GameCard? mine;
                using (var r = known.ExecuteReader()) mine = r.Read() ? ReadCard(r) : null;
                // Una fecha futura la puso un reloj adelantado: no debe bloquear los cambios siguientes.
                if (mine is not null && (card.At <= mine.At && mine.At <= now || card.SaysSame(mine))) continue;
                Write(c, tx, card);
                if (mine is not null || !card.IsEmpty) changed++;
            }
            tx.Commit();
        }
        if (changed > 0) Changed?.Invoke();
        return changed;
    }

    /// <summary>Una sesión borrada aquí no vuelve porque el móvil aún la tenga por enviar.</summary>
    private static int Insert(SqliteConnection c, SqliteTransaction tx, RemoteSession s) => Run(c, tx, """
        INSERT OR IGNORE INTO sessions(uid,game_id,title,platform,cover,started_utc,ended_utc,seconds,closed) SELECT $u,$g,$t,$p,$c,$s,$e,$n,1 WHERE NOT EXISTS(SELECT 1 FROM deleted WHERE uid=$u)
        """, ("$u", s.Uid), ("$g", s.Game.Id), ("$t", s.Game.Title), ("$p", (int)s.Game.Platform), ("$c", s.Game.CoverUrl),
        ("$s", s.Started.ToUnixTimeSeconds()), ("$e", s.Ended.ToUnixTimeSeconds()), ("$n", (long)s.Duration.TotalSeconds));

    public IReadOnlyList<GameCard> Cards()
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, CardColumns + " WHERE state<>0 OR rating<>0 OR note<>''");
        using var r = cmd.ExecuteReader();
        return ReadAll(ReadCard)(r);
    }

    public GameCard? Card(string gameId)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, CardColumns + " WHERE game_id=$g", ("$g", gameId));
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadCard(r) : null;
    }

    /// <summary>Guarda la ficha con la hora de ahora. Una ficha vacía también se guarda: así se vacía en los demás equipos.</summary>
    public void SaveCard(GameCard card)
    {
        if (Card(card.GameId) is var known && (known is null ? card.IsEmpty : card.SaysSame(known))) return;
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var at = known is not null && known.At <= now ? Math.Max(now, known.At + 1) : now;
        using (var c = db.Open())
        using (var tx = c.BeginTransaction()) { Write(c, tx, card with { At = at }); tx.Commit(); }
        Changed?.Invoke();
    }

    /// <summary>Las últimas sesiones de un juego.</summary>
    public IReadOnlyList<SessionRecord> SessionsOf(string gameId, int limit)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, SessionColumns + " WHERE closed=1 AND game_id=$g ORDER BY started_utc DESC, id DESC LIMIT $l", ("$g", gameId), ("$l", limit));
        using var r = cmd.ExecuteReader();
        return ReadAll(ReadSession)(r);
    }

    /// <summary>Días seguidos con partida, contando hasta hoy o, si hoy aún no se ha jugado, hasta ayer.</summary>
    public int Streak()
    {
        var days = Days(366);
        var last = days.Count - 1;
        if (days[last] == TimeSpan.Zero) last--;
        var n = 0;
        while (last - n >= 0 && days[last - n] > TimeSpan.Zero) n++;
        return n;
    }

    public GameStats StatsFor(string gameId)
    {
        using var c = db.Open();
        using var cmd = Database.Command(c, "SELECT COUNT(*),COALESCE(SUM(seconds),0),MIN(started_utc),MAX(started_utc) FROM sessions WHERE closed=1 AND game_id=$g", ("$g", gameId));
        using var r = cmd.ExecuteReader();
        r.Read();
        DateTimeOffset? At(int i) => r.IsDBNull(i) ? null : DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(i));
        return new(r.GetInt32(0), TimeSpan.FromSeconds(r.GetInt64(1)), At(2), At(3));
    }

    internal static void Write(SqliteConnection c, SqliteTransaction tx, GameCard x) => Run(c, tx, """
        INSERT INTO cards(game_id,title,platform,cover,state,rating,note,at) VALUES($g,$t,$p,$c,$s,$r,$n,$a)
        ON CONFLICT(game_id) DO UPDATE SET title=excluded.title, platform=excluded.platform, cover=excluded.cover, state=excluded.state, rating=excluded.rating, note=excluded.note, at=excluded.at
        """, ("$g", x.GameId), ("$t", x.Title), ("$p", (int)x.Platform), ("$c", x.CoverUrl), ("$s", (int)x.State), ("$r", x.Rating), ("$n", x.Note), ("$a", x.At));

    private static int Run(SqliteConnection c, SqliteTransaction tx, string sql, params (string, object?)[] args)
    {
        using var cmd = Database.Command(c, sql, args);
        cmd.Transaction = tx;
        return cmd.ExecuteNonQuery();
    }

    private const string SessionColumns = "SELECT id,game_id,title,platform,cover,started_utc,ended_utc,seconds,uid FROM sessions";
    internal const string CardColumns = "SELECT game_id,title,platform,cover,state,rating,note,at FROM cards";
    private static string? Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    private static SessionRecord ReadSession(SqliteDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetString(2), (GamePlatform)r.GetInt32(3), Text(r, 4),
        DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(5)), DateTimeOffset.FromUnixTimeSeconds(r.IsDBNull(6) ? r.GetInt64(5) + r.GetInt64(7) : r.GetInt64(6)), TimeSpan.FromSeconds(r.GetInt64(7)), Text(r, 8));
    internal static GameCard ReadCard(SqliteDataReader r) => new(r.GetString(0), r.GetString(1), (GamePlatform)r.GetInt32(2), Text(r, 3), (CardState)r.GetInt32(4), r.GetInt32(5), r.GetString(6), r.GetInt64(7));
    private static Func<SqliteDataReader, List<T>> ReadAll<T>(Func<SqliteDataReader, T> one) => r => { var list = new List<T>(); while (r.Read()) list.Add(one(r)); return list; };
}
