using System.Diagnostics;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.Tests;

public class ClipTests
{
    private const int W = 640, H = 360;
    private static string TestContext = "";

    /// <summary>Doce segundos de imagen y sonido inventados, con el color cambiando a mitad: el clip debe traer los últimos, en orden y con su color.</summary>
    [Theory(Timeout = 60000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Guarda_los_ultimos_segundos_con_su_color(bool hardware)
    {
        if (hardware && !Mf.HardwareEncoder()) return; // Este equipo no tiene.
        using var t = new TempFolder();
        using var clips = new ClipRecorder((W, H), 4, hardware, segmentSeconds: 2);
        var origin = Stopwatch.GetTimestamp();
        byte[] red = ViewerTests.Frame(PixelLayout.Nv12, false, true, 200, 40, 40, W, H), blue = ViewerTests.Frame(PixelLayout.Nv12, false, true, 40, 60, 200, W, H);
        for (var i = 0; i < 12 * 30; i++)
        {
            var frame = clips.Rent();
            (i < 9 * 30 ? red : blue).CopyTo(frame, 0);
            var dropped = clips.Dropped;
            clips.Add(frame, origin + i * Stopwatch.Frequency / 30);
            Assert.True(clips.Error is null, clips.Error?.ToString());
            if (clips.Dropped > dropped) { i--; await Task.Delay(10); } // Aquí van mucho más deprisa que en la realidad.
        }
        for (var n = 0; n < 40; n++) { clips.AddSound(new float[960], 48000); await Task.Delay(1); }
        var file = t.File("clip.mp4");
        var length = await clips.SaveAsync(file);
        Assert.Null(clips.Error);
        Assert.InRange(length.TotalSeconds, 4, 6.2); // Lo pedido y como mucho un tramo más.
        Assert.False(File.Exists(file + ".part"));
        Assert.Equal((200, 40, 40), Near(await ColorAt(file, 0), (200, 40, 40)));
        Assert.Equal((40, 60, 200), Near(await ColorAt(file, int.MaxValue), (40, 60, 200)));
        // Se puede seguir guardando.
        for (var i = 0; i < 60; i++) { var f = clips.Rent(); red.CopyTo(f, 0); clips.Add(f, origin + (360 + i) * Stopwatch.Frequency / 30); await Task.Delay(5); }
        Assert.True((await clips.SaveAsync(t.File("otro.mp4"))).TotalSeconds > 4);
    }

    private static (int, int, int) Near((int R, int G, int B) got, (int R, int G, int B) want) => Math.Abs(got.R - want.R) <= 5 && Math.Abs(got.G - want.G) <= 5 && Math.Abs(got.B - want.B) <= 5 ? want : got;

    private static async Task<(int, int, int)> ColorAt(string file, int frame)
    {
        using var s = VideoStream.OpenFile(file, false);
        var end = Environment.TickCount64 + 20000;
        (ComPtr Sample, long)? last = null;
        while (Environment.TickCount64 < end)
        {
            if (s.Take() is { } next) { last?.Sample.Dispose(); last = next; if (s.Received > frame) break; }
            else if (s.Failure != 0) break;
            await Task.Delay(2);
        }
        byte[] data = [];
        using (last!.Value.Sample) unsafe { Mf.WithBytes(last.Value.Sample, (p, n) => data = new Span<byte>(p, n).ToArray()); }
        TestContext = s.Info.ToString(); return ViewerTests.Paint(data, s.Info with { FullRange = false, Bt709 = true }, new());
    }

    [Fact]
    public void El_sonido_del_clip_queda_en_su_momento()
    {
        var f = Stopwatch.Frequency;
        short[] Block(short v) => [.. Enumerable.Repeat(v, 960)]; // 10 ms.
        var pcm = ClipRecorder.Join([(f - f / 100, Block(1)), (f, Block(2)), (f + f / 2, Block(3)), (2 * f - f / 200, Block(4)), (3 * f, Block(5))], f, 2 * f);
        Assert.Equal(96000, pcm.Length);
        Assert.Equal((2, 2, 0, 3, 0, 4), (pcm[0], pcm[959], pcm[960], pcm[48000], pcm[48960], pcm[^1]));
        Assert.Empty(ClipRecorder.Join([(5 * f, Block(5))], f, 2 * f)); // Sin sonido no se inventa una pista vacía.
    }

    [Fact]
    public void Reduce_a_1080p_sin_deformar()
    {
        Assert.Equal((1920, 1080), FrameTap.Fit((3840, 2160), 1920, 1080));
        Assert.Equal((1280, 720), FrameTap.Fit((1280, 720), 1920, 1080));
        Assert.Equal((1440, 1080), FrameTap.Fit((1600, 1200), 1920, 1080));
    }
}
