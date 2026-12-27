using Microsoft.Data.Sqlite;

namespace Switch2Presence.Core.Data;

/// <summary>Base de datos SQLite local. Cada operación abre una conexión corta (hay agrupación de conexiones).</summary>
public sealed class Database
{
    private readonly string _connectionString;

    public Database(string file)
    {
        _connectionString = new SqliteConnectionStringBuilder { DataSource = file, ForeignKeys = false, DefaultTimeout = 15 }.ToString();
        using var c = Open();
        Execute(c, "PRAGMA journal_mode=WAL;");
        Migrate(c);
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        return c;
    }

    public static int Execute(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        using var cmd = Command(c, sql, args);
        return cmd.ExecuteNonQuery();
    }

    public static SqliteCommand Command(SqliteConnection c, string sql, params (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in args) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return cmd;
    }

    private static void Migrate(SqliteConnection c)
    {
        using var read = Command(c, "PRAGMA user_version;");
        var version = Convert.ToInt32(read.ExecuteScalar());
        if (version < 1) CreateTables(c);
        // uid identifica las sesiones recibidas del móvil, para no duplicarlas si las envía dos veces.
        if (version < 2) Execute(c, "BEGIN; ALTER TABLE sessions ADD COLUMN uid TEXT; CREATE UNIQUE INDEX ix_sessions_uid ON sessions(uid) WHERE uid IS NOT NULL; PRAGMA user_version=2; COMMIT;");
        // Momento del último cambio (ms Unix): al sincronizar con el móvil gana el más reciente.
        if (version < 3) Execute(c, "BEGIN; ALTER TABLE games ADD COLUMN favorite_at INTEGER NOT NULL DEFAULT 0; PRAGMA user_version=3; COMMIT;");
        if (version < 4) AddSync(c);
        // Perfiles, listas, ajustes por juego, filtros y temas (PersonalStore).
        if (version < 5) Execute(c, "BEGIN; CREATE TABLE IF NOT EXISTS personal(kind TEXT NOT NULL, id TEXT NOT NULL, data TEXT NOT NULL, at INTEGER NOT NULL, PRIMARY KEY(kind,id)) WITHOUT ROWID; PRAGMA user_version=5; COMMIT;");
    }

    /// <summary>Cada cambio del historial y de las fichas recibe un número creciente, para que un móvil pida solo lo que le falta. Lo ponen los disparadores: da igual quién escriba.</summary>
    private static void AddSync(SqliteConnection c) => Execute(c, """
        BEGIN;
        ALTER TABLE sessions ADD COLUMN rev INTEGER NOT NULL DEFAULT 0;
        CREATE TABLE sync(rev INTEGER NOT NULL, store TEXT NOT NULL);
        INSERT INTO sync VALUES((SELECT COALESCE(MAX(id),0)+1 FROM sessions), lower(hex(randomblob(16))));
        -- La misma partida, restaurada de una copia en dos equipos, debe tener el mismo identificador en ambos.
        UPDATE OR IGNORE sessions SET uid='pc-'||game_id||'-'||started_utc WHERE uid IS NULL AND length(game_id)<=48;
        UPDATE sessions SET uid=lower(hex(randomblob(16))) WHERE uid IS NULL;
        UPDATE sessions SET rev=id;
        CREATE INDEX ix_sessions_rev ON sessions(rev);
        CREATE TABLE deleted(uid TEXT PRIMARY KEY, rev INTEGER NOT NULL) WITHOUT ROWID;
        CREATE INDEX ix_deleted_rev ON deleted(rev);
        CREATE TABLE cards(game_id TEXT PRIMARY KEY, title TEXT NOT NULL, platform INTEGER NOT NULL, cover TEXT, state INTEGER NOT NULL DEFAULT 0,
            rating INTEGER NOT NULL DEFAULT 0, note TEXT NOT NULL DEFAULT '', at INTEGER NOT NULL, rev INTEGER NOT NULL DEFAULT 0) WITHOUT ROWID;
        CREATE INDEX ix_cards_rev ON cards(rev);
        CREATE TRIGGER session_new AFTER INSERT ON sessions BEGIN
            UPDATE sync SET rev=rev+1;
            UPDATE sessions SET uid=COALESCE(uid,lower(hex(randomblob(16)))), rev=(SELECT rev FROM sync) WHERE id=NEW.id;
            DELETE FROM deleted WHERE uid=NEW.uid;
        END;
        CREATE TRIGGER session_closed AFTER UPDATE OF closed ON sessions WHEN NEW.closed=1 BEGIN
            UPDATE sync SET rev=rev+1;
            UPDATE sessions SET rev=(SELECT rev FROM sync) WHERE id=NEW.id;
        END;
        CREATE TRIGGER session_gone AFTER DELETE ON sessions WHEN OLD.closed=1 AND OLD.uid IS NOT NULL BEGIN
            UPDATE sync SET rev=rev+1;
            INSERT OR REPLACE INTO deleted VALUES(OLD.uid,(SELECT rev FROM sync));
        END;
        CREATE TRIGGER card_new AFTER INSERT ON cards BEGIN
            UPDATE sync SET rev=rev+1;
            UPDATE cards SET rev=(SELECT rev FROM sync) WHERE game_id=NEW.game_id;
        END;
        CREATE TRIGGER card_changed AFTER UPDATE OF at ON cards BEGIN
            UPDATE sync SET rev=rev+1;
            UPDATE cards SET rev=(SELECT rev FROM sync) WHERE game_id=NEW.game_id;
        END;
        PRAGMA user_version=4;
        COMMIT;
        """);

    private static void CreateTables(SqliteConnection c)
    {
        // user_* guarda las ediciones del usuario aparte para que actualizar el catálogo no las borre.
        Execute(c, """
            BEGIN;
            CREATE TABLE games(
                id TEXT PRIMARY KEY, title TEXT NOT NULL, platform INTEGER NOT NULL, cover TEXT, alt_cover TEXT,
                publisher TEXT, released TEXT, page TEXT, description TEXT, custom INTEGER NOT NULL DEFAULT 0,
                favorite INTEGER NOT NULL DEFAULT 0,
                user_title TEXT, user_platform INTEGER, user_cover TEXT, user_description TEXT) WITHOUT ROWID;
            CREATE TABLE sessions(
                id INTEGER PRIMARY KEY AUTOINCREMENT, game_id TEXT NOT NULL, title TEXT NOT NULL, platform INTEGER NOT NULL,
                cover TEXT, started_utc INTEGER NOT NULL, ended_utc INTEGER, seconds INTEGER NOT NULL DEFAULT 0,
                closed INTEGER NOT NULL DEFAULT 0);
            CREATE INDEX ix_sessions_started ON sessions(started_utc DESC);
            CREATE INDEX ix_sessions_game ON sessions(game_id);
            CREATE TABLE meta(key TEXT PRIMARY KEY, value TEXT NOT NULL) WITHOUT ROWID;
            PRAGMA user_version=1;
            COMMIT;
            """);
    }
}
