namespace Switch2Presence.Core.Infrastructure;

/// <summary>Ubicaciones de los datos del usuario. S2DP_DATA permite usar otra carpeta (pruebas, modo portátil).</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public string Database => Path.Combine(Root, "biblioteca.db");
    public string Settings => Path.Combine(Root, "configuracion.json");
    public string RemoteIdentity => Path.Combine(Root, "vinculacion.dat");
    public string DiscordAccount => Path.Combine(Root, "cuenta-discord.dat");
    /// <summary>Temporal: lo usa la ventana de inicio de sesión y se borra al cerrarla.</summary>
    public string LoginBrowser => Path.Combine(Root, "acceso-discord");
    public string Covers => Path.Combine(Root, "portadas");
    public string Logs => Path.Combine(Root, "registros");
    public static string SeedCatalog => Path.Combine(AppContext.BaseDirectory, "data", "catalog.json.gz");

    public AppPaths(string? root = null)
    {
        root ??= Environment.GetEnvironmentVariable("S2DP_DATA");
        Root = string.IsNullOrWhiteSpace(root)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Switch2DiscordPresence")
            : Path.GetFullPath(root);
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Covers);
        Directory.CreateDirectory(Logs);
    }
}
