namespace Switch2Presence.Core.Discord;

/// <summary>Cómo se usa la consola. Automático: dock si llega señal de la capturadora; si no, portátil. Nintendo no ofrece ese dato a otras aplicaciones.</summary>
public enum ConsoleMode { Auto, Dock, Handheld, Hidden }

/// <summary>Qué dice la capturadora sobre la consola.</summary>
public enum DockHint
{
    None,
    /// <summary>Hay capturadora, pero no se puede confirmar la señal: por ejemplo, la usa otro programa.</summary>
    Card,
    Signal
}

/// <summary>Detalles opcionales de la partida: modo de la consola, jugadores y un mensaje libre.</summary>
public sealed record PlayDetail(ConsoleMode Mode = ConsoleMode.Auto, int Players = 1, string Note = "")
{
    public const int MaxNote = 60, MaxPlayers = 99;

    /// <summary>Texto para Discord, o null si no hay nada que añadir.</summary>
    public string? Text(bool docked, string friendCode = "")
    {
        var parts = new List<string>();
        if (Mode != ConsoleMode.Hidden) parts.Add(Mode == ConsoleMode.Dock || (Mode == ConsoleMode.Auto && docked) ? Tr("Modo dock") : Tr("Modo portátil"));
        if (Players > 1) parts.Add(Tf($"{Players} jugadores"));
        if (Note.Length > 0) parts.Add(Note);
        if (friendCode.Length > 0) parts.Add(friendCode);
        return parts.Count > 0 ? string.Join(", ", parts) : null;
    }

    public static string Label(ConsoleMode m) => m switch { ConsoleMode.Auto => Tr("Automático"), ConsoleMode.Dock => Tr("Dock"), ConsoleMode.Handheld => Tr("Portátil"), _ => Tr("No mostrar") };

    /// <summary>Una sola línea, sin espacios de más y con longitud razonable; también vale para lo que llega del móvil.</summary>
    public static PlayDetail Clean(ConsoleMode mode, int players, string? note)
    {
        var text = string.Join(' ', (note ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (text.Length > MaxNote) text = text[..(char.IsHighSurrogate(text[MaxNote - 1]) ? MaxNote - 1 : MaxNote)].TrimEnd();
        return new(Enum.IsDefined(mode) ? mode : ConsoleMode.Auto, Math.Clamp(players, 1, MaxPlayers), text);
    }

    /// <summary>«SW-1234-5678-9012», vacío si se dejó en blanco, o null si no son doce cifras.</summary>
    public static string? FriendCode(string? text)
    {
        var digits = string.Concat((text ?? "").Where(char.IsAsciiDigit));
        var rest = string.Concat((text ?? "").ToUpperInvariant().Where(c => !char.IsAsciiDigit(c) && c is not (' ' or '-')));
        if (digits.Length == 0 && rest.Length == 0) return "";
        return digits.Length == 12 && (rest is "" or "SW") ? $"SW-{digits[..4]}-{digits[4..8]}-{digits[8..]}" : null;
    }
}
