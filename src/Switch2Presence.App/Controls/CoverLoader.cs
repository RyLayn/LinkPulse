using System.IO;
using System.Windows.Media.Imaging;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App.Controls;

/// <param name="Alternate">Es la segunda imagen porque la principal no está guardada.</param>
internal sealed record Cover(BitmapSource Image, bool Alternate);

/// <summary>
/// Prepara las portadas ya guardadas en el disco, fuera del hilo de la interfaz. Se atiende antes la última pedida, que es la que está a la vista;
/// después, las filas a las que se va a llegar. Las recientes se quedan en memoria hasta que se cierra la ventana.
/// </summary>
internal static class CoverLoader
{
    private const long MemoryLimit = 96L * 1024 * 1024;
    private static readonly int Workers = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);

    private readonly record struct Key(string? Url, string? Alt, int Width);
    private sealed class Job(Key key, int window)
    {
        public readonly Key Key = key;
        public readonly int Window = window;
        public Func<bool>? Wanted; public bool Started;
        public readonly TaskCompletionSource<Cover?> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private static readonly Lock Gate = new();
    private static readonly Dictionary<Key, LinkedListNode<(Key Key, Cover Cover)>> Ready = [];
    private static readonly LinkedList<(Key Key, Cover Cover)> Recent = new();
    private static readonly Dictionary<Key, Job> Jobs = [];
    private static readonly Stack<Job> Visible = new();
    private static Queue<Key> _ahead = new();
    /// <summary>No guardadas o ilegibles: al preparar no se vuelven a mirar en cada movimiento.</summary>
    private static readonly HashSet<Key> Absent = [];
    private static long _absentSince;
    /// <summary>Cambia al cerrar la ventana: lo que aún se esté leyendo ya no se guarda.</summary>
    private static int _window;
    private static readonly HashSet<string> Warned = [];
    private static long _bytes;
    private static int _running;

    /// <summary>La portada si ya está preparada.</summary>
    public static Cover? Find(string? url, string? alt, int width)
    {
        lock (Gate)
        {
            if (!Ready.TryGetValue(new(url, alt, width), out var node)) return null;
            Recent.Remove(node);
            Recent.AddFirst(node);
            return node.Value.Cover;
        }
    }

    /// <summary>Ha llegado la portada principal: la alternativa ya no sirve.</summary>
    public static void Forget(string? url, string? alt, int width)
    {
        lock (Gate) if (Ready.Remove(new(url, alt, width), out var node)) { Recent.Remove(node); _bytes -= Size(node.Value.Cover); }
    }

    /// <summary>La lee del disco; null si no está guardada. No descarga nada.</summary>
    /// <param name="wanted">Si todavía hace falta cuando le llega el turno: al bajar deprisa, muchas ya han pasado.</param>
    public static Task<Cover?> LoadAsync(string? url, string? alt, int width, Func<bool> wanted)
    {
        var key = new Key(url, alt, width);
        lock (Gate)
        {
            if (Ready.TryGetValue(key, out var node)) return Task.FromResult<Cover?>(node.Value.Cover);
            if (!Jobs.TryGetValue(key, out var job)) Jobs[key] = job = new(key, _window);
            var before = job.Wanted;
            job.Wanted = before is null ? wanted : () => before() || wanted();
            if (!job.Started) Visible.Push(job); // Si ya esperaba, pasa delante; la otra anotación se ignora.
            Wake();
            return job.Result.Task;
        }
    }

    /// <summary>Lo que se verá enseguida, por orden. Sustituye a lo pedido antes, y no pasa de lo que cabe en memoria: si no, unas echarían a otras.</summary>
    /// <param name="visible">Cuántas hay a la vista.</param>
    public static void Prepare(IEnumerable<(string? Url, string? Alt)> covers, int width, int visible)
    {
        var room = (int)Math.Max(0, MemoryLimit / (4L * width * width) - visible);
        List<Key> next = [.. covers.Select(c => new Key(c.Url, c.Alt, width)).Take(room)];
        lock (Gate)
        {
            if (Environment.TickCount64 - _absentSince > 30_000) { Absent.Clear(); _absentSince = Environment.TickCount64; } // Pudieron descargarse entre tanto.
            // Las que ya están, las últimas en salir de la memoria; las más cercanas, al final.
            for (var i = next.Count - 1; i >= 0; i--) if (Ready.TryGetValue(next[i], out var node)) { Recent.Remove(node); Recent.AddFirst(node); }
            _ahead = new(next.Where(k => !Ready.ContainsKey(k) && !Jobs.ContainsKey(k) && !Absent.Contains(k)));
            if (_ahead.Count > 0) Wake();
        }
    }

    /// <summary>Con la ventana cerrada no hace falta tenerlas en memoria.</summary>
    public static void Release()
    {
        lock (Gate) { Ready.Clear(); Recent.Clear(); _ahead.Clear(); Absent.Clear(); _bytes = 0; _window++; }
    }

    private static void Wake()
    {
        for (var waiting = Visible.Count + _ahead.Count; waiting > 0 && _running < Workers; waiting--) { _running++; _ = Task.Run(Work); }
    }

    private static void Work()
    {
        while (true)
        {
            Job? job;
            lock (Gate)
            {
                job = Next();
                if (job is null) { _running--; return; }
            }
            Cover? image = null;
            try { image = Read(job.Key); }
            catch (Exception ex) { Log.Error("Preparar portada", ex); }
            lock (Gate)
            {
                Jobs.Remove(job.Key);
                if (image is null) Absent.Add(job.Key);
                else if (job.Window == _window) Keep(job.Key, image);
            }
            job.Result.SetResult(image);
        }
    }

    private static Job? Next()
    {
        while (Visible.TryPop(out var job))
        {
            if (job.Started) continue;
            job.Started = true;
            if (job.Wanted!()) return job;
            Jobs.Remove(job.Key);
            job.Result.SetResult(null);
        }
        while (_ahead.TryDequeue(out var key))
            if (!Ready.ContainsKey(key) && !Jobs.ContainsKey(key)) return Jobs[key] = new(key, _window) { Started = true };
        return null;
    }

    private static void Keep(Key key, Cover image)
    {
        if (Ready.ContainsKey(key)) return;
        Ready[key] = Recent.AddFirst((key, image));
        _bytes += Size(image);
        while (_bytes > MemoryLimit && Recent.Last is { } old && old != Recent.First)
        {
            _bytes -= Size(old.Value.Cover);
            Recent.RemoveLast();
            Ready.Remove(old.Value.Key);
        }
    }

    private static long Size(Cover c) => (long)c.Image.PixelWidth * c.Image.PixelHeight * c.Image.Format.BitsPerPixel / 8;

    private static Cover? Read(Key key)
    {
        foreach (var url in new[] { key.Url, key.Alt })
            if (App.Host.Covers.Local(url) is { } file && Decode(file, key.Width) is { } image) return new(image, url != key.Url && !string.IsNullOrEmpty(key.Url));
        return null;
    }

    /// <summary>Al tamaño que se ve. Se mide por el lado corto: el hueco es cuadrado y una portada apaisada se vería borrosa.</summary>
    private static BitmapSource? Decode(string file, int side)
    {
        try
        {
            using var data = new MemoryStream(File.ReadAllBytes(file), false);
            var size = BitmapFrame.Create(data, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            var (width, height) = (size.PixelWidth, size.PixelHeight);
            data.Position = 0;
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            if (width > height) b.DecodePixelHeight = Math.Min(side, height); else b.DecodePixelWidth = Math.Min(side, width);
            b.StreamSource = data;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch (Exception ex) when (ex is NotSupportedException or IOException or UnauthorizedAccessException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException or OverflowException)
        {
            // Un apagón puede dejar el archivo vacío o a ceros: se borra y se descarga otra vez.
            if (!App.Host.Covers.DropIfDamaged(file)) lock (Warned) if (Warned.Add(file)) Log.Warn($"Windows no puede mostrar {Path.GetFileName(file)}: {ex.Message}");
            return null;
        }
    }
}
