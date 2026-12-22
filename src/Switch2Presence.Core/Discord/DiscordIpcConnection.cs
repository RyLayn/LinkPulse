using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Switch2Presence.Core.Discord;

public enum IpcOpcode { Handshake = 0, Frame = 1, Close = 2, Ping = 3, Pong = 4 }

public sealed class DiscordClosedException(int code, string message) : IOException($"Discord cerró la conexión ({code}): {message}")
{
    /// <summary>4000 = Application ID no válido.</summary>
    public int Code { get; } = code;
}

/// <summary>
/// Canal RPC local del cliente de Discord (tubería \\.\pipe\discord-ipc-N).
/// Trama: opcode int32 LE + longitud int32 LE + JSON UTF-8. No usa ni solicita el token de la cuenta.
/// </summary>
public sealed class DiscordIpcConnection : IAsyncDisposable
{
    private const int MaxFrame = 1024 * 1024;
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _write = new(1);

    private DiscordIpcConnection(NamedPipeClientStream pipe) => _pipe = pipe;

    public string? UserName { get; private set; }

    /// <summary>Tuberías de Discord abiertas ahora mismo. Enumerarlas es más barato que intentar conectar a las diez.</summary>
    public static string[] FindPipes(string prefix = "discord-ipc-")
    {
        try
        {
            return [.. Directory.GetFiles(@"\\.\pipe\", prefix + "*").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];
        }
        catch (IOException) { return []; }
    }

    public static async Task<DiscordIpcConnection> ConnectAsync(string pipeName, string applicationId, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var connection = new DiscordIpcConnection(new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous));
        try
        {
            await connection._pipe.ConnectAsync(2000, timeout.Token);
            await connection.SendAsync(IpcOpcode.Handshake, new JsonObject { ["v"] = 1, ["client_id"] = applicationId }, timeout.Token);
            var ready = await connection.ReadAsync(timeout.Token);
            if ((string?)ready["evt"] != "READY") throw new IOException("Respuesta inesperada de Discord: " + ready.ToJsonString());
            var user = ready["data"]?["user"];
            connection.UserName = (string?)user?["global_name"] ?? (string?)user?["username"];
            return connection;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            await connection.DisposeAsync();
            throw new TimeoutException("Discord no respondió a tiempo.");
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public Task SetActivityAsync(JsonObject? activity, string nonce, CancellationToken ct) => SendAsync(IpcOpcode.Frame, new JsonObject
    {
        ["cmd"] = "SET_ACTIVITY",
        ["args"] = new JsonObject { ["pid"] = Environment.ProcessId, ["activity"] = activity },
        ["nonce"] = nonce
    }, ct);

    /// <summary>Lee el siguiente mensaje; responde a los PING y convierte CLOSE en excepción.</summary>
    public async Task<JsonNode> ReadAsync(CancellationToken ct)
    {
        var header = new byte[8];
        while (true)
        {
            await _pipe.ReadExactlyAsync(header, ct);
            var op = (IpcOpcode)BinaryPrimitives.ReadInt32LittleEndian(header);
            var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));
            if (length is < 0 or > MaxFrame) throw new IOException("Trama de Discord no válida.");
            var body = new byte[length];
            await _pipe.ReadExactlyAsync(body, ct);
            JsonNode json;
            try { json = JsonNode.Parse(body) ?? new JsonObject(); }
            catch (JsonException ex) { throw new IOException("JSON de Discord no válido.", ex); }
            switch (op)
            {
                case IpcOpcode.Ping: _ = PongAsync(json, ct); break; // Sin esperar: leer nunca debe depender de escribir.
                case IpcOpcode.Close: throw new DiscordClosedException((int?)json["code"] ?? 0, (string?)json["message"] ?? "");
                case IpcOpcode.Frame: return json;
            }
        }
    }

    private async Task PongAsync(JsonNode json, CancellationToken ct)
    {
        try { await SendAsync(IpcOpcode.Pong, json, ct); }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { } // La lectura detectará el corte.
    }

    private async Task SendAsync(IpcOpcode op, JsonNode json, CancellationToken ct)
    {
        var body = Encoding.UTF8.GetBytes(json.ToJsonString());
        var frame = new byte[8 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, (int)op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), body.Length);
        body.CopyTo(frame, 8);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            await _write.WaitAsync(timeout.Token);
            try { await _pipe.WriteAsync(frame, timeout.Token); }
            finally { _write.Release(); }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new IOException("Discord dejó de leer la conexión."); }
    }

    public async ValueTask DisposeAsync() => await _pipe.DisposeAsync();
}
