using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.Core.Covers;

public sealed record CoverCheck(bool Ok, string? Problem = null);

/// <summary>Descarga, valida y conserva las portadas en disco. Una misma imagen nunca se descarga dos veces a la vez.</summary>
public sealed class CoverCache(HttpClient http, string folder)
{
    public const int MaxBytes = 10 * 1024 * 1024;
    /// <summary>Longitud máxima prudente: Discord no publica un límite; el catálogo no pasa de 240 caracteres.</summary>
    public const int MaxUrlLength = 256;
    /// <summary>Tras un fallo de la red se prueba pronto; si el servidor dijo que esa imagen no existe, mucho después.</summary>
    private static TimeSpan RetryAfter(bool gone) => gone ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5);
    private const int AtOnce = 8;
    private readonly Stack<TaskCompletionSource> _waiting = new();
    private int _downloading;
    private readonly ConcurrentDictionary<string, Lazy<Task<string?>>> _running = new();
    private readonly ConcurrentDictionary<string, (DateTime When, string Problem, bool Offline, bool Again, bool Gone)> _failed = new();

    /// <summary>Devuelve la ruta local de la imagen, o null si no se puede obtener.</summary>
    public Task<string?> GetAsync(string? url)
    {
        if (url is null || ValidateUrl(url) is { Ok: false }) return Task.FromResult<string?>(null);
        var file = FileFor(url);
        if (File.Exists(file)) { Touch(file); return Task.FromResult<string?>(file); }
        if (_failed.TryGetValue(url, out var f) && DateTime.UtcNow - f.When < RetryAfter(f.Gone)) return Task.FromResult<string?>(null);
        return _running.GetOrAdd(url, u => new Lazy<Task<string?>>(() => DownloadAsync(u, file))).Value;
    }

    /// <summary>La ruta si ya está guardada; no descarga nada.</summary>
    public string? Local(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var file = FileFor(url);
        if (!File.Exists(file)) return null;
        Touch(file);
        return file;
    }

    /// <summary>Borra una portada guardada cuyo contenido no es una imagen, por ejemplo tras un apagón a media escritura.</summary>
    public bool DropIfDamaged(string file)
    {
        try
        {
            var head = new byte[12];
            int n;
            using (var f = File.OpenRead(file)) n = f.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            if (DetectFormat(head.AsSpan(0, n)) is not null) return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
        TryDelete(file);
        Log.Warn($"Portada dañada en el disco; se descargará otra vez: {Path.GetFileName(file)}");
        return true;
    }

    /// <summary>Comprueba en la red que la URL sigue sirviendo una imagen válida (Discord la leerá de ahí, no de la caché).</summary>
    public async Task<CoverCheck> CheckOnlineAsync(string url, CancellationToken ct = default)
    {
        if (ValidateUrl(url) is { Ok: false } invalid) return invalid;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var bytes = await ReadAsync(url, limit);
            await StoreAsync(FileFor(url), bytes);
            _failed.TryRemove(url, out _);
            return new CoverCheck(true);
        }
        catch (Exception ex) when (IsExpected(ex)) { return new CoverCheck(false, Describe(ex)); }
    }

    /// <summary>true/false si el servidor responde con claridad; null si no se puede saber (sin red, por ejemplo).</summary>
    public async Task<bool?> IsAvailableAsync(string url, CancellationToken ct = default)
    {
        if (ValidateUrl(url) is { Ok: false }) return false;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, url);
            using var r = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (r.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.Forbidden) return false;
            return r.IsSuccessStatusCode ? true : null;
        }
        catch (Exception ex) when (IsExpected(ex)) { return null; }
    }

    public string? LastProblem(string url) => _failed.TryGetValue(url, out var f) ? f.Problem : null;

    public static CoverCheck ValidateUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return new(false, Tr("La dirección no es una URL válida."));
        if (u.Scheme != Uri.UriSchemeHttps) return new(false, Tr("La URL debe empezar por https://"));
        if (url!.Length > MaxUrlLength) return new(false, Tf($"La URL supera los {MaxUrlLength} caracteres."));
        if (u.IsLoopback || !u.Host.Contains('.') || (IPAddress.TryParse(u.Host.Trim('[', ']'), out var ip) && IsPrivate(ip)))
            return new(false, Tr("La imagen debe estar en un servidor público; Discord no puede leer direcciones de tu red."));
        return new(true);
    }

    private static bool IsPrivate(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        var b = ip.GetAddressBytes();
        return IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal ||
               (b.Length == 4 && (b[0] is 10 or 0 or 127 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] is >= 16 and < 32) || (b[0] == 169 && b[1] == 254)));
    }

    /// <summary>Identifica el formato por su contenido, no por la extensión.</summary>
    public static string? DetectFormat(ReadOnlySpan<byte> b)
    {
        if (b.Length < 12) return null;
        if (b[..3].SequenceEqual((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "JPEG";
        if (b[..4].SequenceEqual((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47])) return "PNG";
        if (b[..4].SequenceEqual("GIF8"u8)) return "GIF";
        if (b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8)) return "WebP";
        if (b[4..8].SequenceEqual("ftyp"u8) && b[8..12].SequenceEqual("avif"u8)) return "AVIF";
        return null;
    }

    public long SizeBytes() => new DirectoryInfo(folder).EnumerateFiles().Sum(f => f.Length);

    public void Clear()
    {
        foreach (var f in Directory.EnumerateFiles(folder)) TryDelete(f);
        _failed.Clear();
    }

    /// <summary>La fecha del archivo es la de su último uso: al faltar sitio se va antes lo que nadie mira. Con un día de precisión basta.</summary>
    private static void Touch(string file)
    {
        try { if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromDays(1)) File.SetLastWriteTimeUtc(file, DateTime.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Descarga lo que falte para verlo después sin conexión, de una en una para no estorbar a lo que está a la vista.</summary>
    /// <returns>Cuántas se han descargado ahora.</returns>
    public async Task<int> KeepAsync(IEnumerable<(string? Url, string? Alt)> covers, CancellationToken ct = default)
    {
        var (added, failed) = (0, 0);
        foreach (var (url, alt) in covers)
        {
            ct.ThrowIfCancellationRequested();
            if (Saved(url) || Saved(alt)) continue;
            if (await GetAsync(url) is not null || await GetAsync(alt) is not null) (added, failed) = (added + 1, 0);
            else if (!(Offline(url) || Offline(alt))) failed = 0; // Esa portada ya no existe: las demás sí pueden estar.
            else if (++failed >= 5) break; // Sin red: ya se intentará.
        }
        return added;
    }

    /// <summary>Las que aún no están guardadas, sin repetir.</summary>
    public IReadOnlyList<(string? Url, string? Alt)> Missing(IEnumerable<(string? Url, string? Alt)> covers)
    {
        // Restos de una descarga cortada al apagar el equipo.
        foreach (var f in new DirectoryInfo(folder).EnumerateFiles("*.tmp")) if (f.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)) TryDelete(f.FullName);
        var saved = new DirectoryInfo(folder).EnumerateFiles("*.img").Where(f => f.Length >= 12).Select(f => f.Name).ToHashSet();
        bool Has(string? url) => url is not null && saved.Contains(Path.GetFileName(FileFor(url)));
        return [.. covers.Where(c => (c.Url ?? c.Alt) is not null && !Has(c.Url) && !Has(c.Alt)).DistinctBy(c => c.Url ?? c.Alt)];
    }

    /// <summary>Espacio libre que se deja siempre en el disco.</summary>
    public const long Reserve = 500L * 1024 * 1024;
    public long FreeBytes()
    {
        try { return new DriveInfo(Path.GetFullPath(folder)).AvailableFreeSpace; }
        catch (ArgumentException) { return long.MaxValue; } // En una carpeta de red no se puede saber.
    }

    /// <summary>Primera espera cuando falla la conexión; crece hasta seis veces más.</summary>
    public TimeSpan RetryPause { get; init; } = TimeSpan.FromSeconds(5);
    /// <summary>Si hay Internet según Windows. Sirve para no esperar sin fin a un servidor que ya no existe.</summary>
    public Func<bool> Online { get; init; } = () => false;
    private volatile bool _quiet;

    /// <summary>
    /// Descarga todas las de la lista. Deja huecos libres para lo que se esté viendo. Si se va la conexión, espera y sigue donde iba:
    /// solo termina antes si se cancela, no queda sitio en el disco o, con Internet, el servidor lleva varios intentos sin contestar. Lo ya guardado se queda siempre.
    /// </summary>
    /// <param name="progress">Cuántas están resueltas y si está esperando a que vuelva la conexión.</param>
    /// <returns>Cuántas se han guardado. Las demás ya no existen en el servidor.</returns>
    /// <exception cref="IOException">No queda sitio, o el servidor no contesta y faltan muchas.</exception>
    public async Task<int> KeepAllAsync(IReadOnlyList<(string? Url, string? Alt)> covers, IProgress<(int Done, bool Waiting)>? progress, CancellationToken ct = default)
    {
        var (done, added, turns, barren) = (0, 0, 0, 0);
        var full = false;
        var settled = new bool[covers.Count];
        var tries = new int[covers.Count];
        var since = new int[covers.Count]; // Cuántas se habían guardado cuando falló por primera vez.
        List<int> pending = [.. Enumerable.Range(0, covers.Count)];
        _quiet = true; // Sin red, cada intento fallido llenaría el registro.
        try
        {
            for (var pause = RetryPause; pending.Count > 0;)
            {
                var (before, failed, heard) = (added, 0, false);
                using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
                try
                {
                    await Parallel.ForEachAsync(pending, new ParallelOptions { MaxDegreeOfParallelism = AtOnce - 2, CancellationToken = stop.Token }, async (n, token) =>
                    {
                        if (Interlocked.Increment(ref turns) % 100 == 1 && FreeBytes() < Reserve) { full = true; await stop.CancelAsync(); return; }
                        var (saved, again, answered) = await TryAsync(covers[n], token);
                        if (answered) heard = true;
                        if (!saved && tries[n] == 0) since[n] = Volatile.Read(ref added);
                        if (saved) { Interlocked.Increment(ref added); Interlocked.Exchange(ref failed, 0); }
                        else if (again && !(++tries[n] >= 5 && (answered || Volatile.Read(ref added) > since[n]))) // Las demás sí llegan: el problema es de esa.
                        {
                            if (Interlocked.Increment(ref failed) >= 12) await stop.CancelAsync(); // No hay red: no tiene sentido probar con las demás.
                            return;
                        }
                        settled[n] = true;
                        progress?.Report((Interlocked.Increment(ref done), false));
                    });
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
                if (full) throw new IOException(Tr("Queda poco espacio en el disco."));
                pending = [.. pending.Where(n => !settled[n]).OrderBy(n => tries[n])]; // Antes las que aún no se han probado: unas pocas rotas no deben cerrar el paso.
                if (pending.Count == 0) break;
                if (added > before) (pause, barren) = (RetryPause, 0);
                else if (++barren >= 8 && Online())
                {
                    if (pending.Count >= 30) throw new IOException(Tr("El servidor de las portadas no contesta."));
                    break; // Unas pocas de servidores que ya no existen.
                }
                progress?.Report((done, added == before && !heard));
                await Task.Delay(pause, ct);
                pause = TimeSpan.FromTicks(Math.Min(pause.Ticks * 2, RetryPause.Ticks * 6));
            }
            ct.ThrowIfCancellationRequested();
        }
        finally { _quiet = false; }
        return added;
    }

    /// <returns>Si se guardó; si no, si puede funcionar otra vez, y si el servidor llegó a contestar.</returns>
    private async Task<(bool Saved, bool Again, bool Answered)> TryAsync((string? Url, string? Alt) cover, CancellationToken ct)
    {
        var (again, answered) = (false, false);
        foreach (var url in new[] { cover.Url, cover.Alt }.OfType<string>())
        {
            if (_failed.TryGetValue(url, out var old) && old.Again) _failed.TryRemove(url, out _); // El fallo de antes no debe impedir este intento.
            if (await GetAsync(url).WaitAsync(ct) is not null) return (true, false, true);
            if (!_failed.TryGetValue(url, out var f)) continue;
            again |= f.Again;
            answered |= !f.Offline;
        }
        return (false, again, answered);
    }

    private bool Offline(string? url) => url is not null && _failed.TryGetValue(url, out var f) && f.Offline;
    private bool Saved(string? url) => url is not null && File.Exists(FileFor(url));

    /// <summary>Elimina las portadas que llevan más tiempo sin verse hasta quedar por debajo del límite. Las de <paramref name="keep"/> no se tocan.</summary>
    public void Trim(int limitMb, IEnumerable<string?>? keep = null)
    {
        var mine = (keep ?? []).OfType<string>().Select(u => Path.GetFileName(FileFor(u))).ToHashSet();
        var files = new DirectoryInfo(folder).GetFiles().OrderBy(f => f.LastWriteTimeUtc).ToList();
        var size = files.Sum(f => f.Length);
        foreach (var f in files)
        {
            if (size <= limitMb * 1024L * 1024) break;
            if (mine.Contains(f.Name)) continue;
            size -= f.Length;
            TryDelete(f.FullName);
        }
    }

    /// <summary>Al desplazarse deprisa se acumulan peticiones: se atiende antes la última, que es la que está a la vista.</summary>
    private Task EnterAsync()
    {
        lock (_waiting)
        {
            if (_downloading < AtOnce) { _downloading++; return Task.CompletedTask; }
            var turn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiting.Push(turn);
            return turn.Task;
        }
    }

    private void Leave()
    {
        lock (_waiting) if (_waiting.TryPop(out var next)) next.SetResult(); else _downloading--;
    }

    private async Task<string?> DownloadAsync(string url, string file)
    {
        await EnterAsync().ConfigureAwait(false); // Nada de esto necesita el hilo de la interfaz.
        try
        {
            using var timeout = new CancellationTokenSource();
            await StoreAsync(file, await ReadAsync(url, timeout).ConfigureAwait(false)).ConfigureAwait(false);
            _failed.TryRemove(url, out _);
            return file;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            _failed[url] = (DateTime.UtcNow, Describe(ex), IsOffline(ex), Again: ex is not InvalidDataException && !(ex is HttpRequestException { StatusCode: { } s } && (int)s is >= 400 and < 500 and not (408 or 429)),
                Gone: ex is HttpRequestException { StatusCode: HttpStatusCode.NotFound or HttpStatusCode.Gone });
            if (!_quiet || !IsOffline(ex)) Log.Warn($"Portada no disponible ({Describe(ex)}): {url}");
            return null;
        }
        finally
        {
            Leave();
            _running.TryRemove(url, out _);
        }
    }

    /// <summary>El límite es el tiempo sin recibir nada: con una conexión lenta la imagen acaba llegando.</summary>
    private async Task<byte[]> ReadAsync(string url, CancellationTokenSource limit)
    {
        var (ct, idle) = (limit.Token, TimeSpan.FromSeconds(25));
        limit.CancelAfter(idle);
        using var r = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        r.EnsureSuccessStatusCode();
        if (r.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException(Tr("La imagen supera los 10 MB."));
        using var stream = await r.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var memory = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = await stream.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            limit.CancelAfter(idle);
            memory.Write(buffer, 0, n);
            if (memory.Length > MaxBytes) throw new InvalidDataException(Tr("La imagen supera los 10 MB."));
        }
        var bytes = memory.ToArray();
        return DetectFormat(bytes) is null ? throw new InvalidDataException(Tr("El contenido no es una imagen JPEG, PNG, WebP, GIF o AVIF.")) : bytes;
    }

    private static async Task StoreAsync(string file, byte[] bytes)
    {
        var temp = $"{file}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, bytes).ConfigureAwait(false);
            File.Move(temp, file, overwrite: true);
        }
        catch { TryDelete(temp); throw; }
    }

    private string FileFor(string url) => Path.Combine(folder, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(url)))[..40] + ".img");
    private static bool IsExpected(Exception ex) => ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException;
    /// <summary>También si se corta a media imagen.</summary>
    private static bool IsOffline(Exception ex) => ex is HttpRequestException { StatusCode: null } or HttpIOException or OperationCanceledException || ex.InnerException is System.Net.Sockets.SocketException;
    private static string Describe(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: { } s } => Tf($"el servidor respondió {(int)s}"),
        HttpRequestException => Tr("sin conexión con el servidor"),
        OperationCanceledException => Tr("tiempo de espera agotado"),
        _ => ex.Message
    };
    private static void TryDelete(string f) { try { File.Delete(f); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
