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
    }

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
