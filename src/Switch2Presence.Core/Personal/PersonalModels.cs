using System.Text.Json;
using System.Text.Json.Serialization;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Core.Personal;

/// <summary>Una cosa personalizada, tal como se guarda y viaja entre equipos. <paramref name="Data"/> vacío = borrada. Entre dos equipos gana la más reciente.</summary>
/// <param name="At">Último cambio (ms Unix).</param>
public sealed record PersonalItem(string Kind, string Id, string Data, long At);

/// <summary>Qué cuenta la presencia y cómo. Los tres de serie se pueden retocar y también volver a su estado original.</summary>
public sealed record PresenceProfile(string Id, string Name, string Icon, string First, string Second, bool ShowTime = true, bool LinkButton = false)
{
    public const string Full = "completo", Discreet = "discreto", Friends = "amigos";
    public const string DefaultFirst = "Jugando en Nintendo Switch 2", DefaultSecond = "{modo}, {jugadores}, {mensaje}, {codigo}";

    public static readonly IReadOnlyList<PresenceProfile> BuiltIn =
    [
        new(Full, "Completo", "mando", DefaultFirst, DefaultSecond),
        new(Discreet, "Discreto", "luna", "{consola}", "", ShowTime: false),
        new(Friends, "Con amigos", "amigos", "{consola}, {modo}", "{jugadores}, {mensaje}, {codigo}")
    ];

    [JsonIgnore] public bool IsBuiltIn => BuiltIn.Any(p => p.Id == Id);
    /// <summary>Los nombres de serie siguen al idioma.</summary>
    [JsonIgnore] public string Shown => IsBuiltIn ? Tr(Name) : Name;
}

/// <summary>Lista del usuario. El color es el de un <see cref="Swatch"/>; el icono, uno de <see cref="Glyph"/>.</summary>
public sealed record GameList(string Id, string Name, string Icon, string Color, long Order = 0);

/// <summary>Lo propio de un juego: en qué listas está y cómo se publica. Lo que falte se toma de lo general.</summary>
public sealed record OwnGame(IReadOnlyList<string> Lists, string? Profile = null, ConsoleMode? Mode = null, string Note = "")
{
    public static readonly OwnGame None = new([]);
    [JsonIgnore] public bool IsEmpty => Lists.Count == 0 && Profile is null && Mode is null && Note.Length == 0;
    public bool SaysSame(OwnGame o) => Lists.SequenceEqual(o.Lists) && (Profile, Mode, Note) == (o.Profile, o.Mode, o.Note);
}

/// <summary>Combinación de condiciones sobre la biblioteca. Con nombre, queda guardada.</summary>
/// <param name="Platform">1, 2 o 0 = cualquiera.</param>
/// <param name="State">Estado de la ficha, o null = cualquiera.</param>
/// <param name="Stars">Puntuación mínima; 0 = da igual.</param>
public sealed record GameFilter(string Id = "", string Name = "", int Platform = 0, CardState? State = null, int Stars = 0, string? List = null, bool Favorites = false, long Order = 0)
{
    [JsonIgnore] public bool IsEmpty => Platform == 0 && State is null && Stars == 0 && List is null && !Favorites;

    public Func<Game, bool> Matches(IReadOnlyDictionary<string, GameCard> cards, IReadOnlyDictionary<string, OwnGame> own) => g =>
        (Platform == 0 || (int)g.Platform == Platform) && (!Favorites || g.IsFavorite) &&
        (State is null && Stars == 0 || (cards.TryGetValue(g.Id, out var c) ? (State is null || c.State == State) && c.Rating >= Stars : State is null or CardState.None && Stars == 0)) &&
        (List is null || own.TryGetValue(g.Id, out var o) && o.Lists.Contains(List));
}

public sealed record SavedLook(string Id, string Name, Look Look, long Order = 0);
public sealed record FriendCard(string Code = "", bool Show = false) { [JsonIgnore] public string Published => Show ? Code : ""; }

/// <summary>Dibujos para listas y perfiles, en una cuadrícula de 24. Los mismos en Android (Personal.kt). Iconos de Material Design, de Google (Apache 2.0).</summary>
public static class Glyph
{
    public const string Fallback = "mando";
    public static readonly IReadOnlyDictionary<string, string> All = new Dictionary<string, string>
    {
        ["mando"] = "M21.58,16.09l-1.09-7.66C20.21,6.46,18.52,5,16.53,5H7.47C5.48,5,3.79,6.46,3.51,8.43l-1.09,7.66C2.2,17.63,3.39,19,4.94,19c0.68,0,1.32-0.27,1.8-0.75L9,16h6l2.25,2.25c0.48,0.48,1.13,0.75,1.8,0.75C20.61,19,21.8,17.63,21.58,16.09z M11,11H9v2H8v-2H6v-1h2V8h1v2h2V11z M15,10c-0.55,0-1-0.45-1-1c0-0.55,0.45-1,1-1s1,0.45,1,1C16,9.55,15.55,10,15,10z M17,13c-0.55,0-1-0.45-1-1c0-0.55,0.45-1,1-1s1,0.45,1,1C18,12.55,17.55,13,17,13z",
        ["corazon"] = "M12,21.35l-1.45-1.32C5.4,15.36,2,12.28,2,8.5C2,5.42,4.42,3,7.5,3c1.74,0,3.41,0.81,4.5,2.09C13.09,3.81,14.76,3,16.5,3C19.58,3,22,5.42,22,8.5c0,3.78-3.4,6.86-8.55,11.54L12,21.35z",
        ["estrella"] = "M12,17.27L18.18,21l-1.64-7.03L22,9.24l-7.19-0.61L12,2L9.19,8.63L2,9.24l5.46,4.73L5.82,21z",
        ["marcador"] = "M17,3H7C5.9,3,5.01,3.9,5.01,5L5,21l7-3l7,3V5C19,3.9,18.1,3,17,3z",
        ["amigos"] = "M16,11c1.66,0,2.99-1.34,2.99-3S17.66,5,16,5c-1.66,0-3,1.34-3,3S14.34,11,16,11z M8,11c1.66,0,2.99-1.34,2.99-3S9.66,5,8,5C6.34,5,5,6.34,5,8S6.34,11,8,11z M8,13c-2.33,0-7,1.17-7,3.5V19h14v-2.5C15,14.17,10.33,13,8,13z M16,13c-0.29,0-0.62,0.02-0.97,0.05c1.16,0.84,1.97,1.97,1.97,3.45V19h6v-2.5C23,14.17,18.33,13,16,13z",
        ["casa"] = "M10,20v-6h4v6h5v-8h3L12,3L2,12h3v8H10z",
        ["viaje"] = "M21,16v-2l-8-5V3.5C13,2.67,12.33,2,11.5,2S10,2.67,10,3.5V9l-8,5v2l8-2.5V19l-2,1.5V22l3.5-1l3.5,1v-1.5L13,19v-5.5L21,16z",
        ["luna"] = "M12,3c-4.97,0-9,4.03-9,9s4.03,9,9,9s9-4.03,9-9c0-0.46-0.04-0.92-0.1-1.36c-0.98,1.37-2.58,2.26-4.4,2.26c-2.98,0-5.4-2.42-5.4-5.4c0-1.81,0.89-3.42,2.26-4.4C12.92,3.04,12.46,3,12,3z",
        ["taza"] = "M20,3H4v10c0,2.21,1.79,4,4,4h6c2.21,0,4-1.79,4-4v-3h2c1.11,0,2-0.9,2-2V5C22,3.89,21.11,3,20,3z M20,8h-2V5h2V8z M2,21h18v-2H2V21z",
        ["rayo"] = "M7,2v11h3v9l7-12h-4l4-8H7z",
        ["fuego"] = "M13.5,0.67c0,0,0.74,2.65,0.74,4.8c0,2.06-1.35,3.73-3.41,3.73c-2.07,0-3.63-1.67-3.63-3.73l0.03-0.36C5.21,7.51,4,10.62,4,14c0,4.42,3.58,8,8,8s8-3.58,8-8C20,8.61,17.41,3.8,13.5,0.67z M11.71,19c-1.78,0-3.22-1.4-3.22-3.14c0-1.62,1.05-2.76,2.81-3.12c1.77-0.36,3.6-1.21,4.62-2.58c0.39,1.29,0.59,2.65,0.59,4.04C16.51,16.85,14.36,19,11.71,19z",
        ["trofeo"] = "M19,5h-2V3H7v2H5C3.9,5,3,5.9,3,7v1c0,2.55,1.92,4.63,4.39,4.94c0.63,1.5,1.98,2.63,3.61,2.96V19H7v2h10v-2h-4v-3.1c1.63-0.33,2.98-1.46,3.61-2.96C19.08,12.63,21,10.55,21,8V7C21,5.9,20.1,5,19,5z M5,8V7h2v3.82C5.84,10.4,5,9.3,5,8z M19,8c0,1.3-0.84,2.4-2,2.82V7h2V8z",
        ["musica"] = "M12,3v10.55c-0.59-0.34-1.27-0.55-2-0.55c-2.21,0-4,1.79-4,4s1.79,4,4,4s4-1.79,4-4V7h4V3H12z",
        ["bandera"] = "M14.4,6L14,4H5v17h2v-7h5.6l0.4,2h7V6H14.4z",
        ["ojo"] = "M12,4.5C7,4.5,2.73,7.61,1,12c1.73,4.39,6,7.5,11,7.5s9.27-3.11,11-7.5C21.27,7.61,17,4.5,12,4.5z M12,17c-2.76,0-5-2.24-5-5s2.24-5,5-5s5,2.24,5,5S14.76,17,12,17z M12,9c-1.66,0-3,1.34-3,3s1.34,3,3,3s3-1.34,3-3S13.66,9,12,9z"
    };
    public static string Path(string? id) => All.TryGetValue(id ?? "", out var p) ? p : All[Fallback];
}

// Nombres cortos: es lo que viaja al móvil. Un campo desconocido de una versión más nueva se ignora.
internal sealed record ListData([property: JsonPropertyName("n")] string Name, [property: JsonPropertyName("i")] string? Icon = null, [property: JsonPropertyName("c")] string? Color = null, [property: JsonPropertyName("o")] long Order = 0);
internal sealed record ProfileData([property: JsonPropertyName("n")] string Name, [property: JsonPropertyName("i")] string? Icon = null, [property: JsonPropertyName("a")] string? First = null, [property: JsonPropertyName("b")] string? Second = null,
    [property: JsonPropertyName("t")] bool Time = true, [property: JsonPropertyName("l")] bool Link = false);
internal sealed record GameData([property: JsonPropertyName("l")] string[]? Lists = null, [property: JsonPropertyName("p")] string? Profile = null, [property: JsonPropertyName("m")] string? Mode = null, [property: JsonPropertyName("t")] string? Note = null);
internal sealed record FilterData([property: JsonPropertyName("n")] string Name, [property: JsonPropertyName("p")] int Platform = 0, [property: JsonPropertyName("s")] int State = -1, [property: JsonPropertyName("r")] int Stars = 0,
    [property: JsonPropertyName("l")] string? List = null, [property: JsonPropertyName("f")] bool Favorites = false, [property: JsonPropertyName("o")] long Order = 0);
internal sealed record FriendData([property: JsonPropertyName("c")] string? Code = null, [property: JsonPropertyName("s")] bool Show = false);
internal sealed record ActiveData([property: JsonPropertyName("p")] string? Profile = null);

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ListData))]
[JsonSerializable(typeof(ProfileData))]
[JsonSerializable(typeof(GameData))]
[JsonSerializable(typeof(FilterData))]
[JsonSerializable(typeof(FriendData))]
[JsonSerializable(typeof(ActiveData))]
internal sealed partial class PersonalJson : JsonSerializerContext;
