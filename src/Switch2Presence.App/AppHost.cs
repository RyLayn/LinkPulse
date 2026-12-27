using System.IO;
using System.Net;
using System.Net.Http;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Remote;
using Switch2Presence.Core.Sessions;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.App;

/// <summary>Crea y conecta los módulos. Vive durante toda la ejecución, con o sin ventana.</summary>
public sealed class AppHost : IAsyncDisposable
{
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5), AutomaticDecompression = DecompressionMethods.All })
    {
        Timeout = TimeSpan.FromMinutes(3), DefaultRequestVersion = HttpVersion.Version20, DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrLower
    };
    private readonly Database _db;
    private readonly CancellationTokenSource _stop = new();
    private (TitleMode, string) _presenceSettings;
    private (bool, int, int) _captureSettings;

    /// <summary>Lectura de la biblioteca, en paralelo con la creación de la ventana.</summary>
    private readonly Task _loading;

    public AppPaths Paths { get; } = new();
    public SettingsStore Settings { get; }
    public GameLibrary Library { get; }
    public HistoryRepository History { get; }
    public PersonalStore Personal { get; }
    public CoverCache Covers { get; }
    public NintendoCatalog Catalog { get; }
    public DiscordAccount Account { get; }
    public DiscordPresenceService Discord { get; }
    public ActivityController Activity { get; }
    public CaptureMonitor Capture { get; }
    public ConsoleViewer Viewer { get; }
    public RemoteServer Remote { get; }
    /// <summary>Carpeta de fotos y clips. Una copia de prueba usa la suya.</summary>
    public string CapturesFolder => Settings.Current.CapturesFolder is { Length: > 0 } own ? own
        : Environment.GetEnvironmentVariable("S2DP_DATA") is { Length: > 0 } ? Path.Combine(Paths.Root, "capturas") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "LinkPulse");
    /// <summary>Hay una versión nueva publicada, o se dejó de avisar de ella.</summary>
    public event Action? UpdateChanged;
    /// <summary>Versión publicada más reciente que esta, o null.</summary>
    public string? NewVersion => UpdateCheck.IsNewer(Settings.Current.LatestVersion, typeof(AppHost).Assembly.GetName().Version) ? Settings.Current.LatestVersion : null;

    public AppHost()
    {
        Log.Initialize(Paths.Logs);
        Log.Info($"Inicio, versión {typeof(AppHost).Assembly.GetName().Version}");
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("LinkPulse/1.0");
        Settings = new SettingsStore(Paths.Settings);
        Lang.Use(Settings.Current.Language);
        var db = _db = new Database(Paths.Database);
        Library = new GameLibrary(db);
        History = new HistoryRepository(db);
        if (History.RecoverUnclosed() is > 0 and var n) Log.Warn($"{n} sesión(es) recuperadas de un cierre inesperado");
        Personal = new PersonalStore(db);
        Personal.Adopt(Settings);
        _loading = Task.Run(() => Library.Load(AppPaths.SeedCatalog));
        Covers = new CoverCache(_http, Paths.Covers) { Online = HasInternet };
        Catalog = new NintendoCatalog(_http);
        Account = new DiscordAccount(_http, Paths.DiscordAccount);
        Discord = new DiscordPresenceService(Settings, account: Account, social: SocialClient.Included ? id => new SocialClient(id) : null);
        Activity = new ActivityController(Settings, History, Discord.Set, Covers, personal: Personal);
        Capture = new CaptureMonitor(Settings);
        Viewer = new ConsoleViewer(Settings, Capture);
        Capture.Transition += Activity.OnSignal;
        Capture.Changed += () => Activity.OnCapture(Capture.State, Capture.Mode == OperatingMode.WithCard, Capture.FramesProveSignal);
        Remote = new RemoteServer(Settings, Activity, Library, History, Discord, Capture, Paths.RemoteIdentity, personal: Personal);
        Personal.Changed += Activity.OnPersonal;
        Library.Changed += () => Activity.Refresh(Library);
        (_presenceSettings, _captureSettings) = (PresenceKey(), CaptureKey());
        Settings.Changed += OnSettingsChanged;
    }

    public async Task StartAsync()
    {
        Discord.Start();
        Capture.Start();
        await _loading;
        if (_stop.IsCancellationRequested) return;
        _ = Remote.ApplyAsync();
        if (Library.Find(Settings.Current.LastGameId) is { } last)
        {
            if (Settings.Current.ResumeLastGameOnStart) Activity.Play(last); else Activity.Preselect(last);
        }
        _ = MaintenanceAsync();
    }

    /// <summary>Descarga el catálogo completo y lo fusiona con la biblioteca.</summary>
    public async Task<(int Added, int Total)> UpdateCatalogAsync(IProgress<string>? progress, CancellationToken ct = default, bool all = false)
    {
        // Lo normal es pedir solo lo cambiado (unas decenas de fichas). Una vez al mes se revisa el catálogo entero.
        var (now, known) = (DateTime.UtcNow, Library.CatalogDate());
        var full = all || now - (Settings.Current.LastFullCatalogUtc ?? known) > TimeSpan.FromDays(30);
        var entries = await Catalog.DownloadAsync(progress, full ? null : known.AddDays(-2), ct);
        if (full && entries.Count < 1000) throw new InvalidOperationException(Tr("Nintendo devolvió un catálogo incompleto; se conserva el actual."));
        var result = await Task.Run(() => Library.Import(entries, DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)), ct);
        Settings.Update(s => { s.LastCatalogUpdateUtc = now; if (full) s.LastFullCatalogUtc = now; });
        Log.Info($"Catálogo actualizado ({(full ? "completo" : "novedades")}): {result.Total} fichas, {result.Added} juegos nuevos");
        return result;
    }

    /// <summary>Marcha de la descarga de todas las portadas; null si no hay ninguna.</summary>
    public CoverDownload? CoversProgress { get; private set; }
    public event Action? CoversChanged;
    private Task<int>? _keeping;
    private CancellationTokenSource? _keepStop;

    public Task<IReadOnlyList<(string? Url, string? Alt)>> MissingCoversAsync()
    {
        var all = Library.Query(null, LibraryFilter.All, LibrarySort.TitleAscending);
        return Task.Run(() => Covers.Missing(all.Select(g => (g.CoverUrl, g.AltCoverUrl))));
    }

    /// <summary>Guarda las portadas que falten de todo el catálogo. Sigue aunque se cambie de página, y nunca hay dos a la vez.</summary>
    public Task<int> KeepAllCoversAsync() => _keeping is { IsCompleted: false } && (_keepMore = true) ? _keeping : _keeping = RunKeepAllAsync();
    /// <summary>Se pidió otra vez con una en marcha: al acabar se mira si el catálogo trajo juegos nuevos.</summary>
    private bool _keepMore;

    private async Task<int> RunKeepAllAsync()
    {
        var added = 0;
        do { _keepMore = false; added += await KeepMissingAsync(); } while (_keepMore && Settings.Current.KeepAllCovers);
        return added;
    }

    private async Task<int> KeepMissingAsync()
    {
        using var stop = _keepStop = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        var (active, shown, stopped) = (true, Environment.TickCount64, 0L);
        try
        {
            var missing = await MissingCoversAsync();
            stop.Token.ThrowIfCancellationRequested();
            if (missing.Count == 0) return 0;
            CoversProgress = new(0, missing.Count, shown);
            CoversChanged?.Invoke();
            var progress = new Progress<(int Done, bool Waiting)>(p =>
            {
                if (!active || CoversProgress is not { } now || now.Waiting == p.Waiting && Environment.TickCount64 - shown < 250) return;
                shown = Environment.TickCount64;
                var tick = Environment.TickCount64;
                if (p.Waiting && !now.Waiting) stopped = tick;
                if (now.Waiting && !p.Waiting) now = now with { Since = now.Since + tick - stopped }; // El rato parada no cuenta para calcular lo que queda.
                CoversProgress = now with { Done = Math.Max(now.Done, p.Done), Waiting = p.Waiting };
                CoversChanged?.Invoke();
            });
            var added = await Task.Run(() => Covers.KeepAllAsync(missing, progress, stop.Token));
            Log.Info($"Portadas del catálogo: {added} de {missing.Count} guardadas");
            return added;
        }
        finally { (active, _keepStop, CoversProgress) = (false, null, null); CoversChanged?.Invoke(); }
    }

    private static bool HasInternet()
    {
        try { return Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile()?.GetNetworkConnectivityLevel() == Windows.Networking.Connectivity.NetworkConnectivityLevel.InternetAccess; }
        catch (System.Runtime.InteropServices.COMException) { return false; }
    }

    private async Task ResumeCoversAsync()
    {
        try { await KeepAllCoversAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("Portadas del catálogo a medias: " + ex.Message); }
    }

    /// <summary>Deja de guardar el catálogo entero. Lo ya descargado se queda: el límite sube lo necesario para no borrarlo.</summary>
    public async Task StopCoversAsync()
    {
        var size = (int)(await Task.Run(Covers.SizeBytes) / 1048576) + 200;
        Settings.Update(s => (s.KeepAllCovers, s.CoverCacheLimitMb) = (false, Math.Max(s.CoverCacheLimitMb, size))); // A la vez: entre medias no debe borrarse nada.
        _keepStop?.Cancel();
        try { if (_keeping is { } running) await running; } catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
    }

    public async Task CheckUpdateAsync()
    {
        var latest = await UpdateCheck.LatestAsync(_http, _stop.Token);
        Settings.Update(s => (s.LatestVersion, s.LastUpdateCheckUtc) = (latest, DateTime.UtcNow));
        UpdateChanged?.Invoke();
    }

    /// <summary>Solo se actualiza la copia instalada: el instalador no sabe nada de otras.</summary>
    public static bool CanUpdate => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "LinkPulse").Equals(Path.GetDirectoryName(Environment.ProcessPath), StringComparison.OrdinalIgnoreCase);
    private Task? _updating;
    /// <summary>De 0 a 1 mientras se descarga una versión nueva; null si no.</summary>
    public double? UpdateProgress { get; private set; }

    /// <summary>Descarga la última versión de GitHub, la comprueba y abre el instalador, que cierra LinkPulse guardando la sesión y vuelve a abrirlo.</summary>
    public Task UpdateAsync() => _updating is { IsCompleted: false } ? _updating : _updating = RunUpdateAsync();

    private async Task RunUpdateAsync()
    {
        (UpdateProgress, var shown, var active) = (0, 0.0, true);
        UpdateChanged?.Invoke();
        try
        {
            var update = await UpdateCheck.FindAsync(_http, _stop.Token);
            if (update is null || !UpdateCheck.IsNewer(update.Version, typeof(AppHost).Assembly.GetName().Version)) throw new InvalidDataException(Tr("La versión publicada no trae un instalador que se pueda comprobar."));
            var folder = Path.Combine(Paths.Root, "actualizacion");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            var file = await UpdateCheck.DownloadAsync(_http, update, folder, new Progress<double>(p => { if (!active) return; UpdateProgress = p; if (p - shown >= 0.01) { shown = p; UpdateChanged?.Invoke(); } }), _stop.Token);
            Log.Info($"Versión {update.Version} descargada y comprobada; se abre el instalador");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file, "/SILENT /ABRIR=1") { UseShellExecute = false })!.Dispose();
        }
        catch (Exception ex) when (!_stop.IsCancellationRequested) { Log.Warn("No se pudo actualizar: " + ex.Message); if (ex is OperationCanceledException) throw new TimeoutException(ex.Message, ex); throw; }
        finally { active = false; UpdateProgress = null; UpdateChanged?.Invoke(); }
    }

    public void ExportBackup(string file) => Backup.Export(_db, Settings.Current, file);

    public BackupResult ImportBackup(BackupFile copy)
    {
        var result = Backup.Import(copy, _db, Settings);
        Library.Load();
        Library.NotifyFavorites(); // Para los móviles conectados.
        History.NotifyChanged();
        Personal.Reload();
        Personal.Adopt(Settings); // Lo que traiga una copia anterior a la 1.14.
        Log.Info($"Copia importada: {result.Sessions} sesiones y {result.Games} juegos nuevos");
        return result;
    }

    public void DismissUpdate() { Settings.Update(s => s.DismissedVersion = s.LatestVersion); UpdateChanged?.Invoke(); }

    /// <summary>Portadas de los juegos del usuario: jugados, favoritos, con ficha o añadidos por él. Se guardan siempre.</summary>
    private IEnumerable<(string? Url, string? Alt)> Mine()
    {
        (string?, string?) Of(string id, string? cover) => Library.Find(id) is { } g ? (g.CoverUrl, g.AltCoverUrl) : (cover, null);
        return History.TopGames(2000).Select(g => Of(g.GameId, g.CoverUrl)).Concat(History.Cards().Select(c => Of(c.GameId, c.CoverUrl)))
            .Concat(Library.Query(null, LibraryFilter.Favorites, LibrarySort.TitleAscending).Concat(Library.Query(null, LibraryFilter.Custom, LibrarySort.TitleAscending)).Select(g => (g.CoverUrl, g.AltCoverUrl))).Distinct();
    }

    /// <summary>Lo que se ve al abrir Inicio.</summary>
    private IEnumerable<(string?, string?)> Shelves() => Shelf(LibraryFilter.NewReleases).Concat(Shelf(LibraryFilter.Upcoming)).Select(g => (g.CoverUrl, g.AltCoverUrl));

    /// <summary>Estantes de Inicio: solo juegos de Switch 2 con portada.</summary>
    public IReadOnlyList<Game> Shelf(LibraryFilter filter) => [.. Library.Query(null, filter, LibrarySort.TitleAscending).Where(g => g.Platform == GamePlatform.Switch2 && (g.CoverUrl ?? g.AltCoverUrl) is not null).Take(16)];

    private async Task MaintenanceAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), _stop.Token); // Fuera del arranque de Windows.
            // El instalador de la última actualización ya no hace falta.
            if (UpdateProgress is null && Path.Combine(Paths.Root, "actualizacion") is var used && Directory.Exists(used)) try { Directory.Delete(used, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            while (true) // La aplicación puede pasar semanas en la bandeja.
            {
                try { if (!Settings.Current.KeepAllCovers && CoversProgress is null) await Task.Run(() => Covers.Trim(Settings.Current.CoverCacheLimitMb, Mine().Concat(Shelves()).SelectMany(c => new[] { c.Item1, c.Item2 }))); }
                catch (Exception ex) when (!_stop.IsCancellationRequested) { Log.Warn("Caché de portadas: " + ex.Message); }
                try
                {
                    if (Settings.Current.AutoUpdateCatalog && DateTime.UtcNow - (Settings.Current.LastCatalogUpdateUtc ?? DateTime.MinValue) > TimeSpan.FromHours(12)) await UpdateCatalogAsync(null, _stop.Token);
                }
                catch (Exception ex) when (!_stop.IsCancellationRequested) { Log.Warn("Catálogo sin actualizar: " + ex.Message); }
                try
                {
                    if (Settings.Current.CheckUpdates && DateTime.UtcNow - (Settings.Current.LastUpdateCheckUtc ?? DateTime.MinValue) > TimeSpan.FromHours(24)) await CheckUpdateAsync();
                }
                catch (Exception ex) when (!_stop.IsCancellationRequested) { Log.Warn("Versión nueva sin comprobar: " + ex.Message); }
                try { if (await Task.Run(() => Covers.KeepAsync(Mine().Concat(Shelves()).ToList(), _stop.Token)) is > 0 and var saved) Log.Info($"{saved} portadas guardadas para verlas sin conexión"); }
                catch (Exception ex) when (!_stop.IsCancellationRequested) { Log.Warn("Portadas sin guardar: " + ex.Message); }
                // Las de los juegos nuevos, o lo que quedó a medias al cerrar la aplicación.
                if (Settings.Current.KeepAllCovers) _ = ResumeCoversAsync(); // Sin esperarla: puede tardar, y lo demás debe seguir.
                await Task.Delay(TimeSpan.FromHours(1), _stop.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("Mantenimiento aplazado: " + ex.Message); }
    }

    private void OnSettingsChanged()
    {
        if (PresenceKey() is var p && p != _presenceSettings) { _presenceSettings = p; Activity.Refresh(Library); }
        if (CaptureKey() is var c && c != _captureSettings) { _captureSettings = c; Capture.CheckNow(); }
    }

    private (TitleMode, string) PresenceKey() => (Settings.Current.TitleMode, Settings.Current.SmallImage);
    private (bool, int, int) CaptureKey() => (Settings.Current.CaptureEnabled, Settings.Current.ProbeIntervalSeconds, Settings.Current.SignalLostDelaySeconds);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _loading; } catch (Exception ex) { Log.Error("Biblioteca", ex); }
        // Un fallo al cerrar una pieza no debe impedir que se guarde la partida.
        async Task Close(Func<ValueTask> piece) { try { await piece(); } catch (Exception ex) { Log.Error("Cierre", ex); } }
        await Close(Remote.DisposeAsync);
        await Close(() => { Activity.Dispose(); return default; }); // Antes que el visor, que puede tardar en cerrar: la partida es lo primero.
        await Close(Viewer.DisposeAsync);
        await Close(Capture.DisposeAsync);
        await Close(Discord.DisposeAsync);
        _http.Dispose();
        Log.Info("Cierre correcto");
    }
}

/// <param name="Since">Cuándo empezó, en milisegundos de <see cref="Environment.TickCount64"/>.</param>
public sealed record CoverDownload(int Done, int Total, long Since, bool Waiting = false);
