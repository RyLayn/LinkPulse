namespace Switch2Presence.Core.Appearance;

public readonly record struct Area(double X, double Y, double Width, double Height);

/// <summary>Coloca la ventana de forma que siempre quepa entera, aunque la pantalla sea pequeña o haya cambiado desde la última vez.</summary>
public static class WindowFit
{
    /// <param name="saved">Última posición, o null la primera vez.</param>
    /// <param name="screens">Zonas útiles, sin la barra de tareas. La primera es la principal.</param>
    public static Area Place(Area? saved, IReadOnlyList<Area> screens, double width, double height)
    {
        if (saved is { Width: > 0, Height: > 0 } s && screens.MaxBy(a => Overlap(a, s)) is var best && Overlap(best, s) > 0)
        {
            var (w, h) = (Math.Min(s.Width, best.Width), Math.Min(s.Height, best.Height));
            return new(Inside(s.X, best.X, best.X + best.Width - w), Inside(s.Y, best.Y, best.Y + best.Height - h), w, h);
        }
        var main = screens[0];
        var (fw, fh) = (Math.Min(width, main.Width * 0.94), Math.Min(height, main.Height * 0.94));
        return new(main.X + (main.Width - fw) / 2, main.Y + (main.Height - fh) / 2, fw, fh);
    }

    /// <summary>Con escalas como 125 % el redondeo puede dejar el máximo una pizca por debajo del mínimo, y Math.Clamp no lo admite.</summary>
    private static double Inside(double value, double min, double max) => Math.Max(min, Math.Min(value, max));

    private static double Overlap(Area a, Area b) =>
        Math.Max(0, Math.Min(a.X + a.Width, b.X + b.Width) - Math.Max(a.X, b.X)) * Math.Max(0, Math.Min(a.Y + a.Height, b.Y + b.Height) - Math.Max(a.Y, b.Y));
}
