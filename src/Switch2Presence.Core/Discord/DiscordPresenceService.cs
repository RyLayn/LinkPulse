using System.Text.Json.Nodes;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Discord;

public enum DiscordState { NotConfigured, DiscordNotRunning, Connecting, Connected, InvalidApplicationId, Offline, NotResponding }

/// <summary>Resultado confirmado por el propio Discord en su respuesta a SET_ACTIVITY.</summary>
public sealed record PublishResult(bool Accepted, string? Error, string? ReturnedName, string? ReturnedLargeImage, bool GameAsName)
{
    /// <summary>Discord sustituye las URL externas por un identificador "mp:" cuando las registra en su proxy de imágenes.</summary>
    public bool CoverRegistered => ReturnedLargeImage?.StartsWith("mp:", StringComparison.Ordinal) == true;
}

/// <summary>Mantiene la conexión con Discord y publica siempre el último estado pedido, también tras reconectar.</summary>
public sealed class DiscordPresenceService : IAsyncDisposable
{
    private readonly SettingsStore _settings;
    private readonly string _pipePrefix;
    private readonly TimeSpan _pollInterval;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Queue<long> _sent = new();
    private TaskCompletionSource _wake = NewSignal();
    private Presence? _desired;
    private long _revision;
    private Task? _loop;
    private string _lastAppId;
    private bool _nameIgnored;
    private TitleMode _lastTitleMode;
    private readonly DiscordAccount? _account;
    private readonly Func<ulong, ISocialClient>? _social;

    public DiscordPresenceService(SettingsStore settings, string pipePrefix = "discord-ipc-", TimeSpan? pollInterval = null, DiscordAccount? account = null, Func<ulong, ISocialClient>? social = null)
    {
        (_account, _social) = (account, social);
        if (_account is not null) _account.Changed += Wake;
        (_settings, _pipePrefix, _pollInterval) = (settings, pipePrefix, pollInterval ?? TimeSpan.FromSeconds(5));
        _lastAppId = settings.Current.ActiveApplicationId;
        _lastTitleMode = settings.Current.TitleMode;
        _settings.Changed += OnSettingsChanged;
    }

    public DiscordState State { get; private set; } = DiscordState.NotConfigured;
    public string? UserName { get; private set; }
    public PublishResult? LastResult { get; private set; }
    /// <summary>Lo que se está mostrando en Discord, o null.</summary>
    public Presence? Published { get; private set; }
    public event Action? Changed;
    /// <summary>Con la cuenta conectada se publica directamente; si no, a través del Discord abierto en este equipo. Nunca por las dos vías.</summary>
    public bool UsesAccount => _social is not null && _account?.Works(_settings.Current.ActiveApplicationId) == true;

    public static bool IsValidApplicationId(string? id) => id is { Length: >= 17 and <= 20 } && id.All(char.IsAsciiDigit);

    public void Start() => _loop ??= Task.Run(() => RunAsync(_stop.Token));

    /// <summary>Pide mostrar una actividad (o ninguna, con null). No espera a Discord.</summary>
    public void Set(Presence? presence)
    {
        lock (_gate)
        {
            if (SameAs(_desired, presence)) return; // Nada que cambiar: no gasta uno de los envíos permitidos.
            _desired = presence;
            _revision++;
        }
        Wake();
    }

    /// <summary>La hora de inicio se recalcula en cada envío y puede variar unos milisegundos.</summary>
    private static bool SameAs(Presence? a, Presence? b) =>
        a is null || b is null ? ReferenceEquals(a, b) : a with { Start = b.Start } == b && (a.Start - b.Start).Duration() < TimeSpan.FromSeconds(1);

    private void OnSettingsChanged()
    {
        lock (_gate)
        {
            var s = _settings.Current;
            if (s.ActiveApplicationId == _lastAppId && s.TitleMode == _lastTitleMode) return;
            (_lastAppId, _lastTitleMode) = (s.ActiveApplicationId, s.TitleMode);
            _revision++;
        }
        Wake();
    }

    /// <summary>Un fallo imprevisto no debe dejar la aplicación sin Discord hasta reiniciarla.</summary>
    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await ConnectLoopAsync(ct); }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log.Error("Discord: fallo imprevisto; se reintenta en 10 segundos", ex);
                SetState(DiscordState.Offline);
                await WaitAsync(NewSignal(), TimeSpan.FromSeconds(10), ct);
            }
        }
    }

    private async Task ConnectLoopAsync(CancellationToken ct)
    {
        string? rejectedId = null, warned = null;
        while (!ct.IsCancellationRequested)
        {
            var wake = CurrentSignal();
            var appId = _settings.Current.ActiveApplicationId;
            if (!IsValidApplicationId(appId)) { SetState(DiscordState.NotConfigured); await WaitAsync(wake, Timeout.InfiniteTimeSpan, ct); continue; }
            if (UsesAccount) { await ServeAccountAsync(appId, ct); continue; }
            // Puede ser un tropiezo de Discord al arrancar: se vuelve a probar de vez en cuando, sin alternar el aviso.
            if (appId == rejectedId) { rejectedId = null; await WaitAsync(wake, TimeSpan.FromMinutes(1), ct); continue; }

            var pipes = DiscordIpcConnection.FindPipes(_pipePrefix);
            if (pipes.Length == 0) { SetState(DiscordState.DiscordNotRunning); await WaitAsync(wake, _pollInterval, ct); continue; }

            var silent = false;
            foreach (var pipe in pipes)
            {
                try
                {
                    if (State is not (DiscordState.NotResponding or DiscordState.InvalidApplicationId)) SetState(DiscordState.Connecting); // Si ya no contestaba, no se alterna el aviso en cada intento.
                    await using var connection = await DiscordIpcConnection.ConnectAsync(pipe, appId, ct);
                    _nameIgnored = false;
                    warned = null;
                    UserName = connection.UserName;
                    SetState(DiscordState.Connected);
                    Log.Info($"Conectado a Discord por {pipe}");
                    await ServeAsync(connection, appId, ct);
                    break;
                }
                catch (DiscordClosedException ex) when (ex.Code == 4000)
                {
                    rejectedId = appId;
                    SetState(DiscordState.InvalidApplicationId);
                    if (warned != ex.Message) Log.Warn(warned = ex.Message);
                    break;
                }
                catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    silent |= ex is TimeoutException;
                    // Una vez por fallo: Discord puede pasar horas sin contestar.
                    if (warned != ex.Message) Log.Warn($"Discord ({pipe}): {warned = ex.Message}");
                }
                catch (OperationCanceledException) { break; }
            }
            Published = null;
            UserName = null;
            if (UsesAccount) continue;
            // Discord está abierto, pero su canal local se ha quedado colgado: decir que está cerrado confundiría.
            if (silent && !ct.IsCancellationRequested) { SetState(DiscordState.NotResponding); await WaitAsync(CurrentSignal(), _pollInterval * 2, ct); }
            else if (rejectedId is null && State is DiscordState.Connected or DiscordState.Connecting or DiscordState.NotResponding or DiscordState.InvalidApplicationId)
            {
                SetState(DiscordState.DiscordNotRunning);
                await WaitAsync(CurrentSignal(), TimeSpan.FromSeconds(Math.Min(2, _pollInterval.TotalSeconds)), ct);
            }
        }
    }

    /// <summary>Atiende una conexión hasta que se corta, cambia el Application ID o se cierra la aplicación.</summary>
    private async Task ServeAsync(DiscordIpcConnection connection, string appId, CancellationToken outer)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(outer);
        var ct = cts.Token;
        long done = -1;
        var shown = false;
        // Una sola lectura pendiente en todo momento: así se detecta el cierre de Discord sin sondeos.
        var read = connection.ReadAsync(ct);
        try
        {
            while (true)
            {
                var wake = CurrentSignal();
                Presence? desired;
                long revision;
                lock (_gate) (desired, revision) = (_desired, _revision);
                if (_settings.Current.ActiveApplicationId != appId || UsesAccount)
                {
                    await connection.SetActivityAsync(null, NewNonce(), ct);
                    return;
                }
                if (revision != done && (desired is not null || shown))
                {
                    // Retirar la actividad nunca espera: al pulsar DETENER debe desaparecer al momento.
                    if (desired is not null) await RespectRateLimitAsync(ct);
                    lock (_gate) (desired, revision) = (_desired, _revision);
                    if (desired is null && !shown) continue;
                    (read, var result) = await PublishAsync(connection, read, desired, ct);
                    LastResult = desired is null ? null : result;
                    Published = result.Accepted ? desired : null;
                    shown = Published is not null || (shown && !result.Accepted);
                    done = revision;
                    Changed?.Invoke();
                    continue;
                }
                done = revision;
                if (await Task.WhenAny(read, wake.Task) == read)
                {
                    await read;
                    read = connection.ReadAsync(ct);
                }
            }
        }
        catch (OperationCanceledException) when (outer.IsCancellationRequested)
        {
            throw;
        }
        finally
        {
            await cts.CancelAsync();
            _ = read.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
    }

    private async Task<(Task<JsonNode> Read, PublishResult Result)> PublishAsync(DiscordIpcConnection connection, Task<JsonNode> read, Presence? presence, CancellationToken ct)
    {
        var gameAsName = presence is not null && _settings.Current.TitleMode == TitleMode.Automatic && !_nameIgnored;
        while (true)
        {
            var nonce = NewNonce();
            _sent.Enqueue(Environment.TickCount64);
            await connection.SetActivityAsync(presence?.ToActivity(gameAsName), nonce, ct);
            JsonNode answer;
            do
            {
                try { answer = await read.WaitAsync(TimeSpan.FromSeconds(15), ct); }
                catch (TimeoutException) { throw new IOException(Tr("Discord no confirmó la actividad.")); }
                read = connection.ReadAsync(ct);
            } while ((string?)answer["nonce"] != nonce);

            var data = answer["data"];
            var failed = (string?)answer["evt"] == "ERROR";
            var returnedName = failed ? null : (string?)data?["name"];
            if (gameAsName && (failed || returnedName != Presence.Fit(presence!.GameTitle)))
            {
                // Discord no aceptó el juego como título: se repite con el nombre en "details" para que nunca falte.
                Log.Info("Discord no aplicó el título personalizado; se usa el modo compatible.");
                _nameIgnored = !failed;
                if (!await RespectRateLimitAsync(ct)) presence = null; // Se pulsó DETENER durante la espera.
                gameAsName = false;
                continue;
            }
            var error = failed ? (string?)data?["message"] ?? Tr("Error desconocido") : null;
            if (error is not null) Log.Warn("Discord rechazó la actividad: " + error);
            else Log.Info(presence is null ? "Actividad retirada de Discord" : $"Actividad publicada: {presence.GameTitle} (imagen: {(string?)data?["assets"]?["large_image"] ?? "ninguna"})");
            return (read, new PublishResult(!failed, error, returnedName, (string?)data?["assets"]?["large_image"], gameAsName));
        }
    }

    /// <summary>Discord documenta 5 cambios cada 20 s; se dejan 4 porque el modo automático puede necesitar un reenvío.</summary>
    /// <returns>False si durante la espera se pidió retirar la actividad: eso no debe esperar.</returns>
    private async Task<bool> RespectRateLimitAsync(CancellationToken ct)
    {
        while (true)
        {
            var wake = CurrentSignal();
            lock (_gate) if (_desired is null) return false;
            while (_sent.Count > 0 && Environment.TickCount64 - _sent.Peek() >= 20_000) _sent.Dequeue();
            if (_sent.Count < 4) return true;
            await WaitAsync(wake, TimeSpan.FromMilliseconds(20_020 - (Environment.TickCount64 - _sent.Peek())), ct);
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Publica con la cuenta, sin Discord abierto. Solo se conecta mientras hay un juego que mostrar: así no aparentas estar en línea sin jugar.
    /// </summary>
    private async Task ServeAccountAsync(string appId, CancellationToken ct)
    {
        ISocialClient? client = null;
        long done = -1, since = 0, checkedAt = 0;
        var (ready, renew, failures) = (false, false, 0);
        void Close() { client?.Dispose(); client = null; ready = false; done = -1; }
        async Task FailAsync(string why, TaskCompletionSource wake)
        {
            Close();
            Log.Warn("Discord (cuenta): " + why);
            SetState(DiscordState.Offline);
            // El primer reintento es inmediato: suele ser un permiso por renovar.
            if (failures++ > 0) await WaitAsync(wake, TimeSpan.FromSeconds(Math.Min(60, 2 << Math.Min(failures, 5))), ct);
        }
        try
        {
            while (!ct.IsCancellationRequested && UsesAccount && _settings.Current.ActiveApplicationId == appId)
            {
                var wake = CurrentSignal();
                Presence? desired;
                long revision;
                lock (_gate) (desired, revision) = (_desired, _revision);
                if (desired is null)
                {
                    if (client is not null && done != revision) { client.Clear(); client.Pump(); since = Environment.TickCount64; Log.Info("Actividad retirada de Discord"); }
                    done = revision;
                    (LastResult, Published) = (null, null);
                    UserName = _account!.Name;
                    if (client is null) { SetState(DiscordState.Connected, notify: true); await WaitAsync(wake, Timeout.InfiniteTimeSpan, ct); continue; }
                    Changed?.Invoke();
                    // Un margen corto por si solo estás cambiando de juego.
                    while (!wake.Task.IsCompleted && !ct.IsCancellationRequested && Environment.TickCount64 - since < 15_000) { client.Pump(); await WaitAsync(wake, TimeSpan.FromMilliseconds(500), ct); }
                    if (!wake.Task.IsCompleted) Close();
                    continue;
                }
                try
                {
                    if (client is null)
                    {
                        SetState(DiscordState.Connecting);
                        if (await _account!.GetTokenAsync(renew, ct) is not { } token) continue;
                        renew = false;
                        client = _social!(ulong.Parse(appId));
                        client.SetToken(token, connect: true);
                        since = checkedAt = Environment.TickCount64;
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or TimeoutException or DiscordAccount.OAuthException) { await FailAsync(ex.Message, wake); continue; }
                client.Pump();
                if (client.Status == SocialStatus.Closed) { renew = client.Unauthorized; await FailAsync(client.Error ?? Tr("conexión cerrada"), wake); continue; }
                if (client.Status == SocialStatus.Connecting)
                {
                    if (ready) (ready, done, since) = (false, -1, Environment.TickCount64); // Al volver habrá que publicar otra vez.
                    SetState(DiscordState.Connecting);
                    if (Environment.TickCount64 - since > 60_000) await FailAsync(Tr("sin respuesta"), wake);
                    else await WaitAsync(NewSignal(), TimeSpan.FromMilliseconds(100), ct);
                    continue;
                }
                if (!ready)
                {
                    (ready, failures) = (true, 0);
                    UserName = client.UserName ?? _account!.Name;
                    SetState(DiscordState.Connected);
                    Log.Info("Conectado a Discord con la cuenta");
                }
                if (revision != done)
                {
                    if (!await RespectRateLimitAsync(ct)) continue;
                    lock (_gate) (desired, revision) = (_desired, _revision);
                    if (desired is null) continue;
                    var gameAsName = _settings.Current.TitleMode == TitleMode.Automatic;
                    var answer = new TaskCompletionSource<string?>();
                    _sent.Enqueue(Environment.TickCount64);
                    client.Update(desired, gameAsName, error => answer.TrySetResult(error));
                    var sentAt = Environment.TickCount64;
                    while (!answer.Task.IsCompleted && client.Status == SocialStatus.Ready && Environment.TickCount64 - sentAt < 15_000)
                    {
                        client.Pump();
                        await WaitAsync(NewSignal(), TimeSpan.FromMilliseconds(50), ct);
                        ct.ThrowIfCancellationRequested();
                    }
                    if (client.Status != SocialStatus.Ready) continue;
                    if (!answer.Task.IsCompleted) { await FailAsync(Tr("no confirmó la actividad"), wake); continue; }
                    var error = answer.Task.Result;
                    if (error is null) Log.Info($"Actividad publicada con la cuenta: {desired.GameTitle}"); else Log.Warn("Discord rechazó la actividad: " + error);
                    LastResult = new PublishResult(error is null, error, gameAsName ? desired.GameTitle : null, null, gameAsName);
                    Published = error is null ? desired : null;
                    done = revision;
                    Changed?.Invoke();
                    continue;
                }
                if (Environment.TickCount64 - checkedAt > 3_600_000)
                {
                    checkedAt = Environment.TickCount64;
                    try { if (await _account!.GetTokenAsync(false, ct) is { } token) client.SetToken(token, connect: false); }
                    catch (Exception ex) when (ex is HttpRequestException or TimeoutException or DiscordAccount.OAuthException) { Log.Warn("Permiso sin renovar: " + ex.Message); }
                }
                await WaitAsync(wake, TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (client is not null) { client.Clear(); client.Pump(); }
            Close();
            (LastResult, Published, UserName) = (null, null, null);
        }
    }

    private void SetState(DiscordState state, bool notify)
    {
        if (State == state && notify) Changed?.Invoke(); else SetState(state);
    }

    private void SetState(DiscordState state)
    {
        if (State == state) return;
        State = state;
        if (state != DiscordState.Connected) Published = null;
        Changed?.Invoke();
    }

    private static string NewNonce() => Guid.NewGuid().ToString();
    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TaskCompletionSource CurrentSignal() { lock (_gate) { if (_wake.Task.IsCompleted) _wake = NewSignal(); return _wake; } }
    private void Wake() { lock (_gate) _wake.TrySetResult(); }

    private static async Task WaitAsync(TaskCompletionSource wake, TimeSpan timeout, CancellationToken ct)
    {
        try { await wake.Task.WaitAsync(timeout, ct); }
        catch (Exception e) when (e is TimeoutException or OperationCanceledException) { }
    }

    public async ValueTask DisposeAsync()
    {
        _settings.Changed -= OnSettingsChanged;
        if (_account is not null) _account.Changed -= Wake;
        await _stop.CancelAsync();
        if (_loop is not null) await _loop; // Al cerrarse la tubería, Discord retira la actividad por sí mismo.
        _stop.Dispose();
    }
}
