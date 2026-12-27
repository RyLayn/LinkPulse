using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Discord;

public enum AccountState { SignedOut, SignedIn, Expired }

/// <summary>Inicio de sesión en curso. El verificador (PKCE) no sale del programa hasta canjear el código.</summary>
public sealed record LoginAttempt(string ApplicationId, string State, string Verifier)
{
    /// <summary>Dirección que Discord documenta para programas de escritorio. La ventana la intercepta: nunca llega a abrirse.</summary>
    public const string RedirectUri = "http://127.0.0.1/callback";
    /// <summary>Lo mínimo para publicar presencia, sin mensajes, voz ni servidores.</summary>
    public const string Scopes = "openid sdk.social_layer_presence";

    public static LoginAttempt Create(string applicationId) => new(applicationId, Random(24), Random(48));

    public Uri Url => new("https://discord.com/oauth2/authorize?response_type=code" +
        $"&client_id={ApplicationId}&redirect_uri={Uri.EscapeDataString(RedirectUri)}&scope={Uri.EscapeDataString(Scopes)}" +
        $"&state={State}&code_challenge={Encode(SHA256.HashData(Encoding.ASCII.GetBytes(Verifier)))}&code_challenge_method=S256");

    public static bool IsRedirect(Uri uri) => uri is { Scheme: "http", Host: "127.0.0.1", AbsolutePath: "/callback" };

    /// <summary>Solo se navega por Discord, siempre cifrado.</summary>
    public static bool IsDiscord(Uri uri) => uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && uri.UserInfo.Length == 0
        && (uri.Host == "discord.com" || uri.Host.EndsWith(".discord.com", StringComparison.Ordinal));

    /// <returns>El código, o null si el usuario canceló.</returns>
    public string? ReadCode(Uri redirect)
    {
        var values = redirect.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
            .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => Uri.UnescapeDataString(g.First()[1].Replace('+', ' ')));
        if (values.GetValueOrDefault("state") != State) throw new InvalidOperationException(Tr("La respuesta no corresponde a este inicio de sesión."));
        if (values.TryGetValue("error", out var error))
            return error == "access_denied" ? null : throw new InvalidOperationException(values.GetValueOrDefault("error_description") ?? error);
        return values.GetValueOrDefault("code") is { Length: > 0 } code ? code : throw new InvalidOperationException(Tr("Discord no devolvió el permiso."));
    }

    private static string Random(int bytes) => Encode(RandomNumberGenerator.GetBytes(bytes));
    private static string Encode(byte[] data) => Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>
/// Cuenta conectada por OAuth oficial. Guarda el permiso cifrado para este usuario de Windows; nunca ve la contraseña.
/// </summary>
public sealed class DiscordAccount
{
    private const string Api = "https://discord.com/api/v10/oauth2/";
    private static readonly TimeSpan Margin = TimeSpan.FromDays(1);
    private readonly HttpClient _http;
    private readonly string _file;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _busy = new(1, 1);
    private Saved? _saved;

    private sealed record Saved(string ApplicationId, string Access, string Refresh, DateTimeOffset Expires, string? Name, string? Avatar);

    public DiscordAccount(HttpClient http, string file, TimeProvider? time = null)
    {
        (_http, _file, _time) = (http, file, time ?? TimeProvider.System);
        _saved = Load();
        State = _saved is null ? AccountState.SignedOut : _saved.Refresh.Length == 0 ? AccountState.Expired : AccountState.SignedIn;
    }

    public AccountState State { get; private set; }
    public string? Name => _saved?.Name;
    public string? Avatar => _saved?.Avatar;
    public event Action? Changed;

    /// <summary>El permiso solo vale para la aplicación de Discord con la que se pidió.</summary>
    public bool Works(string applicationId) => State == AccountState.SignedIn && _saved?.ApplicationId == applicationId;

    public async Task SignInAsync(LoginAttempt attempt, string code, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try
        {
            var token = await PostAsync("token", ct, ("grant_type", "authorization_code"), ("client_id", attempt.ApplicationId), ("code", code), ("redirect_uri", LoginAttempt.RedirectUri), ("code_verifier", attempt.Verifier));
            var scope = (string?)token["scope"] ?? "";
            if (!scope.Split(' ').Contains("sdk.social_layer_presence")) throw new InvalidOperationException(Tr("Discord no concedió el permiso para mostrar la actividad."));
            var (name, avatar) = await ReadProfileAsync((string)token["access_token"]!, ct);
            Save(Read(token, attempt.ApplicationId, name, avatar), AccountState.SignedIn);
            Log.Info("Cuenta de Discord conectada");
        }
        finally { _busy.Release(); }
        Changed?.Invoke();
    }

    /// <summary>Permiso vigente; lo renueva si le queda menos de un día.</summary>
    /// <returns>Null si hay que volver a iniciar sesión.</returns>
    public async Task<string?> GetTokenAsync(bool force, CancellationToken ct)
    {
        await _busy.WaitAsync(ct);
        try
        {
            if (State != AccountState.SignedIn || _saved is not { } s) return null;
            var left = s.Expires - _time.GetUtcNow();
            if (!force && left > Margin) return s.Access;
            try
            {
                var token = await PostAsync("token", ct, ("grant_type", "refresh_token"), ("client_id", s.ApplicationId), ("refresh_token", s.Refresh));
                Save(Read(token, s.ApplicationId, s.Name, s.Avatar), AccountState.SignedIn);
                Log.Info("Permiso de Discord renovado");
                return _saved!.Access;
            }
            catch (OAuthException ex) when (ex.Code == "invalid_grant")
            {
                Log.Warn("El permiso de Discord caducó o fue retirado");
                Save(s with { Access = "", Refresh = "" }, AccountState.Expired);
            }
            catch (Exception ex) when (!force && left > TimeSpan.Zero && ex is HttpRequestException or OAuthException or TimeoutException)
            {
                Log.Warn("El permiso de Discord se renovará más tarde: " + ex.Message);
                return s.Access;
            }
        }
        finally { _busy.Release(); }
        Changed?.Invoke();
        return null;
    }

    /// <summary>Borra el permiso de este equipo y pide a Discord que lo anule.</summary>
    /// <returns>False si Discord no confirmó la anulación.</returns>
    public async Task<bool> SignOutAsync(CancellationToken ct = default)
    {
        Saved? old = null;
        await _busy.WaitAsync(ct);
        try
        {
            old = _saved;
            _saved = null;
            State = AccountState.SignedOut;
            File.Delete(_file);
        }
        // Aunque el archivo esté ocupado, Discord anula el permiso y deja de servir.
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("No se pudo borrar la cuenta guardada", ex); }
        finally { _busy.Release(); }
        Changed?.Invoke();
        if (old is null || old.Refresh.Length == 0) return true;
        try { await PostAsync("token/revoke", ct, ("client_id", old.ApplicationId), ("token", old.Refresh), ("token_type_hint", "refresh_token")); return true; }
        catch (Exception ex) when (ex is HttpRequestException or OAuthException or TimeoutException) { Log.Warn("Discord no confirmó la retirada del permiso: " + ex.Message); return false; }
    }

    public sealed class OAuthException(string code) : Exception(code switch
    {
        "invalid_client" => Tr("Discord no acepta el inicio de sesión de LinkPulse. Falta activar «Cliente público» (Public Client) en su portal."),
        "invalid_grant" => Tr("El permiso caducó. Vuelve a intentarlo."),
        _ => Tf($"Discord respondió: {code}.")
    }) { public string Code => code; }

    private async Task<JsonObject> PostAsync(string path, CancellationToken ct, params (string Key, string Value)[] form)
    {
        using var body = new FormUrlEncodedContent(form.Select(f => KeyValuePair.Create(f.Key, f.Value)));
        return await SendAsync(new HttpRequestMessage(HttpMethod.Post, Api + path) { Content = body }, ct);
    }

    private async Task<(string?, string?)> ReadProfileAsync(string access, CancellationToken ct)
    {
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Get, Api + "userinfo");
            request.Headers.Authorization = new("Bearer", access);
            var p = await SendAsync(request, ct);
            return ((string?)p["nickname"] ?? (string?)p["preferred_username"], (string?)p["picture"]);
        }
        catch (Exception ex) when (ex is HttpRequestException or OAuthException or TimeoutException) { Log.Warn("Perfil de Discord no disponible: " + ex.Message); return (null, null); }
    }

    /// <summary>Los errores solo llevan el código de Discord: nada de lo enviado o recibido llega al registro.</summary>
    private async Task<JsonObject> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var _ = request;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            using var response = await _http.SendAsync(request, limit.Token);
            var text = await response.Content.ReadAsStringAsync(limit.Token);
            JsonObject? json = null;
            try { json = text.Length == 0 ? [] : JsonNode.Parse(text) as JsonObject; } catch (JsonException) { }
            if (response.IsSuccessStatusCode && (!request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal) || Complete(json))) return json ?? throw new HttpRequestException(Tr("Respuesta de Discord ilegible."));
            var error = json?["error"] is JsonValue v && v.TryGetValue<string>(out var c) ? c : null;
            throw response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized && error is not null ? new OAuthException(error) : new HttpRequestException(Tf($"Discord respondió con el código {(int)response.StatusCode}."));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException(Tr("Discord no responde. Comprueba tu conexión.")); }
    }

    private static bool Complete(JsonObject? t) => t?["access_token"] is JsonValue && t["refresh_token"] is JsonValue && t["expires_in"] is JsonValue ? true : throw new HttpRequestException(Tr("Respuesta de Discord ilegible."));

    private Saved Read(JsonObject token, string applicationId, string? name, string? avatar) => new(applicationId, (string)token["access_token"]!, (string)token["refresh_token"]!,
        _time.GetUtcNow().AddSeconds((double)token["expires_in"]!), name, avatar);

    private void Save(Saved s, AccountState state)
    {
        var json = new JsonObject { ["app"] = s.ApplicationId, ["access"] = s.Access, ["refresh"] = s.Refresh, ["expires"] = s.Expires.ToUnixTimeSeconds(), ["name"] = s.Name, ["avatar"] = s.Avatar };
        // Primero en memoria: Discord ya anuló el permiso anterior, así que un disco lleno no debe hacer perder el nuevo.
        (_saved, State) = (s, state);
        try { SafeFile.Write(_file, ProtectedData.Protect(Encoding.UTF8.GetBytes(json.ToJsonString()), null, DataProtectionScope.CurrentUser)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("No se pudo guardar la cuenta de Discord; valdrá hasta cerrar LinkPulse", ex); }
    }

    private Saved? Load()
    {
        if (!File.Exists(_file)) return null;
        try
        {
            var j = JsonNode.Parse(Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(_file), null, DataProtectionScope.CurrentUser)))!;
            return new((string)j["app"]!, (string)j["access"]!, (string)j["refresh"]!, DateTimeOffset.FromUnixTimeSeconds((long)j["expires"]!), (string?)j["name"], (string?)j["avatar"]);
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException or InvalidOperationException or ArgumentNullException or NullReferenceException or IOException or UnauthorizedAccessException) { Log.Error("Cuenta de Discord ilegible; habrá que volver a conectarla", ex); return null; }
    }
}
