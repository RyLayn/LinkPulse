using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.RegularExpressions;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace Switch2Presence.Core.Viewer;

/// <summary>Un renglón leído y su altura en la imagen, de 0 (arriba) a 1.</summary>
public readonly record struct TextLine(string Text, double Top);

/// <summary>Decide qué juego se abrió a partir de lo que se lee en el menú HOME.</summary>
public sealed partial class MenuLogic
{
    private Game? _candidate;
    private int _outside;

    [GeneratedRegex(@"(?<!\d)([01]?\d|2[0-3])[:.][0-5]\d(?!\d)")] private static partial Regex Clock();

    /// <summary>El menú HOME enseña la hora arriba a la derecha; los juegos, casi nunca.</summary>
    public static bool HasClock(IEnumerable<string> corner) => corner.Any(t => Clock().IsMatch(t));

    /// <param name="menu">Se ve el menú HOME.</param>
    /// <param name="title">Juego señalado en él.</param>
    /// <returns>El juego que parece haberse abierto, una sola vez.</returns>
    public Game? Step(bool menu, Game? title)
    {
        if (menu) { (_candidate, _outside) = (title, 0); return null; }
        if (_candidate is null || ++_outside < 2) return null; // Una sola lectura sin menú puede ser una animación.
        var opened = _candidate;
        _candidate = null;
        return opened;
    }

    /// <summary>Se ha dejado de mirar: lo que se leyó antes ya no vale.</summary>
    public void Reset() => (_candidate, _outside) = (null, 0);
    /// <summary>Hay que mirar más a menudo: se está eligiendo juego.</summary>
    public bool Watching => _candidate is not null;
}

/// <summary>Busca en la biblioteca un título leído de la pantalla, que puede venir cortado o con alguna letra cambiada.</summary>
public sealed class TitleFinder
{
    private const string Edition = " nintendo switch 2 edition";
    private readonly Dictionary<string, Game> _exact = [];
    private readonly Game[] _all;

    /// <param name="preferred">Si dos fichas se llaman igual, la que ya se ha jugado o es favorita.</param>
    public TitleFinder(IReadOnlyList<Game> library, IEnumerable<string> preferred)
    {
        var liked = preferred.ToHashSet();
        int Rank(Game g) => (liked.Contains(g.Id) ? 4 : 0) + (g.IsFavorite ? 2 : 0) + (g.Platform == GamePlatform.Switch2 ? 1 : 0);
        foreach (var g in library)
            foreach (var key in g.SearchKey.EndsWith(Edition, StringComparison.Ordinal) ? new[] { g.SearchKey, g.SearchKey[..^Edition.Length].TrimEnd() } : [g.SearchKey])
                if (key.Length >= 4 && (!_exact.TryGetValue(key, out var had) || Rank(g) > Rank(had))) _exact[key] = g;
        _all = [.. library];
    }

    /// <summary>El nombre del juego señalado va encima de las portadas, que también llevan texto: gana el renglón más alto.</summary>
    public Game? Find(IEnumerable<TextLine> lines) => lines.OrderBy(l => l.Top).Select(l => Find(l.Text)).FirstOrDefault(g => g is not null);

    public Game? Find(string line)
    {
        var key = TextKey.Normalize(line);
        if (key.Length < 4) return null;
        if (_exact.TryGetValue(key, out var same)) return same;
        if (key.Length < 8) return null; // En los nombres cortos, una letra distinta suele ser otro juego.
        var text = line.TrimEnd();
        if (text.EndsWith('…') || text.EndsWith("..", StringComparison.Ordinal)) return _all.Where(g => g.SearchKey.StartsWith(key, StringComparison.Ordinal)).MinBy(g => g.SearchKey.Length);
        var allowed = Math.Max(1, key.Length / 10);
        var (best, distance, tie) = ((Game?)null, allowed + 1, false);
        foreach (var (other, game) in _exact)
        {
            // Las cifras distinguen entregas: «2» y «3» no son una errata.
            if (Math.Abs(other.Length - key.Length) > allowed || !Digits(other).SequenceEqual(Digits(key))) continue;
            var d = Distance(key, other, distance);
            if (d < distance) (best, distance, tie) = (game, d, false); else if (d == distance && d <= allowed) tie = true;
        }
        return tie ? null : best;
    }

    private static IEnumerable<char> Digits(string s) => s.Where(char.IsAsciiDigit);

    /// <summary>Distancia de edición; deja de contar al pasar de <paramref name="limit"/>.</summary>
    private static int Distance(string a, string b, int limit)
    {
        Span<int> row = stackalloc int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) row[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            var (corner, best) = (row[0], row[0] = i);
            for (var j = 1; j <= b.Length; j++)
            {
                var value = Math.Min(Math.Min(row[j], row[j - 1]) + 1, corner + (a[i - 1] == b[j - 1] ? 0 : 1));
                (corner, row[j]) = (row[j], value);
                best = Math.Min(best, value);
            }
            if (best > limit) return limit + 1;
        }
        return row[b.Length];
    }
}

/// <summary>
/// Si el usuario lo activa, lee el nombre del juego señalado en el menú HOME con el reconocimiento de texto de Windows, en este equipo, y propone publicarlo.
/// Cada pocos segundos mira solo la esquina del reloj; el resto, únicamente si está el menú. Las imágenes se descartan al leerlas y nunca se cambia de juego solo.
/// </summary>
public sealed class MenuReader : IAsyncDisposable
{
    private readonly ConsoleViewer _viewer;
    private readonly GameLibrary _library;
    private readonly SettingsStore _settings;
    private readonly Func<Game?> _playing;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _run;
    private readonly MenuLogic _logic = new();
    private OcrEngine? _engine;
    private TitleFinder? _finder;
    private bool _warned;
    private (string? Key, long At) _last;

    /// <summary>Parece que se ha abierto este juego.</summary>
    public event Action<Game>? Suggested;

    /// <summary>Windows tiene instalado el reconocimiento de texto de algún idioma del usuario.</summary>
    public static bool Available { get { try { return OcrEngine.TryCreateFromUserProfileLanguages() is not null; } catch (Exception) { return false; } } }

    public MenuReader(ConsoleViewer viewer, GameLibrary library, SettingsStore settings, Func<Game?> playing)
    {
        (_viewer, _library, _settings, _playing) = (viewer, library, settings, playing);
        library.Changed += Forget;
        _run = Task.Run(RunAsync);
    }

    private void Forget() => _finder = null;

    /// <summary>Entrar y salir del menú con el mismo juego no debe preguntar cada vez.</summary>
    private bool Repeated(Game game)
    {
        if (_last.Key == game.SearchKey && Environment.TickCount64 - _last.At < 30 * 60_000) return true;
        _last = (game.SearchKey, Environment.TickCount64);
        return false;
    }

    private async Task RunAsync()
    {
        try
        {
            while (true)
            {
                await Task.Delay(_logic.Watching ? 1000 : 3000, _stop.Token);
                if (!_settings.Current.SuggestGame || !_viewer.Receiving || !_library.Loaded) { _logic.Reset(); continue; }
                try
                {
                    var shot = await _viewer.ShotAsync(1280, 720);
                    var (menu, title) = await ReadAsync(shot);
                    if (_logic.Step(menu, title) is { } game && _playing()?.SearchKey != game.SearchKey && !Repeated(game)) Suggested?.Invoke(game);
                    _warned = false;
                }
                catch (Exception ex) when (!_stop.IsCancellationRequested)
                {
                    if (!_warned && _viewer.Receiving) Log.Warn("Lectura del menú: " + ex.Message);
                    _warned = true;
                }
            }
        }
        catch (Exception) when (_stop.IsCancellationRequested) { }
    }

    /// <summary>Lee una imagen: si es el menú HOME y qué juego está señalado.</summary>
    public async Task<(bool Menu, Game? Title)> ReadAsync(Shot shot)
    {
        _engine ??= OcrEngine.TryCreateFromUserProfileLanguages() ?? throw new InvalidOperationException("Windows no tiene reconocimiento de texto para tus idiomas.");
        var corner = await ReadAsync(shot, 0.7, 0, 0.3, 0.16);
        if (!MenuLogic.HasClock(corner.Select(l => l.Text))) return (false, null);
        var finder = _finder ??= new(_library.Query(null, LibraryFilter.All, LibrarySort.TitleAscending), _library.Query(null, LibraryFilter.Recent, LibrarySort.TitleAscending).Select(g => g.Id));
        return (true, finder.Find(await ReadAsync(shot, 0, 0.1, 1, 0.72)));
    }

    private async Task<List<TextLine>> ReadAsync(Shot shot, double x, double y, double width, double height)
    {
        int left = (int)(shot.Width * x), top = (int)(shot.Height * y), w = Math.Min(shot.Width - left, (int)(shot.Width * width)), h = Math.Min(shot.Height - top, (int)(shot.Height * height));
        var part = new byte[w * h * 4];
        for (var row = 0; row < h; row++) Buffer.BlockCopy(shot.Pixels, ((top + row) * shot.Width + left) * 4, part, row * w * 4, w * 4);
        using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(part.AsBuffer(), BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        var result = await _engine!.RecognizeAsync(bitmap);
        return [.. result.Lines.Where(l => l.Words.Count > 0).Select(l => new TextLine(l.Text, (top + l.Words[0].BoundingRect.Y) / shot.Height))];
    }

    public async ValueTask DisposeAsync()
    {
        _library.Changed -= Forget;
        await _stop.CancelAsync();
        await _run;
    }
}
