using System.Runtime.InteropServices;
using System.Text;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Viewer;
using Vortice.Direct3D11;
using Vortice.DXGI;

namespace Switch2Presence.Tests;

public class ViewerTests
{
    private const string Jpeg = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAMCAgICAgMCAgIDAwMDBAYEBAQEBAgGBgUGCQgKCgkICQkKDA8MCgsOCwkJDRENDg8QEBEQCgwSExIQEw8QEBD/2wBDAQMDAwQDBAgEBAgQCwkLEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBD/wAARCAEAAYADASEAAhEBAxEB/8QAHwAAAQUBAQEBAQEAAAAAAAAAAAECAwQFBgcICQoL/8QAtRAAAgEDAwIEAwUFBAQAAAF9AQIDAAQRBRIhMUEGE1FhByJxFDKBkaEII0KxwRVS0fAkM2JyggkKFhcYGRolJicoKSo0NTY3ODk6Q0RFRkdISUpTVFVWV1hZWmNkZWZnaGlqc3R1dnd4eXqDhIWGh4iJipKTlJWWl5iZmqKjpKWmp6ipqrKztLW2t7i5usLDxMXGx8jJytLT1NXW19jZ2uHi4+Tl5ufo6erx8vP09fb3+Pn6/8QAHwEAAwEBAQEBAQEBAQAAAAAAAAECAwQFBgcICQoL/8QAtREAAgECBAQDBAcFBAQAAQJ3AAECAxEEBSExBhJBUQdhcRMiMoEIFEKRobHBCSMzUvAVYnLRChYkNOEl8RcYGRomJygpKjU2Nzg5OkNERUZHSElKU1RVVldYWVpjZGVmZ2hpanN0dXZ3eHl6goOEhYaHiImKkpOUlZaXmJmaoqOkpaanqKmqsrO0tba3uLm6wsPExcbHyMnK0tPU1dbX2Nna4uPk5ebn6Onq8vP09fb3+Pn6/9oADAMBAAIRAxEAPwDxqivyQ/0LCigAooAKKACigAooAKKACigD22ivkj/DQKKACigAooAKKACigAooAKKAPmKiv9ZT+gwooAKKACigAooAKKACigAooA7Civ8AMc/1ICigAooAKKACigAooAKKACigD22ivkj/AA0CigAooAKKACigAooAKKACigD5ior/AFlP6DCigAooAKKACigAooAKKACigDsKK/zHP9SAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/wBSAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/1ICigAooAKKACigAooAKKACigD22ivkj/DQKKACigAooAKKACigAooAKKAPmKiv9ZT+gwooAKKACigAooAKKACigAooA7Civ8AMc/1ICigAooAKKACigAooAKKACigD22ivkj/AA0CigAooAKKACigAooAKKACigD5ior/AFlP6DCigAooAKKACigAooAKKACigDsKK/zHP9SAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/wBSAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/1ICigAooAKKACigAooAKKACigD22ivkj/DQKKACigAooAKKACigAooAKKAPmKiv9ZT+gwooAKKACigAooAKKACigAooA7Civ8AMc/1ICigAooAKKACigAooAKKACigD22ivkj/AA0CigAooAKKACigAooAKKACigD5ior/AFlP6DCigAooAKKACigAooAKKACigDsKK/zHP9SAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/wBSAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/1ICigAooAKKACigAooAKKACigD22ivkj/DQKKACigAooAKKACigAooAKKAPmKiv9ZT+gwooAKKACigAooAKKACigAooA7Civ8AMc/1ICigAooAKKACigAooAKKACigD22ivkj/AA0CigAooAKKACigAooAKKACigD5ior/AFlP6DCigAooAKKACigAooAKKACigDsKK/zHP9SAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAOwor/Mc/wBSAooAKKACigAooAKKACigAooA9tor5I/w0CigAooAKKACigAooAKKACigD5ior/WU/oMKKACigAooAKKACigAooAKKAP3Aor+Ij70KKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA/Riiv6NPwIKKACigAooAKKACigAooAKKAP5tKKACigAooAKKACigAooAKKACigD9M6K/nI/fQooAKKACigAooAKKACigAooA//2QA=";

    private static VideoFormat F(string name, int w, int h, double fps, int i = 0) => new(name, w, h, fps, i);

    [Fact]
    public void Elige_lo_maximo_que_da_la_consola_en_el_dock()
    {
        VideoFormat[] all = [F("MJPEG", 3840, 2160, 30), F("YUY2", 1920, 1080, 5), F("MJPEG", 1920, 1080, 60), F("YUY2", 1280, 720, 60), F("NV12", 1920, 1080, 30), F("H264", 1920, 1080, 60), F("MJPEG", 1920, 1080, 120)];
        Assert.Equal(all[6], ViewerFormats.Choose(all, null));
        Assert.Equal(all[3], ViewerFormats.Choose(all, ViewerFormats.Key(all[3])));
        Assert.Equal(all[6], ViewerFormats.Choose(all, "una que ya no existe"));
        VideoFormat full = F("MJPEG", 2560, 1440, 120), detail = F("MJPEG", 3840, 2160, 60), hdr = F("P010", 3840, 2160, 60), beyond = F("MJPEG", 1920, 1080, 240);
        VideoFormat[] top = [.. all, hdr, beyond, detail, full];
        Assert.Equal(full, ViewerFormats.Choose(top, null)); // Más fluidez.
        Assert.Equal(detail, ViewerFormats.Choose(top, ViewerFormats.Detail)); // Más detalle.
        Assert.Equal(hdr, ViewerFormats.Choose(top, ViewerFormats.Key(hdr))); // El HDR, solo si se pide.
        Assert.Equal(all[6], ViewerFormats.Choose(top, null, ViewerFormats.Load(full) * 0.99)); // Un equipo que no puede baja un escalón.
        Assert.Equal(all[2], ViewerFormats.Choose(top, null, 1920.0 * 1080 * 61));
        Assert.Equal("NV12", ViewerFormats.Choose([.. all, F("NV12", 1920, 1080, 120)], null)!.Name); // Sin comprimir, a igualdad.
        string Best(params string[] names) => ViewerFormats.Choose([.. names.Select(n => F(n, 1920, 1080, 60))], null)!.Name;
        Assert.Equal(("YUY2", "UYVY", "I420"), (Best("RGB32", "I420", "YUY2"), Best("MJPEG", "YV12", "UYVY"), Best("MJPEG", "RGB32", "I420")));
        Assert.Null(ViewerFormats.Choose([F("H264", 1920, 1080, 60)], null));
        Assert.DoesNotContain(ViewerFormats.List(all), f => f.Name == "H264" || f.Fps < 20);
    }

    /// <summary>Un color en RGB, convertido a mano a cada formato, debe salir igual por la pantalla.</summary>
    [Theory]
    [InlineData(PixelLayout.Nv12, false, true)]
    [InlineData(PixelLayout.Nv12, true, false)]
    [InlineData(PixelLayout.Yuy2, false, true)]
    [InlineData(PixelLayout.Yuy2, false, false)]
    [InlineData(PixelLayout.Bgra, true, true)]
    [InlineData(PixelLayout.Uyvy, false, true)]
    [InlineData(PixelLayout.I420, false, true)]
    [InlineData(PixelLayout.Yv12, true, false)]
    public void Los_colores_no_cambian_sin_filtros(PixelLayout layout, bool full, bool bt709)
    {
        foreach (var (r, g, b) in new[] { (255, 0, 0), (0, 255, 0), (0, 0, 255), (255, 255, 255), (0, 0, 0), (200, 120, 40) })
        {
            var (pr, pg, pb) = Paint(Frame(layout, full, bt709, r, g, b), new(layout, 64, 32, 64, 32, full, bt709, false), new());
            Assert.True(Math.Abs(pr - r) <= 3 && Math.Abs(pg - g) <= 3 && Math.Abs(pb - b) <= 3, $"{layout}: ({r},{g},{b}) -> ({pr},{pg},{pb})");
        }
    }

    [Fact]
    public void La_lista_muestra_los_modos_de_Switch_2_y_lo_demas_de_la_capturadora()
    {
        VideoFormat[] all = [F("MJPEG", 3840, 2160, 60), F("NV12", 3840, 2160, 60), F("P010", 3840, 2160, 60), F("MJPEG", 1920, 1080, 119.88), F("MJPEG", 1280, 720, 59.94), F("YUY2", 1920, 1080, 30)];
        var menu = ViewerFormats.Menu(ViewerFormats.List(all));
        Assert.Equal(["4K a 60 Hz", "1440p a 120 Hz", "1440p a 60 Hz", "1080p a 120 Hz", "1080p a 60 Hz", "720p a 60 Hz"], menu.Take(6).Select(m => m.Name));
        Assert.Equal([all[1], null, null, all[3], null, all[4]], menu.Take(6).Select(m => m.Format)); // Sin comprimir, a igualdad.
        Assert.Equal([("4K a 60 Hz, 10 bits (HDR)", true), ("4K a 60 Hz, comprimida", false), ("1080p a 30 Hz, YUY2", false)], menu.Skip(6).Select(m => (m.Name, m.Main)));
        Assert.Equal(all[0], ViewerFormats.Compressed(all[1], all));
        Assert.Null(ViewerFormats.Compressed(all[5], all));
        Assert.Equal(all[1], ViewerFormats.Choose(all, ViewerFormats.Detail));
        Assert.Equal(all[1], ViewerFormats.Direct(all[0], all));
        Assert.Null(ViewerFormats.Direct(all[3], all));
        Assert.True(ViewerFormats.Same(all[0], 3840, 2160, 60) && ViewerFormats.Same(all[3], 1920, 1088, 120) && ViewerFormats.Same(all[0], 3840, 2160, 0));
        Assert.False(ViewerFormats.Same(all[0], 1920, 1080, 120) || ViewerFormats.Same(all[0], 3840, 2160, 30)); // Lo que pasó con una UGREEN 25173.
        // Lo que da de verdad una UGREEN 25173: de 1440p a 60 salta a 144, y también anuncia 1080p a 240.
        VideoFormat[] ugreen = [F("NV12", 3840, 2160, 60), F("MJPEG", 3840, 2160, 60), F("NV12", 2560, 1440, 144), F("MJPEG", 2560, 1440, 144), F("NV12", 2560, 1440, 60), F("NV12", 1920, 1080, 240), F("NV12", 1920, 1080, 120), F("MJPEG", 1920, 1080, 120), F("NV12", 1920, 1080, 60), F("P010", 1920, 1080, 60), F("NV12", 1280, 720, 60)];
        var real = ViewerFormats.Menu(ViewerFormats.List(ugreen));
        Assert.Equal([("4K a 60 Hz", ugreen[0]), ("1440p a 120 Hz (modo de 144)", ugreen[3]), ("1440p a 60 Hz", ugreen[4]), ("1080p a 120 Hz", ugreen[6]), ("1080p a 60 Hz", ugreen[8]), ("720p a 60 Hz", ugreen[10]), ("1080p a 60 Hz, 10 bits (HDR)", ugreen[9])], real.Where(m => m.Main).Select(m => (m.Name, m.Format!)));
        Assert.Equal((ugreen[6], ugreen[0]), (ViewerFormats.Choose(ugreen, null), ViewerFormats.Choose(ugreen, ViewerFormats.Detail)));
        VideoFormat[] full = [F("MJPEG", 1920, 1080, 120), F("NV12", 1920, 1080, 120), F("YUY2", 1920, 1080, 120), F("YUY2", 2560, 1440, 60), F("NV12", 2560, 1440, 60)];
        Assert.Equal((full[1], full[4]), (ViewerFormats.Choose(full, null), ViewerFormats.Choose(full, ViewerFormats.Detail))); // Estos sí caben en NV12, y en YUY2 no.
        Assert.Equal(all.Length, menu.Count(m => m.Format is not null)); // No se pierde ninguno.
    }

    /// <summary>Convierte cd/m² a HDR10 (PQ, BT.2020, 10 bits) con las fórmulas de la norma y comprueba lo que se ve.</summary>
    [Fact]
    public void El_HDR_se_adapta_a_una_pantalla_normal()
    {
        (int R, int G, int B) Show(double r, double g, double b)
        {
            // BT.709 lineal a BT.2020, y de ahí a PQ.
            double[] l = [0.6274 * r + 0.3293 * g + 0.0433 * b, 0.0691 * r + 0.9195 * g + 0.0114 * b, 0.0164 * r + 0.0880 * g + 0.8956 * b];
            var e = l.Select(v => { var p = Math.Pow(v / 10000, 0.1593017578125); return Math.Pow((0.8359375 + 18.8515625 * p) / (1 + 18.6875 * p), 78.84375); }).ToArray();
            double y = 0.2627 * e[0] + 0.678 * e[1] + 0.0593 * e[2], u = (e[2] - y) / 1.8814, v = (e[0] - y) / 1.4746;
            ushort Ten(double d) => (ushort)((int)Math.Round(d) << 6);
            var data = new ushort[64 * 32 * 3 / 2];
            Array.Fill(data, Ten(64 + 876 * y), 0, 64 * 32);
            for (var i = 64 * 32; i < data.Length; i += 2) (data[i], data[i + 1]) = (Ten(512 + 896 * u), Ten(512 + 896 * v));
            return Paint(MemoryMarshal.AsBytes<ushort>(data).ToArray(), new(PixelLayout.P010, 64, 32, 64, 32, false, true, false, Hdr: true), new());
        }
        int Sdr(double x) => (int)Math.Round(255 * Math.Pow(x, 1 / 2.2));
        Assert.InRange(Show(0, 0, 0).R, 0, 1);
        foreach (var x in new[] { 0.05, 0.2, 0.5, 0.75 }) { var (r, g, b) = Show(203 * x, 203 * x, 203 * x); Assert.True(Math.Abs(r - Sdr(x)) <= 3 && Math.Abs(g - r) <= 2 && Math.Abs(b - r) <= 2, $"{x}: ({r},{g},{b})"); }
        var red = Show(203 * 0.5, 203 * 0.05, 203 * 0.05);
        Assert.True(Math.Abs(red.R - Sdr(0.5)) <= 4 && Math.Abs(red.G - Sdr(0.05)) <= 6 && Math.Abs(red.B - Sdr(0.05)) <= 6, red.ToString());
        var (white, sun) = (Show(203, 203, 203).R, Show(1000, 1000, 1000).R);
        Assert.True(white > 235 && sun > white && sun <= 255, $"{white} {sun}"); // El brillo extra se distingue del blanco.
    }

    [Fact]
    public void La_UGREEN_25173_siempre_manda_niveles_limitados()
    {
        Assert.True(ViewerFormats.LimitedOnly(@"\\?\usb#vid_3188&pid_1000&mi_00#7&1&0&0000#{65e8773d-8f56-11d0-a3b9-00a0c9223196}\global"));
        Assert.False(ViewerFormats.LimitedOnly(@"\\?\usb#vid_3188&pid_1001&mi_00#7&1&0&0000#{65e8773d-8f56-11d0-a3b9-00a0c9223196}\global"));
    }

    /// <summary>Una UGREEN 25173 manda por el modo de 10 bits la imagen normal: tratarla como HDR10 quema los colores.</summary>
    [Theory]
    [InlineData(45, 90, 146)]
    [InlineData(235, 228, 121)]
    [InlineData(216, 202, 193)]
    [InlineData(186, 126, 81)]
    [InlineData(255, 255, 255)]
    [InlineData(0, 0, 0)]
    public void Los_10_bits_sin_HDR_conservan_el_color(int r, int g, int b)
    {
        double y = (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255, u = (b / 255.0 - y) / 1.8556, v = (r / 255.0 - y) / 1.5748;
        ushort Ten(double d) => (ushort)((int)Math.Round(d) << 6);
        var data = new ushort[64 * 32 * 3 / 2];
        Array.Fill(data, Ten(64 + 876 * y), 0, 64 * 32);
        for (var i = 64 * 32; i < data.Length; i += 2) (data[i], data[i + 1]) = (Ten(512 + 896 * u), Ten(512 + 896 * v));
        var (R, G, B) = Paint(MemoryMarshal.AsBytes<ushort>(data).ToArray(), new(PixelLayout.P010, 64, 32, 64, 32, false, true, false), new());
        Assert.True(Math.Abs(R - r) <= 1 && Math.Abs(G - g) <= 1 && Math.Abs(B - b) <= 1, $"({R},{G},{B})");
    }

    [Fact]
    public void Descomprimir_sin_grafica_no_limita_el_video_sin_comprimir()
    {
        VideoFormat[] both = [new("MJPEG", 1920, 1080, 120, 0), new("NV12", 1920, 1080, 120, 1), new("NV12", 1920, 1080, 60, 2)];
        Assert.Equal(both[1], ViewerFormats.Choose(both, "", packed: ViewerFormats.SoftwareLimit));
        VideoFormat[] packed = [new("MJPEG", 1920, 1080, 120, 0), new("MJPEG", 1920, 1080, 60, 1)];
        Assert.Equal(packed[1], ViewerFormats.Choose(packed, "", packed: ViewerFormats.SoftwareLimit));
    }

    [Fact]
    public void El_margen_del_sonido_sube_si_hace_falta_y_vuelve_a_bajar()
    {
        var m = new OutputMargin(10);
        Assert.Equal(1, m.Periods);
        Assert.False(m.Step(30, 0.5)); // Al abrir es normal.
        Assert.False(m.Step(30, 10));
        Assert.False(m.Step(30, 100)); // Uno suelto de vez en cuando no cuenta.
        Assert.True(m.Step(30, 110));
        Assert.Equal(2, m.Periods);
        Assert.False(m.Step(10, 340));
        Assert.True(m.Step(10, 351));
        Assert.Equal(1, m.Periods);
        Assert.False(m.Step(30, 352));
        Assert.True(m.Step(30, 353));
        Assert.False(m.Step(10, 800)); // La segunda vez espera más.
        Assert.True(m.Step(10, 834));
        Assert.Equal(2, new OutputMargin(3).Periods);
    }

    /// <summary>Dos relojes distintos y avisos que llegan tarde al azar, con los bloques reales de una capturadora USB y de unos auriculares.</summary>
    [Theory]
    [InlineData(3, 10, 0.9999)]
    [InlineData(3, 10, 1.0001)]
    [InlineData(10, 10, 0.9999)]
    [InlineData(10, 10, 1.0001)]
    [InlineData(3, 3, 1.0002)]
    public void El_sonido_aguanta_con_el_margen_minimo(int inMs, int outMs, double clock)
    {
        const int rate = 48000;
        var buffer = new AudioBuffer(rate, rate, inMs + outMs + 3);
        var random = new Random(7);
        var (packet, play) = (new float[inMs * 48 * 2], new float[outMs * 48 * 2]);
        double nextIn = inMs, nextOut = outMs * 1.3, lastIn = 0, worst = 0, sum = 0;
        var (wrote, read, n) = (0, 0, 0);
        double inAt = nextIn, outAt = nextOut;
        while (nextOut < 600_000) // Diez minutos.
        {
            if (inAt <= outAt) { buffer.Write(packet); lastIn = inAt; wrote++; nextIn = (wrote + 1) * inMs * clock; inAt = Math.Max(lastIn, nextIn + random.NextDouble() * 1.5); }
            else
            {
                buffer.Read(play, 1, Math.Min(outAt - lastIn, inMs));
                read++;
                if (outAt > 5000) { sum += buffer.AverageMs; n++; worst = Math.Max(worst, buffer.AverageMs); }
                nextOut = outMs * (1.3 + read);
                outAt = Math.Max(outAt, nextOut + random.NextDouble() * 1.5);
            }
        }
        Assert.True(buffer.Underruns == 0 && buffer.Trims == 0, $"{buffer.Underruns} cortes, {buffer.Trims} saltos");
        Assert.InRange(sum / n, inMs + outMs + 2, inMs + outMs + 5);
        Assert.True(worst < inMs + outMs + 8, $"{worst}");
    }

    [Fact]
    public void La_barra_no_se_queda_en_pantalla_completa()
    {
        var w = new PointerWatch();
        w.Enter(500, 5, 0);
        Assert.True(w.Bar);
        w.Step(500, 5, true, false, 1900);
        Assert.True(w.Bar);
        w.Step(501, 5, true, false, 2000); // Quieto encima de la barra: también se va.
        Assert.False(w.Bar || w.Pointer);
        w.Step(500, 5, true, false, 2100); // Al cerrarse no se vuelve a abrir sola.
        Assert.False(w.Bar);
        w.Step(500, 400, false, false, 3000); // En mitad del juego solo se ve el puntero.
        Assert.True(!w.Bar && w.Pointer);
        w.Step(500, 10, true, false, 3100);
        Assert.True(w.Bar);
        w.Step(500, 10, true, true, 9000); // Arrastrando el volumen.
        w.Step(500, 10, true, false, 9100);
        Assert.True(w.Bar);
        w.Step(500, 10, true, false, 11000);
        Assert.False(w.Bar || w.Pointer);
    }

    [Fact]
    public void Windows_no_ralentiza_LinkPulse_mientras_se_ve_la_consola()
    {
        static (uint Control, uint State) Now()
        {
            var t = new uint[] { 1, 0, 0 };
            Assert.True(GetProcessInformation(System.Diagnostics.Process.GetCurrentProcess().Handle, 4, t, 12));
            return (t[1], t[2]);
        }
        PowerUse.KeepFast(true);
        try { Assert.Equal((1u, 0u), Now()); }
        finally { PowerUse.KeepFast(false); }
        Assert.Equal(0u, Now().Control);
        Assert.DoesNotContain("desconocido", PowerUse.Describe());
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetProcessInformation(nint process, int type, [System.Runtime.InteropServices.In, System.Runtime.InteropServices.Out] uint[] value, uint size);

    [Fact]
    public void Solo_baja_la_calidad_si_el_equipo_no_da_abasto()
    {
        bool Any(Func<int, (long, long, double)> f) { var g = new LoadGuard(); return Enumerable.Range(1, 20).Any(i => { var (s, d, ms) = f(i); return g.Step(s, d, ms); }); }
        Assert.False(Any(i => (i, i * 120, 2)));
        Assert.False(Any(i => (0, i * 60, 2))); // La consola manda la mitad: no es culpa del equipo.
        Assert.False(Any(i => (i * 120, 0, 0))); // Página oculta.
        Assert.False(Any(i => (i % 4 == 0 ? i * 60 : (i - i % 4) * 60, i * 60, 2))); // Un tropiezo suelto.
        Assert.True(Any(i => (i * 60, i * 60, 2)));
        Assert.True(Any(i => (0, i * 60, 90)));
    }

    [Fact]
    public void Cada_filtro_hace_lo_que_dice()
    {
        var info = new FrameInfo(PixelLayout.Bgra, 64, 32, 64, 32, true, true, false);
        (int R, int G, int B) With(Picture p) => Paint(Frame(PixelLayout.Bgra, true, true, 180, 100, 60), info, p);
        var gray = With(new(Saturation: -100));
        Assert.True(Math.Abs(gray.R - gray.G) <= 1 && Math.Abs(gray.G - gray.B) <= 1);
        var vivid = With(new(Saturation: 40));
        Assert.True(vivid.R - vivid.B > 120 + 20);
        Assert.True(With(new(Brightness: 30)).G > 100 + 25);
        Assert.True(With(new(Contrast: 50)) is { R: > 190, B: < 45 });
        Assert.True(With(new(Gamma: 40)).G > 110);
        Assert.True(With(new(Hue: 67)) is var h && h.G > h.R); // Un tercio de vuelta: el rojo pasa a verde.
        Assert.Equal((180, 100, 60), With(new(Sharpness: 100))); // En un color liso no hay bordes que marcar.
    }

    /// <summary>1088 filas en el decodificador, 1080 visibles: la imagen no debe enseñar las sobrantes.</summary>
    [Fact]
    public void Recorta_las_filas_sobrantes_y_no_deforma()
    {
        var data = new byte[64 * 48 * 4];
        for (var i = 0; i < 64 * 48; i++) { data[i * 4 + (i / 64 < 32 ? 1 : 2)] = 255; data[i * 4 + 3] = 255; } // Verde visible y rojo sobrante.
        var pixels = Render(data, new(PixelLayout.Bgra, 64, 48, 64, 32, true, true, false), new(), 64, 64);
        Assert.Equal((0, 0, 0), At(pixels, 64, 32, 5));  // Franja negra: 2:1 dentro de un cuadrado.
        Assert.Equal((0, 255, 0), At(pixels, 64, 32, 17));
        Assert.Equal((0, 255, 0), At(pixels, 64, 32, 46));
        Assert.Equal((0, 0, 0), At(pixels, 64, 32, 58));
    }

    [Theory]
    [InlineData(48000, 48000, 1.0003)]
    [InlineData(48000, 48000, 0.9997)]
    [InlineData(48000, 44100, 1.0002)]
    public void El_sonido_no_acumula_retraso_ni_se_corta_con_relojes_distintos(int inRate, int outRate, double drift)
    {
        var buffer = new AudioBuffer(inRate, outRate, 23);
        var input = new float[inRate / 100 * 2];
        var output = new float[outRate / 100 * 2];
        double phase = 0, max = 0, owed = 0, jump = 0;
        float last = 0;
        for (var i = 0; i < 12000; i++) // Dos minutos en bloques de 10 ms.
        {
            for (owed += drift; owed >= 1; owed--)
            {
                for (var n = 0; n < input.Length; n += 2, phase += 440.0 / inRate) input[n] = input[n + 1] = (float)Math.Sin(phase * 2 * Math.PI) * 0.5f;
                buffer.Write(input);
            }
            buffer.Read(output, 1);
            if (i < 100) { last = output[^2]; continue; }
            for (var n = 0; n < output.Length; n += 2) { jump = Math.Max(jump, Math.Abs(output[n] - last)); last = output[n]; }
            max = Math.Max(max, buffer.FillMs);
        }
        Assert.True(buffer.Underruns <= 1, $"{buffer.Underruns} cortes");
        Assert.Equal(0, buffer.Trims);
        Assert.True(max < 45, $"{max} ms guardados");
        Assert.True(jump < 0.5 * 2 * Math.PI * 440 / outRate * 1.1, $"chasquido de {jump}");
    }

    [Fact]
    public void Un_paron_del_equipo_no_deja_el_sonido_retrasado()
    {
        var buffer = new AudioBuffer(48000, 48000, 23);
        var output = new float[960];
        for (var i = 0; i < 100; i++) { buffer.Write(new float[960]); buffer.Read(output, 1); }
        for (var i = 0; i < 40; i++) buffer.Write(new float[960]); // 400 ms de golpe.
        Assert.True(buffer.FillMs < 100, $"{buffer.FillMs} ms");
        Assert.True(buffer.Trims > 0);
    }

    [Fact]
    public void Solo_usa_el_sonido_del_mismo_aparato()
    {
        var card = Guid.NewGuid();
        AudioDevice mic = new("1", "Micrófono", Guid.NewGuid(), false), hdmi = new("2", "Digital Audio Interface", card, false);
        Assert.Equal(hdmi, AudioDevices.ForCard(card, [mic, hdmi]));
        Assert.Null(AudioDevices.ForCard(card, [mic]));
        var inside = new Guid("00000000-0000-0000-ffff-ffffffffffff"); // Cámara y micrófono del propio portátil.
        Assert.Null(AudioDevices.ForCard(inside, [mic with { Container = inside }]));
        Assert.Null(AudioDevices.ForCard(Guid.Empty, [mic with { Container = Guid.Empty }]));
    }

    /// <summary>Comprueba el recorrido entero con el lector de Windows: hay capturadoras que solo ofrecen uno de estos formatos.</summary>
    [Theory]
    [InlineData("UYVY", PixelLayout.Uyvy)]
    [InlineData("I420", PixelLayout.I420)]
    [InlineData("YV12", PixelLayout.Yv12)]
    public void Muestra_otros_formatos_sin_comprimir(string code, PixelLayout layout)
    {
        using var t = new TempFolder();
        var file = t.File("v.avi");
        TestVideo.Write(file, code, 320, 240, 30, 5, _ => Frame(layout, false, false, 200, 120, 40, 320, 240));
        Assert.True(ViewerFormats.Usable(F(code, 1920, 1080, 60)));
        using var s = VideoStream.OpenFile(file);
        var end = Environment.TickCount64 + 10000;
        while (s.Failure == 0 && Environment.TickCount64 < end) Thread.Sleep(20);
        (int, int, int) color = default;
        using (var sample = s.Take()!.Value.Sample) { unsafe { Mf.WithBytes(sample, (p, n) => color = Paint(new Span<byte>(p, n).ToArray(), s.Info, new())); } }
        Assert.True(Math.Abs(color.Item1 - 200) <= 4 && Math.Abs(color.Item2 - 120) <= 4 && Math.Abs(color.Item3 - 40) <= 4, $"{s.Info}: {color}");
    }

    [Fact]
    public void Recibe_video_y_conserva_solo_el_ultimo_fotograma()
    {
        using var t = new TempFolder();
        var file = t.File("v.avi");
        TestVideo.Write(file, "YUY2", 320, 240, 30, 20, _ => Frame(PixelLayout.Yuy2, false, false, 200, 120, 40, 320, 240));
        using var s = VideoStream.OpenFile(file);
        Assert.Equal((320, 240), (s.Info.CropWidth, s.Info.CropHeight));
        var end = Environment.TickCount64 + 10000;
        while (s.Failure == 0 && Environment.TickCount64 < end) Thread.Sleep(20);
        Assert.Equal(20, s.Received);
        Assert.Equal(19, s.Skipped); // Nadie los recogía: no se hace cola.
        var taken = s.Take()!.Value;
        (int, int, int) color = default;
        using (taken.Sample) { unsafe { Mf.WithBytes(taken.Sample, (p, n) => color = Paint(new Span<byte>(p, n).ToArray(), s.Info, new())); } }
        Assert.True(Math.Abs(color.Item1 - 200) <= 4 && Math.Abs(color.Item2 - 120) <= 4 && Math.Abs(color.Item3 - 40) <= 4, color.ToString());
        Assert.Null(s.Take());
    }

    [Fact]
    public async Task Mientras_se_ve_la_consola_la_vigilancia_no_abre_la_capturadora()
    {
        using var t = new TempFolder();
        var settings = new SettingsStore(t.File("c.json"));
        settings.Update(s => s.SignalLostDelaySeconds = 5);
        var time = new FakeTime();
        var (probes, frames) = (0, true);
        var device = CaptureEnumerator.Classify(@"\\?\usb#vid_1234&pid_0001&mi_00#1", "UGREEN 25173", null, null, @"USB\VID_1234&PID_0001&MI_00\1", true);
        await using var m = new CaptureMonitor(settings, () => [device], (_, _) => { probes++; return Task.FromResult(new ProbeResult(ProbeOutcome.Frames, F("MJPEG", 640, 480, 30), 60, 100, 200, 150, 7)); }, time);
        List<SignalTransition> seen = [];
        m.Transition += seen.Add;
        await m.StepAsync(default);
        Assert.Equal((1, SignalState.Unverified), (probes, m.State));
        using (await m.HoldAsync(() => frames))
        {
            await m.StepAsync(default);
            Assert.Equal((1, SignalState.Viewing, OperatingMode.WithCard), (probes, m.State, m.Mode));
            await Assert.ThrowsAsync<InvalidOperationException>(() => m.MeasureAsync());
            frames = false; // Consola apagada: deja de llegar imagen.
            await m.StepAsync(default);
            time.Advance(TimeSpan.FromSeconds(6));
            await m.StepAsync(default);
            Assert.Equal([SignalTransition.Lost], seen);
            frames = true;
            await m.StepAsync(default);
            Assert.Equal([SignalTransition.Lost, SignalTransition.Restored], seen);
        }
        await m.StepAsync(default);
        Assert.Equal((2, SignalState.Unverified), (probes, m.State));
    }

    [Fact]
    public async Task Mientras_se_abre_la_consola_el_estado_no_parpadea()
    {
        using var t = new TempFolder();
        var time = new FakeTime();
        var frames = false;
        var device = CaptureEnumerator.Classify(@"\\?\usb#vid_1234&pid_0001&mi_00#1", "UGREEN 25173", null, null, @"USB\VID_1234&PID_0001&MI_00\1", true);
        await using var m = new CaptureMonitor(new SettingsStore(t.File("c.json")), () => [device], (_, _) => Task.FromResult(new ProbeResult(ProbeOutcome.Frames, F("MJPEG", 640, 480, 30), 60, 100, 200, 150, 7)), time);
        await m.StepAsync(default);
        using var hold = await m.HoldAsync(() => frames);
        await m.StepAsync(default);
        Assert.Equal(SignalState.Unverified, m.State); // Aún se está abriendo.
        frames = true;
        await m.StepAsync(default);
        Assert.Equal(SignalState.Viewing, m.State);
        frames = false;
        await m.StepAsync(default);
        Assert.Equal(SignalState.NoSignal, m.State);
    }

    [Fact]
    public async Task Si_nunca_llega_imagen_se_acaba_sabiendo()
    {
        using var t = new TempFolder();
        var time = new FakeTime();
        var device = CaptureEnumerator.Classify(@"\\?\usb#vid_1234&pid_0001&mi_00#1", "UGREEN 25173", null, null, @"USB\VID_1234&PID_0001&MI_00\1", true);
        await using var m = new CaptureMonitor(new SettingsStore(t.File("c.json")), () => [device], (_, _) => Task.FromResult(new ProbeResult(ProbeOutcome.Frames, F("MJPEG", 640, 480, 30), 60, 100, 200, 150, 7)), time);
        await m.StepAsync(default);
        using var hold = await m.HoldAsync(() => false);
        time.Advance(TimeSpan.FromSeconds(9));
        await m.StepAsync(default);
        Assert.Equal(SignalState.NoSignal, m.State);
        // Puede ser la resolución elegida: sin calibrar y sin haber visto imagen, no se da la consola por apagada.
        var seen = new List<SignalTransition>();
        m.Transition += seen.Add;
        for (var i = 0; i < 5; i++) { time.Advance(TimeSpan.FromSeconds(60)); await m.StepAsync(default); }
        Assert.Empty(seen);
    }

    [Fact]
    public async Task La_vigilancia_no_se_duerme_mientras_se_abre_la_consola()
    {
        using var t = new TempFolder();
        IReadOnlyList<CaptureDevice> connected = [];
        await using var m = new CaptureMonitor(new SettingsStore(t.File("c.json")), () => connected, (_, _) => Task.FromResult(new ProbeResult(ProbeOutcome.NoFrames)));
        m.Start();
        await Wait.Until(() => m.State == SignalState.NoDevice);
        connected = [CaptureEnumerator.Classify(@"\\?\usb#vid_1234&pid_0001&mi_00#1", "UGREEN 25173", null, null, @"USB\VID_1234&PID_0001&MI_00\1", true)];
        var frames = false;
        using var hold = await m.HoldAsync(() => frames); // El visor la abre antes de que Windows avise a la vigilancia.
        await Task.Delay(300);
        frames = true;
        await Wait.Until(() => m.State == SignalState.Viewing);
    }

    [Fact]
    public void La_resolucion_guardada_no_depende_del_formato_regional()
    {
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
            Assert.EndsWith("@ 59.94 Hz", ViewerFormats.Key(F("NV12", 1920, 1080, 59.94)));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    [Fact]
    public void Los_ajustes_de_imagen_se_guardan_y_se_corrigen()
    {
        using var t = new TempFolder();
        var file = t.File("c.json");
        new SettingsStore(file).Update(s => { s.ViewerPicture = new(500, -300, 25, Sharpness: -5); s.ViewerVolume = 40; });
        var s = new SettingsStore(file).Current;
        Assert.Equal(new Picture(100, -100, 25), s.ViewerPicture);
        Assert.Equal(40, s.ViewerVolume);
    }


    /// <summary>El vídeo comprimido es el habitual en capturadoras USB: los colores deben salir bien con los dos decodificadores.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void El_video_comprimido_conserva_los_colores(bool hardware)
    {
        using var t = new TempFolder();
        TestVideo.Write(t.File("v.avi"), "MJPG", 384, 256, 30, 10, _ => Convert.FromBase64String(Jpeg));
        using var s = VideoStream.OpenFile(t.File("v.avi"), hardware);
        var end = Environment.TickCount64 + 10000;
        while (s.Received < 5 && s.Failure == 0 && Environment.TickCount64 < end) Thread.Sleep(20);
        var taken = s.Take()!.Value;
        byte[] data = [];
        using (taken.Sample) unsafe { Mf.WithBytes(taken.Sample, (p, n) => data = new Span<byte>(p, n).ToArray()); }
        // El archivo no pasa por la regla de las capturadoras: se indica aquí lo que ella usa con MJPEG.
        var pixels = Render(data, s.Info with { FullRange = true, Bt709 = false }, new(), 384, 256);
        (int, int, int)[] expected = [(230, 30, 30), (30, 200, 40), (40, 60, 220), (240, 240, 240), (20, 20, 20), (200, 120, 40)];
        for (var i = 0; i < 6; i++)
        {
            var (r, g, b) = At(pixels, 384, i % 3 * 128 + 64, i / 3 * 128 + 64);
            var (x, y, z) = expected[i];
            Assert.True(Math.Abs(r - x) <= 6 && Math.Abs(g - y) <= 6 && Math.Abs(b - z) <= 6, $"{expected[i]} -> ({r},{g},{b}), {s.Info}");
        }
    }

    [Fact]
    public void Descomprimir_con_varios_hilos_se_puede_cerrar_en_cualquier_momento()
    {
        using var t = new TempFolder();
        TestVideo.Write(t.File("v.avi"), "MJPG", 384, 256, 60, 120, _ => Convert.FromBase64String(Jpeg));
        for (var i = 0; i < 25; i++)
        {
            using var s = VideoStream.OpenFile(t.File("v.avi"), false);
            Assert.InRange(s.Workers, 2, 6);
            Thread.Sleep(i * 7);
            s.Take()?.Sample.Dispose();
        }
    }

    [Fact]
    public void Una_imagen_danada_no_corta_el_video()
    {
        using var t = new TempFolder();
        var good = Convert.FromBase64String(Jpeg);
        var bad = Enumerable.Range(0, good.Length).Select(i => (byte)(i * 31)).ToArray();
        TestVideo.Write(t.File("v.avi"), "MJPG", 384, 256, 30, 20, i => i % 2 == 0 ? bad : good);
        using var s = VideoStream.OpenFile(t.File("v.avi"), false);
        var end = Environment.TickCount64 + 10000;
        while (s.Failure == 0 && Environment.TickCount64 < end) Thread.Sleep(20);
        Assert.True(s.Received >= 8, $"{s.Received}");
    }

    [Fact]
    public void Al_agrandar_la_imagen_los_detalles_se_conservan()
    {
        // Una onda suave de 8 puntos: entre punto y punto, el filtro normal se queda corto un 7 %.
        double Wave(double x) => 128 + 100 * Math.Cos((x - 0.5) * Math.PI / 4);
        var data = new byte[64 * 32 * 4];
        for (var i = 0; i < 64 * 32; i++) data[i * 4] = data[i * 4 + 1] = data[i * 4 + 2] = (byte)Math.Round(Wave(i % 64 + 0.5));
        var pixels = Render(data, new(PixelLayout.Bgra, 64, 32, 64, 32, true, true, false), new(), 256, 128);
        double worst = 0;
        for (var x = 16; x < 240; x++) worst = Math.Max(worst, Math.Abs(At(pixels, 256, x, 64).Item1 - Wave((x + 0.5) / 4)));
        Assert.True(worst < 4, $"error de {worst:0.0}");
        // Un color liso no cambia, ni siquiera en las esquinas.
        var flat = Render(Frame(PixelLayout.Nv12, false, true, 200, 120, 40), new(PixelLayout.Nv12, 64, 32, 64, 32, false, true, false), new(), 256, 128);
        foreach (var (x, y) in new[] { (0, 0), (255, 0), (0, 127), (255, 127), (128, 64) }) Assert.InRange(At(flat, 256, x, y).Item1, 197, 203);
    }

    [Fact]
    public void El_sonido_se_puede_retrasar_a_proposito()
    {
        var buffer = new AudioBuffer(48000, 48000, 23);
        var (input, output) = (new float[960], new float[960]);
        void Run(int blocks) { for (var i = 0; i < blocks; i++) { buffer.Write(input); buffer.Read(output, 1); } }
        Run(100);
        foreach (var ms in new[] { 300, 100, 0 })
        {
            buffer.DelayMs = ms;
            Run(200);
            Assert.InRange(buffer.FillMs, ms + 5, ms + 40);
        }
        Assert.Equal((0, 0), (buffer.Underruns, buffer.Trims));
    }

    [Theory]
    [InlineData(PixelLayout.I420)]
    [InlineData(PixelLayout.Yv12)]
    [InlineData(PixelLayout.Uyvy)]
    public void Cada_punto_conserva_su_color(PixelLayout layout)
    {
        // 72 de ancho: 36 puntos de color por fila, así que parte va por el camino rápido y parte por el normal.
        const int w = 72, h = 32;
        byte[] left = Frame(layout, false, true, 200, 40, 40, w, h), right = Frame(layout, false, true, 40, 60, 200, w, h);
        var data = (byte[])left.Clone();
        void Mix(int at, int row, int rows) { for (var y = 0; y < rows; y++) Array.Copy(right, at + y * row + row / 2, data, at + y * row + row / 2, row / 2); }
        if (layout == PixelLayout.Uyvy) Mix(0, w * 2, h); else { Mix(0, w, h); Mix(w * h, w / 2, h / 2); Mix(w * h * 5 / 4, w / 2, h / 2); }
        var pixels = Render(data, new(layout, w, h, w, h, false, true, false), new(), w, h);
        foreach (var x in new[] { 1, 15, 32, 39, 60, 70 })
        {
            var ((r, g, b), (er, eg, eb)) = (At(pixels, w, x, 20), x < w / 2 ? (200, 40, 40) : (40, 60, 200));
            Assert.True(Math.Abs(r - er) <= 4 && Math.Abs(g - eg) <= 4 && Math.Abs(b - eb) <= 4, $"{x}: ({r},{g},{b})");
        }
    }

    [Fact]
    public void El_sonido_vuelve_con_suavidad_tras_un_corte_o_al_cambiar_el_retraso()
    {
        var buffer = new AudioBuffer(48000, 48000, 23);
        var (input, output) = (new float[960], new float[960]);
        Array.Fill(input, 0.5f);
        float First()
        {
            for (var i = 0; i < 100; i++)
            {
                buffer.Write(input); buffer.Read(output, 1);
                if (output.Any(v => v != 0)) return Math.Abs(output.First(v => v != 0));
            }
            return 1;
        }
        for (var i = 0; i < 50; i++) { buffer.Write(input); buffer.Read(output, 1); }
        buffer.DelayMs = 100;
        Assert.True(First() < 0.01);
        for (var i = 0; i < 50; i++) { buffer.Write(input); buffer.Read(output, 1); }
        Assert.Equal(0.5f, output[^1], 2);
        for (var i = 0; i < 30; i++) buffer.Read(output, 1);
        Assert.True(First() < 0.01);
    }

    [Fact]
    public void Recompone_el_estereo_de_las_capturadoras_que_dicen_ser_mono()
    {
        Assert.True(AudioDevices.PairsStereo("534d", "2109"));
        Assert.False(AudioDevices.PairsStereo("2B89", "2109"));
        Assert.False(AudioDevices.PairsStereo(null, null));
        var pairs = new StereoPairs();
        List<(float, float)> got = [];
        var next = -1; // Una muestra suelta y luego izquierda (par), derecha (impar)…, en trozos de tamaño irregular.
        foreach (var size in new[] { 5, 8, 3, 480 })
        {
            var mix = new float[size * 2];
            for (var i = 0; i < size; i++, next++) mix[i * 2] = mix[i * 2 + 1] = next;
            var n = pairs.Join(mix, size);
            for (var i = 0; i < n; i++) got.Add((mix[i * 2], mix[i * 2 + 1]));
        }
        Assert.Equal(247, got.Count);
        for (var i = 0; i < got.Count; i++) Assert.Equal((i * 2f, i * 2f + 1), got[i]);
    }

    [Fact]
    public void Reconoce_por_el_nombre_el_sonido_de_una_capturadora_interna()
    {
        AudioDevice A(string id, string name) => new(id, name, Guid.Empty, false);
        AudioDevice mic = A("1", "Micrófono (Realtek Audio)"), card = A("2", "HDMI (Live Gamer 4K Audio)");
        Assert.Equal(card, AudioDevices.ByName("Live Gamer 4K Video", [mic, card]));
        Assert.Null(AudioDevices.ByName("Live Gamer 4K", [mic]));
        Assert.Null(AudioDevices.ByName("Live Gamer 4K", [card, card with { Id = "3" }]));
        Assert.Null(AudioDevices.ByName("USB Video", [A("4", "Micrófono (USB Audio)")])); // Demasiado genérico.
        Assert.Null(AudioDevices.ByName("Integrated Webcam", [A("5", "Micrófono (Integrated Webcam)")]));
    }

    [Fact]
    public void Una_imagen_reducida_se_promedia_en_vez_de_saltarse_lineas()
    {
        var data = new byte[256 * 128 * 4];
        for (var i = 0; i < 256 * 128; i++) { var v = (byte)(i % 256 % 4 == 0 ? 255 : 0); (data[i * 4], data[i * 4 + 1], data[i * 4 + 2]) = (v, v, v); } // Líneas finas.
        var pixels = Render(data, new(PixelLayout.Bgra, 256, 128, 256, 128, true, true, false), new(), 64, 32);
        for (var x = 4; x < 60; x++) Assert.InRange(At(pixels, 64, x, 16).Item1, 30, 130);
    }

    [Fact]
    public void Cambiar_el_volumen_no_da_chasquidos()
    {
        var buffer = new AudioBuffer(48000, 48000, 23);
        var (input, output) = (new float[960], new float[960]);
        Array.Fill(input, 0.5f);
        for (var i = 0; i < 50; i++) { buffer.Write(input); buffer.Read(output, 1); }
        float last = output[^2], jump = 0;
        for (var i = 0; i < 5; i++)
        {
            buffer.Write(input);
            buffer.Read(output, 0);
            for (var n = 0; n < 960; n += 2) { jump = Math.Max(jump, Math.Abs(output[n] - last)); last = output[n]; }
        }
        Assert.Equal(0, last, 3);
        Assert.True(jump < 0.01, $"salto de {jump}");
    }

    [Fact]
    public void Tras_un_corte_el_sonido_vuelve_al_retraso_minimo()
    {
        var buffer = new AudioBuffer(48000, 48000, 23);
        var (input, output) = (new float[960], new float[960]);
        void Run(int blocks) { for (var i = 0; i < blocks; i++) { buffer.Write(input); buffer.Read(output, 1); } }
        Run(100);
        for (var i = 0; i < 5; i++) buffer.Read(output, 1); // 50 ms sin recibir nada.
        Assert.Equal(1, buffer.Underruns);
        Assert.True(buffer.TargetMs > 26);
        Run(12000);
        Assert.Equal(23, buffer.TargetMs, 1);
        Assert.Equal(1, buffer.Underruns);
    }

    // El visor completo, con un vídeo en lugar de la capturadora

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint CreateWindowExW(int e, string type, string? name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint data);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint window);

    /// <summary>Ventana oculta en un hilo propio, como en la aplicación. Una creada en un hilo prestado desaparece cuando .NET lo retira.</summary>
    private sealed class HiddenWindow : IDisposable
    {
        private readonly TaskCompletionSource<nint> _made = new();
        private readonly ManualResetEventSlim _done = new();
        private readonly Thread _thread;
        public nint Handle => _made.Task.Result;
        public HiddenWindow()
        {
            _thread = new Thread(() =>
            {
                var window = CreateWindowExW(0, "static", null, 0, 0, 0, 320, 240, 0, 0, 0, 0);
                _made.SetResult(window);
                _done.Wait();
                DestroyWindow(window);
            }) { IsBackground = true };
            _thread.SetApartmentState(ApartmentState.STA); // Al esperar, .NET atiende los mensajes de la ventana.
            _thread.Start();
        }
        public void Dispose() { _done.Set(); _thread.Join(); }
    }

    private static async Task WithViewer(TempFolder t, Func<int, string?, bool, VideoStream> open, Func<ConsoleViewer, SettingsStore, Task> test)
    {
        var settings = new SettingsStore(t.File("c.json"));
        var device = CaptureEnumerator.Classify(@"\\?\usb#vid_1234&pid_0001&mi_00#1", "UGREEN 25173", null, null, @"USB\VID_1234&PID_0001&MI_00\1", true);
        await using var monitor = new CaptureMonitor(settings, () => [device], (_, _) => Task.FromResult(new ProbeResult(ProbeOutcome.NoFrames)));
        using var window = new HiddenWindow();
        var opened = 0;
        await using var viewer = new ConsoleViewer(settings, monitor) { Enumerate = () => [device], OpenVideo = (_, format, hardware, _) => open(++opened, format, hardware) };
        await viewer.OpenAsync(window.Handle);
        await test(viewer, settings);
    }

    private static string Movie(TempFolder t) { var f = t.File("v.avi"); if (!File.Exists(f)) TestVideo.Write(f, "MJPG", 384, 256, 30, 600, _ => Convert.FromBase64String(Jpeg)); return f; }
    private static Task Until(Func<bool> done) => Wait.Until(done);

    [Fact]
    public async Task Cambiar_la_resolucion_no_deja_la_imagen_parada()
    {
        using var t = new TempFolder();
        List<string?> formats = [];
        await WithViewer(t, (_, f, _) => { formats.Add(f); return VideoStream.OpenFile(Movie(t)); }, async (v, settings) =>
        {
            Assert.Equal(ViewerState.Open, v.State);
            await Until(() => v.Receiving);
            settings.Update(s => s.ViewerFormat = "otro");
            await v.RestartAsync();
            Assert.Equal(ViewerState.Open, v.State);
            await Until(() => v.Receiving);
            Assert.Equal(["", "otro"], formats);
            await v.CloseAsync();
            Assert.Equal(ViewerState.Closed, v.State);
        });
    }

    [Fact]
    public async Task Si_la_grafica_no_puede_descomprimir_usa_el_procesador()
    {
        using var t = new TempFolder();
        List<bool> hardware = [];
        await WithViewer(t, (_, _, h) => { hardware.Add(h); return h ? throw new COMException("sin decodificador", unchecked((int)0xC00D5212)) : VideoStream.OpenFile(Movie(t), false); }, async (v, _) =>
        {
            Assert.Equal(ViewerState.Open, v.State);
            await Until(() => v.Receiving);
            Assert.Equal([true, false], hardware);
        });
    }

    [Fact]
    public async Task Un_fallo_pasajero_al_abrir_se_reintenta_solo_y_uno_de_permiso_no()
    {
        using var t = new TempFolder();
        var tries = 0;
        await WithViewer(t, (n, _, _) => { tries = n; return n <= 2 ? throw new COMException("todavía no", unchecked((int)0x80004005)) : VideoStream.OpenFile(Movie(t)); }, async (v, _) =>
        {
            Assert.Equal(ViewerState.Failed, v.State);
            for (var i = 0; i < 900 && !v.Receiving; i++) await Task.Delay(20);
            Assert.True(v.Receiving, $"{tries} intentos");
        });
        var denied = 0;
        await WithViewer(t, (n, _, _) => { denied = n; throw new UnauthorizedAccessException(); }, async (v, _) =>
        {
            var first = denied;
            await Task.Delay(4500);
            Assert.Equal((ViewerState.Failed, first), (v.State, denied));
        });
    }

    [Fact]
    public async Task Encender_la_consola_despues_de_abrir_no_deja_fuera_a_la_grafica()
    {
        using var t = new TempFolder();
        List<bool> hardware = [];
        await WithViewer(t, (n, _, h) => { hardware.Add(h); var s = VideoStream.OpenFile(Movie(t), h); return n == 1 ? s.Silence(F("MJPEG", 384, 256, 30)) : s; }, async (v, _) =>
        {
            for (var i = 0; i < 900 && !(hardware.Count == 3 && v.Receiving); i++) await Task.Delay(20);
            Assert.Equal([true, false, true], hardware);
        });
    }

    [Fact]
    public async Task De_la_camara_se_puede_pasar_a_la_capturadora()
    {
        using var t = new TempFolder();
        CaptureDevice camera = new("cam", "Integrated Camera", null, null, null, null, null, -80, []), card = new("cap", "USB3 Video", null, null, null, null, null, 70, []);
        Assert.True(camera.IsCamera && !card.IsCamera);
        var settings = new SettingsStore(t.File("c.json"));
        settings.Update(s => s.CaptureDevicePath = camera.Path); // Elegida por error.
        await using var monitor = new CaptureMonitor(settings, () => [camera, card], (_, _) => Task.FromResult(new ProbeResult(ProbeOutcome.NoFrames)));
        List<(string, bool)> opened = [];
        IReadOnlyList<CaptureDevice> connected = [camera, card];
        // Con la cámara falla la gráfica; la capturadora debe volver a usarla.
        await using var viewer = new ConsoleViewer(settings, monitor)
        {
            Enumerate = () => connected,
            OpenVideo = (path, _, hardware, _) => { opened.Add((path, hardware)); return path == "cam" && hardware ? throw new COMException("sin decodificador", unchecked((int)0xC00D5212)) : VideoStream.OpenFile(Movie(t), hardware); }
        };
        using var window = new HiddenWindow();
        await viewer.OpenAsync(window.Handle);
        Assert.Equal(camera, viewer.Device);
        monitor.SelectAutomatically();
        await viewer.RestartAsync();
        Assert.Equal((card, ViewerState.Open), (viewer.Device, viewer.State));
        Assert.Equal([("cam", true), ("cam", false), ("cap", true)], opened);
        // Sin la capturadora, se queda esperándola: nunca abre la cámara sola.
        connected = [camera];
        await viewer.RestartAsync();
        Assert.Equal(ViewerState.Failed, viewer.State);
        Assert.Equal(3, opened.Count);
        await viewer.CloseAsync();
    }

    [Fact]
    public async Task Si_se_desenchufa_mientras_se_ve_vuelve_sola()
    {
        using var t = new TempFolder();
        VideoStream? stream = null;
        var times = 0;
        await WithViewer(t, (n, _, _) => { times = n; return stream = VideoStream.OpenFile(Movie(t), false); }, async (v, _) =>
        {
            await Until(() => v.Receiving);
            stream!.Fail(unchecked((int)0xC00D3EA2)); // MF_E_VIDEO_RECORDING_DEVICE_INVALIDATED
            await Until(() => v.State == ViewerState.Failed);
            await Until(() => v.State == ViewerState.Open && v.Receiving);
            Assert.Equal(2, times);
        });
    }

    [Fact]
    public async Task Al_cerrar_OBS_la_consola_se_abre_sola()
    {
        using var t = new TempFolder();
        await WithViewer(t, (n, _, _) => n < 2 ? throw new COMException("ocupada", unchecked((int)0xC00D3704)) : VideoStream.OpenFile(Movie(t)), async (v, _) =>
        {
            Assert.Equal(ViewerState.Failed, v.State);
            Assert.Contains("OBS", v.Problem);
            await Until(() => v.State == ViewerState.Open);
            Assert.Null(v.Problem);
        });
    }

    // Dibujo fuera de pantalla

    internal static (int, int, int) Paint(byte[] data, FrameInfo info, Picture picture) => At(Render(data, info, picture, info.CropWidth, info.CropHeight), info.CropWidth, info.CropWidth / 2, info.CropHeight / 2);
    private static (int, int, int) At(byte[] bgra, int width, int x, int y) => (bgra[(y * width + x) * 4 + 2], bgra[(y * width + x) * 4 + 1], bgra[(y * width + x) * 4]);

    private static unsafe byte[] Render(byte[] data, FrameInfo info, Picture picture, int width, int height)
    {
        var (device, context) = VideoWindow.CreateDevice(software: true);
        using (device) using (context) using (var painter = new FramePainter(device, context))
        using (var target = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.RenderTarget)))
        using (var view = device.CreateRenderTargetView(target))
        using (var copy = device.CreateTexture2D(new Texture2DDescription(Format.B8G8R8A8_UNorm, (uint)width, (uint)height, 1, 1, BindFlags.None, ResourceUsage.Staging, CpuAccessFlags.Read)))
        {
            fixed (byte* p = data) painter.Upload(info, p, data.Length);
            painter.Draw(view, width, height, picture, ColorRange.Auto);
            context.CopyResource(copy, target);
            var map = context.Map(copy, 0, MapMode.Read);
            var result = new byte[width * height * 4];
            for (var y = 0; y < height; y++) Marshal.Copy(map.DataPointer + y * (nint)map.RowPitch, result, y * width * 4, width * 4);
            context.Unmap(copy, 0);
            return result;
        }
    }

    internal static byte[] Frame(PixelLayout layout, bool full, bool bt709, int r, int g, int b, int w = 64, int h = 32)
    {
        var (kr, kb) = bt709 ? (0.2126, 0.0722) : (0.299, 0.114);
        double yy = (kr * r + (1 - kr - kb) * g + kb * b) / 255, u = (b / 255.0 - yy) / (2 * (1 - kb)), v = (r / 255.0 - yy) / (2 * (1 - kr));
        var (Y, U, V) = full ? (yy * 255, u * 255 + 128, v * 255 + 128) : (16 + yy * 219, u * 224 + 128, v * 224 + 128);
        byte B(double d) => (byte)Math.Clamp(Math.Round(d), 0, 255);
        switch (layout)
        {
            case PixelLayout.Nv12:
                var n = new byte[w * h * 3 / 2];
                Array.Fill(n, B(Y), 0, w * h);
                for (var i = w * h; i < n.Length; i += 2) (n[i], n[i + 1]) = (B(U), B(V));
                return n;
            case PixelLayout.Yuy2:
                var q = new byte[w * h * 2];
                for (var i = 0; i < q.Length; i += 4) (q[i], q[i + 1], q[i + 2], q[i + 3]) = (B(Y), B(U), B(Y), B(V));
                return q;
            case PixelLayout.Uyvy:
                var o = new byte[w * h * 2];
                for (var i = 0; i < o.Length; i += 4) (o[i], o[i + 1], o[i + 2], o[i + 3]) = (B(U), B(Y), B(V), B(Y));
                return o;
            case PixelLayout.I420 or PixelLayout.Yv12:
                var m = new byte[w * h * 3 / 2];
                Array.Fill(m, B(Y), 0, w * h);
                Array.Fill(m, B(layout == PixelLayout.I420 ? U : V), w * h, w * h / 4);
                Array.Fill(m, B(layout == PixelLayout.I420 ? V : U), w * h * 5 / 4, w * h / 4);
                return m;
            default:
                var x = new byte[w * h * 4];
                for (var i = 0; i < x.Length; i += 4) (x[i], x[i + 1], x[i + 2], x[i + 3]) = ((byte)b, (byte)g, (byte)r, 255);
                return x;
        }
    }
}

/// <summary>Escribe un AVI mínimo sin comprimir, para no depender de una capturadora ni de archivos ajenos.</summary>
internal static class TestVideo
{
    public static void Write(string file, string code, int width, int height, int fps, int frames, Func<int, byte[]> frame)
    {
        using var w = new BinaryWriter(File.Create(file), Encoding.ASCII);
        var data = Enumerable.Range(0, frames).Select(frame).ToList();
        void Tag(string s) => w.Write(Encoding.ASCII.GetBytes(s));
        void Chunk(string tag, Action body, string? type = null)
        {
            Tag(tag);
            var at = w.BaseStream.Position;
            w.Write(0);
            if (type is not null) Tag(type);
            body();
            var end = w.BaseStream.Position;
            w.BaseStream.Position = at;
            w.Write((int)(end - at - 4));
            w.BaseStream.Position = end;
            if (end % 2 != 0) w.Write((byte)0);
        }
        var size = data.Max(d => d.Length);
        Chunk("RIFF", () =>
        {
            Chunk("LIST", () =>
            {
                Chunk("avih", () => { foreach (var v in new[] { 1000000 / fps, size * fps, 0, 0x10, frames, 0, 1, size, width, height, 0, 0, 0, 0 }) w.Write(v); });
                Chunk("LIST", () =>
                {
                    Chunk("strh", () => { Tag("vids"); Tag(code); foreach (var v in new[] { 0, 0, 0, 1, fps, 0, frames, size, -1, 0 }) w.Write(v); w.Write((short)0); w.Write((short)0); w.Write((short)width); w.Write((short)height); });
                    Chunk("strf", () => { w.Write(40); w.Write(width); w.Write(height); w.Write((short)1); w.Write((short)(code switch { "YUY2" or "UYVY" => 16, "I420" or "YV12" => 12, _ => 24 })); Tag(code); w.Write(code == "MJPG" ? width * height * 3 : size); for (var i = 0; i < 4; i++) w.Write(0); });
                }, "strl");
            }, "hdrl");
            List<(int, int)> index = [];
            Chunk("LIST", () => { var from = w.BaseStream.Position - 4; foreach (var d in data) { index.Add(((int)(w.BaseStream.Position - from), d.Length)); Chunk("00dc", () => w.Write(d)); } }, "movi");
            Chunk("idx1", () => { foreach (var (at, length) in index) { Tag("00dc"); w.Write(0x10); w.Write(at); w.Write(length); } });
        }, "AVI ");
    }
}
