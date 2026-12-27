namespace Switch2Presence.Core.Viewer;

/// <summary>Dónde se guarda cada foto o clip: una carpeta por juego.</summary>
public static class CapturePath
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

    /// <summary>Crea la carpeta y devuelve un nombre que no existe todavía.</summary>
    public static string Next(string root, string? game, DateTime now, string extension)
    {
        var folder = Path.Combine(root, Folder(game));
        Directory.CreateDirectory(folder);
        var name = now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture);
        for (var n = 1; ; n++)
        {
            var file = Path.Combine(folder, name + (n > 1 ? $" ({n})" : "") + extension);
            if (!File.Exists(file)) return file;
        }
    }

    internal static string Folder(string? game)
    {
        var bad = Path.GetInvalidFileNameChars();
        var name = new string([.. (game ?? "").Select(c => bad.Contains(c) ? ' ' : c)]);
        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > 80) name = name[..80];
        name = name.TrimEnd('.', ' ');
        return name.Length == 0 ? Tr("Sin juego") : Reserved.Contains(name.Split('.')[0]) ? name + Tr(" (juego)") : name;
    }
}
