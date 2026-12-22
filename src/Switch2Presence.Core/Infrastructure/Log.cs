using System.Globalization;

namespace Switch2Presence.Core.Infrastructure;

/// <summary>Registro en texto con rotación por tamaño (dos archivos de 1 MB como máximo).</summary>
public static class Log
{
    private const long MaxBytes = 1024 * 1024;
    private static readonly Lock Gate = new();
    private static string? _file;

    public static void Initialize(string folder) => _file = Path.Combine(folder, "aplicacion.log");
    public static void Info(string message) => Write("INFO ", message);
    public static void Warn(string message) => Write("AVISO", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex is null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        if (_file is null) return;
        lock (Gate)
        {
            try
            {
                if (File.Exists(_file) && new FileInfo(_file).Length > MaxBytes)
                    File.Move(_file, _file + ".anterior", overwrite: true);
                File.AppendAllText(_file, $"{DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level} {message}{Environment.NewLine}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Un fallo del registro nunca debe detener la aplicación.
            }
        }
    }
}
