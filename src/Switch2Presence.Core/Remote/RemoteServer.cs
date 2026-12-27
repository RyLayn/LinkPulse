using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.Core.Remote;

/// <summary>Móvil vinculado. Solo se guarda el resumen del token, no el token.</summary>
public sealed record PairedDevice(string Id, string Name, string TokenHash, DateTime PairedUtc);

/// <summary>
/// Control desde el móvil por la red local: TLS con un mensaje JSON por línea.
/// Desactivado por defecto; solo admite direcciones privadas y dispositivos vinculados con el código QR.
/// </summary>
public sealed class RemoteServer : IAsyncDisposable
{
    public const int DefaultPort = 47262;
    private const int MaxLine = 256 * 1024, MaxClients = 16, MaxUnknownPerAddress = 4;
    private static readonly TimeSpan CodeLife = TimeSpan.FromMinutes(5), HandshakeLimit = TimeSpan.FromSeconds(10), IdleLimit = TimeSpan.FromSeconds(75);

    private readonly SettingsStore _settings;
    private readonly ActivityController _activity;
    private readonly GameLibrary _library;
    private readonly HistoryRepository _history;
    private readonly DiscordPresenceService _discord;
    private readonly CaptureMonitor _capture;
    private readonly PersonalStore? _personal;
    private readonly string _identityFile;
    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<Client, byte> _clients = new();
    private readonly SemaphoreSlim _change = new(1);
    private readonly Lock _gate = new();
    private RemoteIdentity? _identity;
    private TcpListener? _listener;
    private UdpClient? _discovery;
    private CancellationTokenSource? _stop;
    private string? _code, _store;
    private DateTimeOffset _codeUntil;
    private int _pushPending;

    public RemoteServer(SettingsStore settings, ActivityController activity, GameLibrary library, HistoryRepository history,
        DiscordPresenceService discord, CaptureMonitor capture, string identityFile, TimeProvider? time = null, PersonalStore? personal = null)
    {
        (_settings, _activity, _library, _history, _discord, _capture, _identityFile, _time) =
            (settings, activity, library, history, discord, capture, identityFile, time ?? TimeProvider.System);
        _activity.Changed += QueuePush;
        _discord.Changed += QueuePush;
        _capture.Changed += QueuePush;
        _library.FavoritesChanged += QueuePush;
        _history.Changed += QueuePush;
        if ((_personal = personal) is not null) _personal.Changed += QueuePush;
        _settings.Changed += OnSettings;
    }

    public bool IsRunning => _listener is not null;
    public string? Error { get; private set; }
    public int Port { get; private set; }
    public IReadOnlyList<string> ConnectedDevices => [.. _clients.Keys.Where(c => c.DeviceId is not null).Select(c => c.DeviceId!).Distinct()];
    public event Action? Changed;

    private void OnSettings() => _ = ApplyAsync();

    /// <summary>Arranca o detiene la escucha según la configuración.</summary>
    public async Task ApplyAsync()
    {
        await _change.WaitAsync();
        try
        {
            if (_settings.Current.RemoteEnabled == IsRunning) { DropUnpaired(); return; }
            if (IsRunning) await StopAsync(); else Start();
        }
        finally { _change.Release(); }
        Changed?.Invoke();
    }

    private void Start()
    {
        try
        {
            _identity ??= RemoteIdentity.LoadOrCreate(_identityFile);
            var listener = new TcpListener(IPAddress.Any, _settings.Current.RemotePort) { ExclusiveAddressUse = true };
            listener.Start();
            (_listener, Port, Error) = (listener, ((IPEndPoint)listener.LocalEndpoint).Port, null);
            _stop = new CancellationTokenSource();
            _ = AcceptAsync(listener, _stop.Token);
            try
            {
                _discovery = new UdpClient(new IPEndPoint(IPAddress.Any, Port));
                _ = DiscoveryAsync(_discovery, _stop.Token);
            }
            catch (SocketException ex) { Log.Warn("Búsqueda automática en la red no disponible: " + ex.Message); }
            Log.Info($"Control desde el móvil activo en el puerto {Port}");
        }
        catch (Exception ex) when (ex is SocketException or CryptographicException or IOException or UnauthorizedAccessException)
        {
            Error = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse or SocketError.AccessDenied } ? Tf($"El puerto {_settings.Current.RemotePort} está ocupado por otro programa.") : ex.Message;
            Log.Error("Control desde el móvil", ex);
        }
    }

    private async Task StopAsync()
    {
        if (_stop is not null) await _stop.CancelAsync();
        _listener?.Stop();
        _discovery?.Dispose();
        foreach (var c in _clients.Keys) c.Dispose();
        _clients.Clear();
        (_listener, _discovery, _stop) = (null, null, null);
        lock (_gate) _code = null;
        Log.Info("Control desde el móvil detenido");
    }

    /// <summary>Crea el enlace del código QR. Contiene un secreto de un solo uso que caduca a los 5 minutos.</summary>
    public string CreatePairingLink()
    {
        if (!IsRunning) throw new InvalidOperationException(Error ?? Lang.Tr("El control desde el móvil está desactivado."));
        lock (_gate) (_code, _codeUntil) = (RemoteIdentity.Base64Url(RandomNumberGenerator.GetBytes(16)), _time.GetUtcNow() + CodeLife);
        return $"s2dp://vincular?v=1&h={string.Join(',', LocalAddresses())}&p={Port}&f={_identity!.Fingerprint}&c={_code}&n={Uri.EscapeDataString(Environment.MachineName)}";
    }

    public void CancelPairing() { lock (_gate) _code = null; }

    public void Unpair(string deviceId)
    {
        _settings.Update(s => s.RemoteDevices = [.. s.RemoteDevices.Where(d => d.Id != deviceId)]);
        DropUnpaired();
        Changed?.Invoke();
    }

    private void DropUnpaired()
    {
        foreach (var c in _clients.Keys)
            if (c.DeviceId is { } id && _settings.Current.RemoteDevices.All(d => d.Id != id)) c.Dispose();
    }

    /// <summary>Direcciones IPv4 privadas; primero las de adaptadores con puerta de enlace (la red de casa).</summary>
    public static IReadOnlyList<string> LocalAddresses() =>
        [.. NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .Select(n => n.GetIPProperties())
            .OrderByDescending(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)))
            .SelectMany(p => p.UnicastAddresses.Select(u => u.Address))
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsLocal(a) && a.GetAddressBytes()[0] != 169)
            .Select(a => a.ToString()).Distinct().Take(4)];

    public static bool IsLocal(IPAddress address)
    {
        if (IPAddress.IsLoopback(address)) return true;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
    }

    private async Task AcceptAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var tcp = await listener.AcceptTcpClientAsync(ct);
                var from = ((IPEndPoint)tcp.Client.RemoteEndPoint!).Address;
                // Un equipo sin vincular no puede ocupar todas las conexiones y dejar fuera al móvil.
                if (_clients.Count >= MaxClients || !IsLocal(from) || _clients.Keys.Count(c => c.DeviceId is null && c.From.Equals(from)) >= MaxUnknownPerAddress) { tcp.Dispose(); continue; }
                var client = new Client(tcp, from);
                _clients[client] = 0;
                _ = Task.Run(() => ServeAsync(client, ct), CancellationToken.None);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (Exception ex) when (ex is SocketException or InvalidOperationException)
            {
                if (ct.IsCancellationRequested) return;
                Log.Warn("Conexión entrante: " + ex.Message);
                await Task.Delay(200, CancellationToken.None);
            }
        }
    }

    private async Task ServeAsync(Client client, CancellationToken stop)
    {
        try
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(HandshakeLimit);
                await client.OpenAsync(_identity!.Certificate, limit.Token);
                var hello = await client.ReadAsync(limit.Token);
                if (hello is null || !await AuthenticateAsync(client, hello, limit.Token)) return;
            }
            Changed?.Invoke();
            await client.SendAsync(new JsonObject { ["state"] = State() });
            while (true)
            {
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(stop);
                idle.CancelAfter(IdleLimit);
                if (await client.ReadAsync(idle.Token) is not { } message) return;
                JsonObject answer;
                try { answer = Handle(message); }
                catch (Exception ex) when (ex is InvalidOperationException or FormatException or JsonException or ArgumentException or OverflowException or System.Data.Common.DbException)
                {
                    answer = new JsonObject { ["error"] = "Petición no válida." };
                    Log.Warn("Petición del móvil no válida: " + ex.Message);
                }
                if (message["n"] is { } n) answer["n"] = n.DeepClone();
                await client.SendAsync(answer);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or AuthenticationException or JsonException or SocketException or InvalidOperationException) { }
        catch (Exception ex) { Log.Error("Conexión con el móvil", ex); }
        finally
        {
            _clients.TryRemove(client, out _);
            client.Dispose();
            if (client.DeviceId is not null) Changed?.Invoke();
        }
    }

    private async Task<bool> AuthenticateAsync(Client client, JsonObject hello, CancellationToken ct)
    {
        switch ((string?)hello["op"])
        {
            case "pair" when TakeCode((string?)hello["code"]):
                var token = RemoteIdentity.Base64Url(RandomNumberGenerator.GetBytes(32));
                var name = ((string?)hello["name"])?.Trim() is { Length: > 0 } given ? given[..Math.Min(given.Length, 40)] : Lang.Tr("Móvil Android");
                var device = new PairedDevice(Guid.NewGuid().ToString("N"), name, Hash(token), DateTime.UtcNow);
                _settings.Update(s => s.RemoteDevices = [.. s.RemoteDevices, device]);
                Log.Info($"Móvil vinculado: {name}");
                await client.SendAsync(new JsonObject { ["ok"] = true, ["token"] = token, ["pc"] = Environment.MachineName });
                client.DeviceId = device.Id; // Después de responder: los avisos de estado no deben adelantarse a la respuesta.
                return true;
            case "auth" when (string?)hello["token"] is { Length: > 0 and < 100 } presented:
                var hash = Encoding.ASCII.GetBytes(Hash(presented));
                if (_settings.Current.RemoteDevices.FirstOrDefault(d => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(d.TokenHash), hash)) is { } known)
                {
                    await client.SendAsync(new JsonObject { ["ok"] = true, ["pc"] = Environment.MachineName });
                    client.DeviceId = known.Id;
                    return true;
                }
                break;
        }
        await Task.Delay(500, ct); // Frena los intentos repetidos.
        await client.SendAsync(new JsonObject { ["ok"] = false, ["error"] = "Vinculación no válida o caducada." });
        return false;
    }

    private bool TakeCode(string? presented)
    {
        lock (_gate)
        {
            if (_code is null || presented is null || _time.GetUtcNow() > _codeUntil) return false;
            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(_code), Encoding.UTF8.GetBytes(presented))) return false;
            _code = null;
            return true;
        }
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private JsonObject Handle(JsonObject m)
    {
        switch ((string?)m["op"])
        {
            case "ping": return new JsonObject { ["ok"] = true };
            case "state": break;
            case "play":
                var handheld = (bool?)m["handheld"] ?? true;
                _activity.Play(ReadGame(m["game"] as JsonObject ?? throw new FormatException("sin juego")), handheld, TimeSpan.FromMilliseconds(Math.Clamp((long?)m["elapsed"] ?? 0, 0, 7 * 86_400_000L)));
                break;
            case "pause": _activity.Pause(); break;
            case "resume": _activity.Resume((bool?)m["handheld"] ?? true); break;
            case "stop": _activity.Stop(); break;
            case "detail":
                _activity.SetDetail(PlayDetail.Clean(Enum.TryParse<ConsoleMode>((string?)m["console"], out var console) ? console : ConsoleMode.Auto, (int?)m["players"] ?? 1, (string?)m["note"]));
                break;
            case "history":
                var list = new JsonArray();
                foreach (var s in _history.Sessions(limit: 200)) list.Add(SessionJson(s));
                var sum = _history.Summary();
                var (days, top) = (new JsonArray(), new JsonArray());
                foreach (var d in _history.Days()) days.Add((long)d.TotalSeconds);
                foreach (var g in _history.TopGames(100)) top.Add(new JsonObject { ["id"] = g.GameId, ["title"] = g.Title, ["cover"] = g.CoverUrl, ["sessions"] = g.Sessions, ["seconds"] = (long)g.Total.TotalSeconds });
                return new JsonObject { ["ok"] = true, ["history"] = list, ["days"] = days, ["top"] = top, ["total"] = (long)sum.Total.TotalSeconds, ["sessions"] = sum.Sessions, ["games"] = sum.Games };
            case "forget": // Borra una sesión del historial.
                _history.Delete((long?)m["sid"] ?? throw new FormatException("sin sesión"));
                return new JsonObject { ["ok"] = true };
            case "sessions":
                var items = ReadEach(m["items"] ?? throw new FormatException("sin sesiones"), ReadSession);
                var added = _history.ImportRemote(items);
                if (added > 0) { Log.Info($"{added} sesión(es) recibidas del móvil"); Changed?.Invoke(); }
                return new JsonObject { ["ok"] = true, ["received"] = items.Count };
            case "sync": // Historial y fichas en los dos sentidos: aplica lo del móvil y devuelve lo que le falta.
                var gone = ReadEach(m["deleted"], i => (string?)i["uid"] is { Length: >= 8 and <= 64 } u ? u : throw new FormatException("borrado sin identificador"));
                var merge = _history.Merge(gone, ReadEach(m["sessions"], ReadSession), ReadEach(m["cards"], ReadCard));
                if (merge > 0) { Log.Info($"{merge} cambio(s) del historial recibidos del móvil"); Changed?.Invoke(); }
                var store = _store ??= _history.StoreId;
                var news = _history.ChangesSince((string?)m["store"] == store ? (long?)m["since"] ?? 0 : 0);
                var time = _time.GetUtcNow().ToUnixTimeMilliseconds();
                var (played, dropped, cards) = (new JsonArray(), new JsonArray(), new JsonArray());
                foreach (var s in news.Sessions) played.Add(SessionJson(s));
                foreach (var u in news.Deleted) dropped.Add(u);
                foreach (var x in news.Cards) cards.Add(new JsonObject { ["id"] = x.GameId, ["title"] = x.Title, ["platform"] = (int)x.Platform, ["cover"] = x.CoverUrl, ["status"] = (int)x.State, ["rating"] = x.Rating, ["note"] = x.Note, ["ago"] = Math.Max(0, time - x.At) });
                return new JsonObject { ["ok"] = true, ["store"] = store, ["rev"] = news.Revision, ["more"] = news.More, ["sessions"] = played, ["deleted"] = dropped, ["cards"] = cards };
            case "favorites":
                var marks = (m["items"] as JsonArray ?? throw new FormatException("sin favoritos")).Take(5000)
                    .Select(i => new FavoriteMark((string?)i?["id"] ?? throw new FormatException("favorito sin juego"), (bool?)i!["fav"] ?? true, (long?)i["ago"] ?? 0)).ToList();
                var merged = new JsonArray();
                foreach (var f in _library.SyncFavorites(marks)) merged.Add(new JsonObject { ["id"] = f.Id, ["fav"] = f.Favorite, ["ago"] = f.AgoMs });
                return new JsonObject { ["ok"] = true, ["favorites"] = merged, ["favRev"] = _library.FavoritesRevision };
            case "personal" when _personal is not null: // Perfiles, listas, ajustes por juego, filtros y temas. Con «last» = false aún faltan trozos por llegar.
                var clock = _time.GetUtcNow().ToUnixTimeMilliseconds();
                var changed = _personal.Merge(ReadEach(m["items"], i => new PersonalItem((string?)i["k"] ?? "", (string?)i["i"] ?? "", (string?)i["d"] ?? "", Math.Max(1, clock - Math.Max(0, (long?)i["ago"] ?? 0)))));
                if (changed > 0) Log.Info($"{changed} cambio(s) de personalización recibidos del móvil");
                if ((bool?)m["last"] == false) return new JsonObject { ["ok"] = true };
                var revision = _personal.Revision; // Antes de leer: si algo cambia entre medias, el móvil volverá a pedirlo.
                var mine = new JsonArray();
                foreach (var i in _personal.All()) mine.Add(new JsonObject { ["k"] = i.Kind, ["i"] = i.Id, ["d"] = i.Data, ["ago"] = Math.Max(0, clock - i.At) });
                return new JsonObject { ["ok"] = true, ["personal"] = mine, ["ownRev"] = revision };
            default: return new JsonObject { ["error"] = "Operación desconocida." };
        }
        return new JsonObject { ["ok"] = true, ["state"] = State() };
    }

    /// <summary>Lo dañado se descarta solo: si se rechazara el lote, el móvil lo repetiría siempre y no llegaría nada más.</summary>
    private static List<T> ReadEach<T>(JsonNode? list, Func<JsonObject, T> read)
    {
        var good = new List<T>();
        foreach (var i in list as JsonArray ?? [])
        {
            try { good.Add(read(i as JsonObject ?? throw new FormatException("vacío"))); }
            catch (Exception ex) when (ex is FormatException or InvalidOperationException or OverflowException) { Log.Warn("Dato del móvil descartado: " + ex.Message); }
        }
        return good;
    }

    private GameCard ReadCard(JsonObject o)
    {
        var game = ReadGame(o);
        var note = ((string?)o["note"] ?? "").Trim();
        return new(game.Id, game.Title, game.Platform, game.CoverUrl, (int?)o["status"] is { } s and >= 0 and <= 4 ? (CardState)s : throw new FormatException("ficha sin estado"),
            Math.Clamp((int?)o["rating"] ?? 0, 0, 5), note[..Math.Min(note.Length, GameCard.MaxNote)], Math.Max(1, _time.GetUtcNow().ToUnixTimeMilliseconds() - Math.Max(0, (long?)o["ago"] ?? 0)));
    }

    /// <summary>Usa la ficha del PC si el juego existe (con tus ediciones); si no, la enviada, ya validada.</summary>
    private Game ReadGame(JsonObject g)
    {
        var id = (string?)g["id"] ?? throw new FormatException("sin identificador");
        if (_library.Find(id) is { } known) return known;
        var title = ((string?)g["title"])?.Trim();
        if (id.Length > 80 || title is not { Length: > 0 and <= 200 }) throw new FormatException("juego incompleto");
        var cover = (string?)g["cover"];
        return new Game { Id = id, Title = title, Platform = (int?)g["platform"] == 1 ? GamePlatform.Switch : GamePlatform.Switch2, CoverUrl = CoverCache.ValidateUrl(cover).Ok ? cover : null, IsCustom = true };
    }

    /// <summary>La hora de uno de los dos equipos puede estar mal: una fecha futura no es motivo para perder la partida.</summary>
    private RemoteSession ReadSession(JsonObject s)
    {
        var game = ReadGame(s);
        var uid = (string?)s["uid"];
        var (start, end, seconds) = ((long?)s["start"] ?? 0, (long?)s["end"] ?? 0, (long?)s["seconds"] ?? -1);
        if (uid is not { Length: >= 8 and <= 64 } || start < 1_500_000_000 || end < start || end > 4_102_444_800 || seconds < 0 || seconds > end - start + 5) throw new FormatException("sesión incoherente");
        return new(uid, game, DateTimeOffset.FromUnixTimeSeconds(start), DateTimeOffset.FromUnixTimeSeconds(end), TimeSpan.FromSeconds(seconds));
    }

    private static JsonObject SessionJson(SessionRecord s) => new()
    {
        ["id"] = s.GameId, ["title"] = s.Title, ["platform"] = (int)s.Platform, ["cover"] = s.CoverUrl,
        ["start"] = s.Started.ToUnixTimeSeconds(), ["end"] = s.Ended.ToUnixTimeSeconds(), ["seconds"] = (long)s.Duration.TotalSeconds, ["sid"] = s.Id, ["uid"] = s.Uid
    };

    private JsonObject State()
    {
        var g = _activity.Game;
        var (first, second) = _activity.Lines;
        return new JsonObject
        {
            ["status"] = _activity.Status.ToString().ToLowerInvariant(),
            ["elapsedMs"] = (long)_activity.Elapsed.TotalMilliseconds,
            ["handheld"] = _activity.Handheld,
            ["console"] = _activity.Detail.Mode.ToString(),
            ["docked"] = _activity.Docked,
            ["players"] = _activity.Detail.Players,
            ["note"] = _activity.Detail.Note,
            ["game"] = g is null ? null : new JsonObject { ["id"] = g.Id, ["title"] = g.Title, ["platform"] = (int)g.Platform, ["cover"] = _activity.PublishedCover ?? g.CoverUrl, ["alt"] = g.AltCoverUrl },
            ["discord"] = _discord.State.ToString(),
            ["published"] = _discord.Published is not null,
            ["favRev"] = _library.FavoritesRevision,
            ["ownRev"] = _personal?.Revision ?? -1,
            ["lines"] = new JsonArray(first, second),
            ["history"] = new JsonObject { ["store"] = _store ??= _history.StoreId, ["rev"] = _history.Revision },
            ["mode"] = _capture.Mode.ToString(),
            ["signal"] = _capture.State.ToString()
        };
    }

    private readonly SemaphoreSlim _pushing = new(1, 1);

    private void QueuePush()
    {
        if (_clients.IsEmpty || Interlocked.Exchange(ref _pushPending, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(60);
            await _pushing.WaitAsync(); // De uno en uno: un móvil lento no debe hacer que otro reciba después un estado anterior.
            try
            {
                Volatile.Write(ref _pushPending, 0);
                if (_clients.IsEmpty) return; // Se cerró mientras esperaba.
                await PushAsync();
            }
            finally { _pushing.Release(); }
        });
    }

    private async Task PushAsync()
    {
        var state = State();
        // El tiempo cambia siempre; sin él, se sabe si hay algo nuevo que contar.
        var key = state.DeepClone().AsObject();
        key.Remove("elapsedMs");
        var text = key.ToJsonString();
        foreach (var c in _clients.Keys.Where(c => c.DeviceId is not null && c.LastPushed != text))
        {
            c.LastPushed = text;
            try { await c.SendAsync(new JsonObject { ["state"] = state.DeepClone() }); }
            catch (Exception) { c.Dispose(); }
        }
    }

    /// <summary>Responde solo a quien ya conoce el identificador de este PC; no se anuncia en la red.</summary>
    private async Task DiscoveryAsync(UdpClient udp, CancellationToken ct)
    {
        var expected = Encoding.ASCII.GetBytes("S2DP?" + _identity!.Id);
        var reply = Encoding.ASCII.GetBytes("S2DP!" + _identity.Id + ":" + Port);
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var r = await udp.ReceiveAsync(ct);
                if (IsLocal(r.RemoteEndPoint.Address) && r.Buffer.AsSpan().SequenceEqual(expected)) await udp.SendAsync(reply, r.RemoteEndPoint, ct);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { return; }
            catch (SocketException) { if (ct.IsCancellationRequested) return; }
        }
    }

    public async ValueTask DisposeAsync()
    {
        _activity.Changed -= QueuePush;
        _discord.Changed -= QueuePush;
        _capture.Changed -= QueuePush;
        _library.FavoritesChanged -= QueuePush;
        _history.Changed -= QueuePush;
        if (_personal is not null) _personal.Changed -= QueuePush;
        _settings.Changed -= OnSettings;
        await _change.WaitAsync();
        try { if (IsRunning) await StopAsync(); }
        finally { _change.Release(); }
        if (await _pushing.WaitAsync(2000)) _pushing.Release(); // El último aviso aún puede estar leyendo el historial.
        _identity?.Dispose();
    }

    private sealed class Client(TcpClient tcp, IPAddress from) : IDisposable
    {
        public IPAddress From => from;
        private readonly SemaphoreSlim _write = new(1);
        private readonly byte[] _buffer = new byte[8192];
        private readonly MemoryStream _line = new();
        private SslStream? _tls;
        private int _from, _to;

        public string? DeviceId { get; set; }
        public string? LastPushed { get; set; }

        public async Task OpenAsync(System.Security.Cryptography.X509Certificates.X509Certificate2 certificate, CancellationToken ct)
        {
            tcp.NoDelay = true;
            _tls = new SslStream(tcp.GetStream());
            await _tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate, EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13 }, ct);
        }

        public async Task<JsonObject?> ReadAsync(CancellationToken ct)
        {
            while (true)
            {
                var newline = Array.IndexOf(_buffer, (byte)'\n', _from, _to - _from);
                var end = newline < 0 ? _to : newline;
                _line.Write(_buffer, _from, end - _from);
                _from = newline < 0 ? _to : newline + 1;
                if (_line.Length > MaxLine) return null;
                if (newline >= 0)
                {
                    var text = Encoding.UTF8.GetString(_line.GetBuffer(), 0, (int)_line.Length);
                    _line.SetLength(0);
                    return JsonNode.Parse(text) as JsonObject;
                }
                (_from, _to) = (0, await _tls!.ReadAsync(_buffer, ct));
                if (_to == 0) return null;
            }
        }

        public async Task SendAsync(JsonObject message)
        {
            var bytes = Encoding.UTF8.GetBytes(message.ToJsonString() + "\n");
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _write.WaitAsync(limit.Token);
            try { await _tls!.WriteAsync(bytes, limit.Token); await _tls.FlushAsync(limit.Token); }
            finally { _write.Release(); }
        }

        public void Dispose() { _tls?.Dispose(); tcp.Dispose(); }
    }
}
