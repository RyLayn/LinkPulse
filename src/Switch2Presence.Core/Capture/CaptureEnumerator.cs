using System.Text.RegularExpressions;

namespace Switch2Presence.Core.Capture;

/// <summary>Encuentra fuentes de vídeo y estima cuáles son capturadoras combinando varias pistas, no solo el nombre.</summary>
public static partial class CaptureEnumerator
{
    // Fabricantes USB dedicados a la captura. No figura aquí UGREEN porque su VID se comparte con cámaras y otros productos.
    private static readonly Dictionary<string, string> CaptureVendors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["534D"] = "MacroSilicon", ["345F"] = "MacroSilicon", ["0FD9"] = "Elgato", ["07CA"] = "AVerMedia", ["2935"] = "Magewell"
    };

    // "USB Video Device" es el nombre que Windows pone a cualquier cámara sin nombre propio.
    [GeneratedRegex(@"captur|hdmi|cam ?link|live gamer|grabber|usb ?(2\.0|3\.0|3)? ?video(?! device)|ugreen|cm700|25173|elgato|avermedia|magewell|ezcap|shadowcast|genki", RegexOptions.IgnoreCase)]
    private static partial Regex CaptureWords();
    [GeneratedRegex(@"webcam|camera|c[aá]mara|integrated|facecam|facetime|infrared|\bIR\b|virtual|obs", RegexOptions.IgnoreCase)]
    private static partial Regex CameraWords();
    [GeneratedRegex(@"vid_([0-9a-f]{4}).*?pid_([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex UsbId();

    public static IReadOnlyList<CaptureDevice> Enumerate() =>
        [.. Mf.EnumerateVideoDevices().Select(d =>
        {
            var info = DeviceProperties.Read(d.Path);
            return Classify(d.Path, d.Name, info.Manufacturer, info.Model, info.InstanceId, info.HasAudioSibling);
        }).OrderByDescending(d => d.CaptureScore)];

    public static CaptureDevice Classify(string path, string name, string? manufacturer, string? model, string? instanceId, bool hasAudio)
    {
        var m = UsbId().Match(instanceId ?? path);
        string? vid = m.Success ? m.Groups[1].Value.ToUpperInvariant() : null, pid = m.Success ? m.Groups[2].Value.ToUpperInvariant() : null;
        var text = $"{name} {model}";
        var score = 0;
        var evidence = new List<string>();
        void Add(int points, string reason) { score += points; evidence.Add($"{reason} ({points:+0;-0})"); }

        if (vid is not null && CaptureVendors.TryGetValue(vid, out var vendor)) { Add(50, $"fabricante de capturadoras: {vendor}"); manufacturer = vendor; }
        if (CaptureWords().IsMatch(text)) Add(50, "nombre propio de una capturadora");
        if (hasAudio) Add(20, "incluye entrada de audio");
        if (CameraWords().IsMatch(text)) Add(-80, "nombre propio de una cámara");
        if (text.Contains("ugreen", StringComparison.OrdinalIgnoreCase)) manufacturer = "UGREEN";
        if (evidence.Count == 0) evidence.Add("sin indicios suficientes");
        return new(path, name, manufacturer, model, instanceId, vid, pid, score, evidence);
    }

    /// <summary>Elige el recordado; si no está, la única capturadora. Nunca elige sola una cámara ni entre varias.</summary>
    public static CaptureDevice? Choose(IReadOnlyList<CaptureDevice> devices, string? remembered)
    {
        if (remembered is not null && devices.FirstOrDefault(d => d.Path.Equals(remembered, StringComparison.OrdinalIgnoreCase)) is { } same) return same;
        var cards = devices.Where(d => d.IsCaptureCard).ToList();
        if (cards.Count == 1) return cards[0];
        // Mismo modelo en otro puerto USB: la ruta cambia pero VID y PID no.
        if (remembered is not null && UsbId().Match(remembered) is { Success: true } m)
        {
            var twins = cards.Where(d => d.Vid == m.Groups[1].Value.ToUpperInvariant() && d.Pid == m.Groups[2].Value.ToUpperInvariant()).ToList();
            if (twins.Count == 1) return twins[0];
        }
        return null;
    }
}
