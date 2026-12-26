using System.Net;
using System.Net.Http;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Data;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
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
    private readonly CancellationTokenSource _stop = new();
    private (TitleMode, string, string, bool, string, bool) _presenceSettings;
    private (bool, int, int) _captureSettings;

    /// <summary>Lectura de la biblioteca, en paralelo con la creación de la ventana.</summary>
    private readonly Task _loading;

    public AppPaths Paths { get; } = new();
    public SettingsStore Settings { get; }
    public GameLibrary Library { get; }
    public HistoryRepository History { get; }
    public CoverCache Covers { get; }
    public NintendoCatalog Catalog { get; }
    public DiscordAccount Account { get; }
    public DiscordPresenceService Discord { get; }
    public ActivityController Activity { get; }
    public CaptureMonitor Capture { get; }
    public ConsoleViewer Viewer { get; }
    public RemoteServer Remote { get; }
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
        var db = new Database(Paths.Database);
        Library = new GameLibrary(db);
        History = new HistoryRepository(db);
        if (History.RecoverUnclosed() is > 0 and var n) Log.Warn($"{n} sesión(es) recuperadas de un cierre inesperado");
        _loading = Task.Run(() => Library.Load(AppPaths.SeedCatalog));
        Covers = new CoverCache(_http, Paths.Covers);
        Catalog = new NintendoCatalog(_http);
        Account = new DiscordAccount(_http, Paths.DiscordAccount);
        Discord = new DiscordPresenceService(Settings, account: Account, social: SocialClient.Included ? id => new SocialClient(id) : null);
        Activity = new ActivityController(Settings, History, Discord.Set, Covers);
        Capture = new CaptureMonitor(Settings);
        Viewer = new ConsoleViewer(Settings, Capture);
        Capture.Transition += Activity.OnSignal;
        Capture.Changed += () => Activity.OnCapture(Capture.State, Capture.Mode == OperatingMode.WithCard, Capture.FramesProveSignal);
        Remote = new RemoteServer(Settings, Activity, Library, History, Discord, Capture, Paths.RemoteIdentity);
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
    public async Task<(int Added, int Total)> UpdateCatalogAsync(IProgress<string>? progress, CancellationToken ct = default)
    {
        // Lo normal es pedir solo lo cambiado (unas decenas de fichas). Una vez al mes se revisa el catálogo entero.
        var (now, known) = (DateTime.UtcNow, Library.CatalogDate());
        var full = now - (Settings.Current.LastFullCatalogUtc ?? known) > TimeSpan.FromDays(30);
        var entries = await Catalog.DownloadAsync(progress, full ? null : known.AddDays(-2), ct);
        if (full && entries.Count < 1000) throw new InvalidOperationException("Nintendo devolvió un catálogo incompleto; se conserva el actual.");
        var result = await Task.Run(() => Library.Import(entries, DateTime.UtcNow.ToString("yyyy-MM-dd")), ct);
        Settings.Update(s => { s.LastCatalogUpdateUtc = now; if (full) s.LastFullCatalogUtc = now; });
        Log.Info($"Catálogo actualizado ({(full ? "completo" : "novedades")}): {result.Total} fichas, {result.Added} juegos nuevos");
        return result;
    }

    public async Task CheckUpdateAsync()
    {
        var latest = await UpdateCheck.LatestAsync(_http, _stop.Token);
        Settings.Update(s => (s.LatestVersion, s.LastUpdateCheckUtc) = (latest, DateTime.UtcNow));
        UpdateChanged?.Invoke();
    }

    public void DismissUpdate() { Settings.Update(s => s.DismissedVersion = s.LatestVersion); UpdateChanged?.Invoke(); }

    private async Task MaintenanceAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(30), _stop.Token); // Fuera del arranque de Windows.
            while (true) // La aplicación puede pasar semanas en la bandeja.
            {
                try { await Task.Run(() => Covers.Trim(Settings.Current.CoverCacheLimitMb)); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Log.Warn("Caché de portadas: " + ex.Message); }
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

    private (TitleMode, string, string, bool, string, bool) PresenceKey() => (Settings.Current.TitleMode, Settings.Current.PlatformText, Settings.Current.SmallImage, Settings.Current.ShowTime, Settings.Current.FriendCode, Settings.Current.LinkButton);
    private (bool, int, int) CaptureKey() => (Settings.Current.CaptureEnabled, Settings.Current.ProbeIntervalSeconds, Settings.Current.SignalLostDelaySeconds);

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try { await _loading; } catch (Exception ex) { Log.Error("Biblioteca", ex); }
        await Remote.DisposeAsync();
        await Viewer.DisposeAsync();
        Activity.Dispose();
        await Capture.DisposeAsync();
        await Discord.DisposeAsync();
        _http.Dispose();
        Log.Info("Cierre correcto");
    }
}
