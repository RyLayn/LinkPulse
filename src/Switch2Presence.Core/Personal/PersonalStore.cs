using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Data.Sqlite;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Core.Personal;

/// <summary>Todo lo personalizado, ya leído. No cambia: con cada cambio se crea otro.</summary>
public sealed record PersonalData(IReadOnlyList<PresenceProfile> Profiles, string ActiveProfile, FriendCard Friend, IReadOnlyList<GameList> Lists,
    IReadOnlyDictionary<string, OwnGame> Games, IReadOnlyList<GameFilter> Filters, IReadOnlyList<SavedLook> Looks)
{
    public static readonly PersonalData Default = new(PresenceProfile.BuiltIn, PresenceProfile.Full, new(), [], new Dictionary<string, OwnGame>(), [], []);

    public OwnGame Own(string? gameId) => gameId is not null && Games.TryGetValue(gameId, out var o) ? o : OwnGame.None;
    private PresenceProfile? Find(string? id) => Profiles.FirstOrDefault(p => p.Id == id);
    public PresenceProfile Active => Find(ActiveProfile) ?? Profiles[0];
    /// <summary>El del juego, si tiene uno propio que aún exista; si no, el elegido para todo.</summary>
    public PresenceProfile ProfileFor(string? gameId) => Find(Own(gameId).Profile) ?? Active;
    /// <summary>Solo las listas que existen: borrar una no obliga a tocar sus juegos.</summary>
    public IEnumerable<GameList> ListsOf(string gameId) => Own(gameId).Lists is { Count: > 0 } ids ? Lists.Where(l => ids.Contains(l.Id)) : [];
}

/// <summary>Perfiles, listas, ajustes por juego, filtros y temas guardados. Cada cosa lleva la hora de su último cambio para poder unirlas con las del móvil.</summary>
public sealed class PersonalStore
{
    public const string ProfileKind = "profile", ListKind = "list", GameKind = "game", FilterKind = "filter", LookKind = "look", ConfigKind = "config";
    private const string FriendId = "friend", ActiveId = "active";
    public const int MaxName = 40, MaxItems = 20_000, MaxData = 4000;
    private static readonly HashSet<string> Kinds = [ProfileKind, ListKind, GameKind, FilterKind, LookKind, ConfigKind];

    private readonly Database _db;
    private readonly Lock _gate = new();
    private Dictionary<(string Kind, string Id), PersonalItem> _items;
    private volatile PersonalData _data;

    public PersonalStore(Database db)
    {
        _db = db;
        _items = Read();
        _data = Parse(_items.Values);
    }

    public PersonalData Data => _data;
    /// <summary>Crece con cada cambio; el móvil lo usa para saber si debe sincronizar.</summary>
    public int Revision { get; private set; }
    public event Action? Changed;

    /// <summary>Lo que las versiones anteriores a la 1.14 guardaban en la configuración. Con fecha mínima: cualquier cambio posterior, aquí o en el móvil, manda.</summary>
    public void Adopt(SettingsStore settings)
    {
        var s = settings.Current;
        var old = new List<PersonalItem>();
        if (s.FriendCode.Length > 0) old.Add(new(ConfigKind, FriendId, Json(new FriendData(s.FriendCode, true), PersonalJson.Default.FriendData), 1));
        if (s.PlatformText != AppSettings.DefaultPlatformText || !s.ShowTime || s.LinkButton)
            old.Add(new(ProfileKind, PresenceProfile.Full, Json(new ProfileData("Completo", "mando", s.PlatformText, PresenceProfile.DefaultSecond, s.ShowTime, s.LinkButton), PersonalJson.Default.ProfileData), 1));
        if (old.Count == 0) return;
        lock (_gate) old.RemoveAll(i => _items.ContainsKey((i.Kind, i.Id)));
        if (old.Count > 0) Put(old);
        settings.Update(x => (x.FriendCode, x.PlatformText, x.ShowTime, x.LinkButton) = ("", AppSettings.DefaultPlatformText, true, false));
    }

    /// <summary>La base cambió por fuera: se recuperó una copia.</summary>
    public void Reload()
    {
        lock (_gate) { _items = Read(); _data = Parse(_items.Values); Revision++; }
        Changed?.Invoke();
    }

    public void Save(PresenceProfile p) => Set(ProfileKind, p.Id, Json(new ProfileData(Name(p.Name), p.Icon, PresenceLines.Named(Line(p.First), false), PresenceLines.Named(Line(p.Second), false), p.ShowTime, p.LinkButton), PersonalJson.Default.ProfileData));
    public void Save(GameList l) => Set(ListKind, l.Id, Json(new ListData(Name(l.Name), l.Icon, l.Color, l.Order), PersonalJson.Default.ListData));
    public void Save(GameFilter f) => Set(FilterKind, f.Id, Json(new FilterData(Name(f.Name), f.Platform, f.State is { } s ? (int)s : -1, f.Stars, f.List, f.Favorites, f.Order), PersonalJson.Default.FilterData));
    public void Save(SavedLook l) => Set(LookKind, l.Id, Look.Json(l.Look, Name(l.Name), l.Order));
    public void Save(FriendCard f) => Set(ConfigKind, FriendId, Json(new FriendData(f.Code, f.Show), PersonalJson.Default.FriendData));
    public void Save(string gameId, OwnGame o) => Set(GameKind, gameId, o.IsEmpty ? "" : Json(new GameData(o.Lists.Count > 0 ? [.. o.Lists] : null, o.Profile, o.Mode?.ToString(), o.Note.Length > 0 ? o.Note : null), PersonalJson.Default.GameData));
    public void Use(PresenceProfile p) => Set(ConfigKind, ActiveId, Json(new ActiveData(p.Id), PersonalJson.Default.ActiveData));
    /// <summary>Borra uno propio o devuelve uno de serie a su estado original.</summary>
    public void Remove(PresenceProfile p) => Set(ProfileKind, p.Id, "");
    public void Remove(GameList l) => Set(ListKind, l.Id, "");
    public void Remove(GameFilter f) => Set(FilterKind, f.Id, "");
    public void Remove(SavedLook l) => Set(LookKind, l.Id, "");

    public static string NewId() => Guid.NewGuid().ToString("N")[..16];
    /// <summary>Para que lo nuevo quede al final, también si se crea en el móvil.</summary>
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static string Name(string? text) => Cut(text, MaxName);
    public static string Line(string? text) => Cut(text, PresenceLines.MaxTemplate);
    private static string Cut(string? text, int max)
    {
        var t = string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return t.Length <= max ? t : t[..(char.IsHighSurrogate(t[max - 1]) ? max - 1 : max)].TrimEnd();
    }

    private static string Json<T>(T value, JsonTypeInfo<T> type) => JsonSerializer.Serialize(value, type);

    private void Set(string kind, string id, string data)
    {
        long at;
        lock (_gate)
        {
            var known = _items.GetValueOrDefault((kind, id));
            if ((known?.Data ?? "") == data) return;
            // Dos cambios en el mismo milisegundo también deben tener orden.
            at = known is not null && known.At <= Now ? Math.Max(Now, known.At + 1) : Now;
        }
        Put([new(kind, id, data, at)]);
    }

    private void Put(IReadOnlyList<PersonalItem> items)
    {
        lock (_gate)
        {
            Write(items);
            var all = new Dictionary<(string, string), PersonalItem>(_items);
            foreach (var i in items) all[(i.Kind, i.Id)] = i;
            (_items, _data) = (all, Parse(all.Values));
            Revision++;
        }
        Changed?.Invoke();
    }

    private void Write(IReadOnlyList<PersonalItem> items)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        foreach (var i in items) Write(c, tx, i);
        tx.Commit();
    }

    internal static void Write(SqliteConnection c, SqliteTransaction tx, PersonalItem i)
    {
        using var cmd = Database.Command(c, "INSERT INTO personal(kind,id,data,at) VALUES($k,$i,$d,$a) ON CONFLICT(kind,id) DO UPDATE SET data=excluded.data, at=excluded.at", ("$k", i.Kind), ("$i", i.Id), ("$d", i.Data), ("$a", i.At));
        cmd.Transaction = tx;
        cmd.ExecuteNonQuery();
    }

    private Dictionary<(string, string), PersonalItem> Read()
    {
        using var c = _db.Open();
        return Read(c).ToDictionary(i => (i.Kind, i.Id));
    }

    internal static List<PersonalItem> Read(SqliteConnection c)
    {
        using var cmd = Database.Command(c, "SELECT kind,id,data,at FROM personal");
        using var r = cmd.ExecuteReader();
        var list = new List<PersonalItem>();
        while (r.Read()) list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetInt64(3)));
        return list;
    }

    /// <summary>¿Se puede guardar lo que llega de fuera? Lo que no se entienda se descarta aquí, no al leerlo.</summary>
    public static bool IsValid(PersonalItem? i) => i is { Id: { Length: > 0 and <= 80 }, Data: { Length: <= MaxData }, Kind: not null } && Kinds.Contains(i.Kind) && (i.Data.Length == 0 || Parses(i));
    private static bool Parses(PersonalItem i)
    {
        try { using var d = JsonDocument.Parse(i.Data); return d.RootElement.ValueKind == JsonValueKind.Object; }
        catch (JsonException) { return false; }
    }

    /// <summary>¿Debe lo recibido sustituir a lo de aquí?</summary>
    internal static bool Replaces(PersonalItem? mine, PersonalItem other, long now) =>
        mine is null ? other.Data.Length > 0 : other.Data != mine.Data && (other.At > mine.At || mine.At > now); // Una fecha futura la puso un reloj adelantado.

    /// <summary>Une lo que trae un móvil; en cada cosa gana el último cambio. Devuelve cuántas cambiaron aquí.</summary>
    public int Merge(IEnumerable<PersonalItem> remote)
    {
        var now = Now;
        List<PersonalItem> news;
        lock (_gate)
        {
            news = [.. remote.Where(IsValid).GroupBy(i => (i.Kind, i.Id)).Select(g => g.MaxBy(i => i.At)!).Where(i => Replaces(_items.GetValueOrDefault((i.Kind, i.Id)), i, now))];
            if (_items.Count + news.Count > MaxItems) news = [.. news.Where(i => _items.ContainsKey((i.Kind, i.Id)))];
        }
        if (news.Count > 0) Put(news);
        return news.Count;
    }

    /// <summary>Todo, también lo borrado, para que se borre en los demás equipos.</summary>
    public IReadOnlyList<PersonalItem> All() { lock (_gate) return [.. _items.Values]; }

    private static PersonalData Parse(IEnumerable<PersonalItem> items)
    {
        var (profiles, lists, games, filters, looks) = (new List<PresenceProfile>(), new List<GameList>(), new Dictionary<string, OwnGame>(), new List<GameFilter>(), new List<SavedLook>());
        var (friend, active) = (new FriendCard(), PresenceProfile.Full);
        foreach (var i in items)
        {
            if (i.Data.Length == 0) continue;
            T Of<T>(JsonTypeInfo<T> type) => JsonSerializer.Deserialize(i.Data, type) ?? throw new JsonException("vacío");
            try
            {
                switch (i.Kind)
                {
                    case ProfileKind when Of(PersonalJson.Default.ProfileData) is var p && Name(p.Name) is { Length: > 0 } n:
                        profiles.Add(new(i.Id, n, p.Icon ?? Glyph.Fallback, Line(p.First), Line(p.Second), p.Time, p.Link)); break;
                    case ListKind when Of(PersonalJson.Default.ListData) is var l && Name(l.Name) is { Length: > 0 } n:
                        lists.Add(new(i.Id, n, l.Icon ?? Glyph.Fallback, l.Color ?? Swatch.All[0].Id, l.Order)); break;
                    case GameKind when Of(PersonalJson.Default.GameData) is var g:
                        games[i.Id] = new([.. (g.Lists ?? []).Where(x => x is not null).Distinct()], g.Profile, Enum.TryParse<ConsoleMode>(g.Mode, out var m) && Enum.IsDefined(m) ? m : null, PlayDetail.Clean(ConsoleMode.Auto, 1, g.Note).Note); break;
                    case FilterKind when Of(PersonalJson.Default.FilterData) is var f && Name(f.Name) is { Length: > 0 } n:
                        filters.Add(new(i.Id, n, f.Platform is 1 or 2 ? f.Platform : 0, Enum.IsDefined((CardState)f.State) ? (CardState)f.State : null, Math.Clamp(f.Stars, 0, 5), f.List, f.Favorites, f.Order)); break;
                    case LookKind when Look.Parse(i.Data) is { } look:
                        looks.Add(new(i.Id, look.Name, look.Look, look.Order)); break;
                    case ConfigKind when i.Id == FriendId && Of(PersonalJson.Default.FriendData) is var c: friend = new(PlayDetail.FriendCode(c.Code) ?? "", c.Show); break;
                    case ConfigKind when i.Id == ActiveId: active = Of(PersonalJson.Default.ActiveData).Profile ?? PresenceProfile.Full; break;
                }
            }
            catch (Exception ex) when (ex is JsonException or NotSupportedException) { Log.Warn($"Personalización dañada ({i.Kind}): {ex.Message}"); }
        }
        // Los tres de serie, primero y siempre; los propios, por nombre.
        var all = PresenceProfile.BuiltIn.Select(b => profiles.Find(p => p.Id == b.Id) ?? b).Concat(profiles.Where(p => !p.IsBuiltIn).OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase));
        return new([.. all], active, friend, [.. lists.OrderBy(l => l.Order).ThenBy(l => l.Id)], games, [.. filters.OrderBy(f => f.Order).ThenBy(f => f.Id)], [.. looks.OrderBy(l => l.Order).ThenBy(l => l.Id)]);
    }
}
