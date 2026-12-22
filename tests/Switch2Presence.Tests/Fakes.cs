using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;

namespace Switch2Presence.Tests;

public sealed class FakeTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => _now;
    private long _ticks;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ticks;
    public void Advance(TimeSpan t) { _now += t; _ticks += t.Ticks; }
    /// <summary>Windows corrige la hora: cambia el reloj, pero no pasa el tiempo.</summary>
    public void Correct(TimeSpan t) => _now += t;
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) => new NoTimer();
    private sealed class NoTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => default;
    }
}

public sealed class TempFolder : IDisposable
{
    public string Path { get; } = Directory.CreateTempSubdirectory("s2dp-test-").FullName;
    public string File(string name) => System.IO.Path.Combine(Path, name);
    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(Path, true);
    }
}

/// <summary>Servidor que habla el protocolo IPC de Discord. No sustituye la comprobación con el Discord real.</summary>
public sealed class FakeDiscord : IAsyncDisposable
{
    private readonly NamedPipeServerStream _pipe;
    private readonly bool _honorsName;
    private readonly bool _rejectId;
    private readonly Task _run;
    public ConcurrentQueue<JsonNode?> Activities { get; } = new();

    public FakeDiscord(string prefix, bool honorsName = true, bool rejectId = false)
    {
        (_honorsName, _rejectId) = (honorsName, rejectId);
        _pipe = new NamedPipeServerStream(prefix + "0", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        _run = Task.Run(RunAsync);
    }

    private async Task RunAsync()
    {
        try
        {
            await _pipe.WaitForConnectionAsync();
            var (op, hello) = await Read();
            Assert.Equal(0, op);
            Assert.Equal(1, (int)hello["v"]!);
            if (_rejectId) { await Write(2, new JsonObject { ["code"] = 4000, ["message"] = "Invalid Client ID" }); return; }
            await Write(1, JsonNode.Parse("""{"cmd":"DISPATCH","evt":"READY","data":{"v":1,"user":{"username":"prueba"}}}""")!);
            await Write(3, new JsonObject { ["ping"] = 1 });
            while (true)
            {
                var (code, m) = await Read();
                if (code == 4) continue;
                var activity = m["args"]!["activity"]?.DeepClone();
                Activities.Enqueue(activity?.DeepClone());
                if (activity is not null)
                {
                    if (!_honorsName) activity["name"] = "Mi aplicación";
                    if ((string?)activity["assets"]?["large_image"] is { } url) activity["assets"]!["large_image"] = "mp:external/x/" + url;
                }
                await Write(1, new JsonObject { ["cmd"] = "SET_ACTIVITY", ["evt"] = null, ["nonce"] = m["nonce"]!.DeepClone(), ["data"] = activity });
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException) { }
    }

    private async Task<(int, JsonNode)> Read()
    {
        var h = new byte[8];
        await _pipe.ReadExactlyAsync(h);
        var b = new byte[BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(4))];
        await _pipe.ReadExactlyAsync(b);
        return (BinaryPrimitives.ReadInt32LittleEndian(h), JsonNode.Parse(b)!);
    }

    private async Task Write(int op, JsonNode json)
    {
        var b = Encoding.UTF8.GetBytes(json.ToJsonString());
        var f = new byte[8 + b.Length];
        BinaryPrimitives.WriteInt32LittleEndian(f, op);
        BinaryPrimitives.WriteInt32LittleEndian(f.AsSpan(4), b.Length);
        b.CopyTo(f, 8);
        await _pipe.WriteAsync(f);
    }

    public async ValueTask DisposeAsync() { await _pipe.DisposeAsync(); await _run; }
}

public static class Wait
{
    public static async Task Until(Func<bool> condition, int seconds = 10)
    {
        var end = DateTime.UtcNow.AddSeconds(seconds);
        while (!condition()) { Assert.True(DateTime.UtcNow < end, "Tiempo agotado"); await Task.Delay(20); }
    }
}
