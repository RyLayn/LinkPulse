namespace Switch2Presence.Core.Infrastructure;

/// <summary>Escritura que un corte de luz no deja a medias: primero otro archivo, ya en el disco de verdad, y después el cambio de nombre.</summary>
public static class SafeFile
{
    public static void Write(string file, byte[] data)
    {
        var temp = file + ".tmp";
        using (var f = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            f.Write(data);
            f.Flush(flushToDisk: true);
        }
        File.Move(temp, file, overwrite: true);
    }
}
