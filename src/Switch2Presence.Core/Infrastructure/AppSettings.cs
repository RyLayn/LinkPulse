using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Remote;

namespace Switch2Presence.Core.Infrastructure;

/// <summary>Cómo se coloca el nombre del juego en la tarjeta de Discord.</summary>
public enum TitleMode
{
    /// <summary>Pide el juego como título y cambia a <see cref="Compatible"/> si Discord no lo acepta.</summary>
    Automatic,
    /// <summary>El título es el nombre de la aplicación de Discord y el juego va en "details".</summary>
    Compatible
}

public enum SignalReturnAction { ResumeAutomatically, DoNothing }

/// <summary>Preferencias. No contiene contraseñas ni claves.</summary>
public sealed class AppSettings
{
    /// <summary>Aplicación de Discord de LinkPulse, la misma para todos: así funciona nada más instalarla. Se añade al compilar (docs/DESARROLLO.md) y no está en el código. No da acceso a ninguna cuenta.</summary>
    public static readonly string LinkPulseApplicationId = typeof(AppSettings).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "DiscordAppId")?.Value ?? "";
    /// <summary>Vacío = la de LinkPulse. Solo se usa si alguien escribe la suya en el archivo de configuración.</summary>
    public string DiscordApplicationId { get; set; } = "";
    [JsonIgnore] public string ActiveApplicationId => string.IsNullOrWhiteSpace(DiscordApplicationId) ? LinkPulseApplicationId : DiscordApplicationId;
    public TitleMode TitleMode { get; set; } = TitleMode.Automatic;
    public string PlatformText { get; set; } = "Jugando en Nintendo Switch 2";
    /// <summary>URL https o clave de un recurso subido al portal de Discord. Vacío = sin imagen pequeña.</summary>
    public string SmallImage { get; set; } = "";

    /// <summary>True: modo automático (usa la capturadora si la hay). False: siempre manual, sin mirar la señal HDMI.</summary>
    public bool CaptureEnabled { get; set; } = true;
    /// <summary>Capturadora elegida a mano o usada por última vez (ruta de interfaz de Windows).</summary>
    public string? CaptureDevicePath { get; set; }
    public int ProbeIntervalSeconds { get; set; } = 20;
    public int SignalLostDelaySeconds { get; set; } = 30;
    public bool StopOnSignalLost { get; set; } = true;
    public SignalReturnAction OnSignalReturn { get; set; } = SignalReturnAction.ResumeAutomatically;
    public Dictionary<string, SignalProfile> SignalProfiles { get; set; } = [];

    /// <summary>Control desde el móvil por la red local. Desactivado hasta que lo pidas.</summary>
    public bool RemoteEnabled { get; set; }
    public int RemotePort { get; set; } = RemoteServer.DefaultPort;
    public List<PairedDevice> RemoteDevices { get; set; } = [];

    public bool MinimizeToTray { get; set; } = true;
    public bool ResumeLastGameOnStart { get; set; }
    public string? LastGameId { get; set; }

    public int CoverCacheLimitMb { get; set; } = 500;
    public bool AutoUpdateCatalog { get; set; } = true;
    public DateTime? LastCatalogUpdateUtc { get; set; }
    /// <summary>Última descarga completa; las demás solo piden lo que cambió.</summary>
    public DateTime? LastFullCatalogUtc { get; set; }

    public ThemeTone Tone { get; set; } = ThemeTone.Dark;
    /// <summary>Identificador de <see cref="Swatch"/>, <see cref="Swatch.OfGame"/> o <see cref="Swatch.Custom"/>.</summary>
    public string ThemeColor { get; set; } = "rojo";
    public int CustomHue { get; set; } = 210;
    public BackdropStyle Backdrop { get; set; } = BackdropStyle.Gradient;
    public bool Animations { get; set; } = true;
    public CoverScale CoverScale { get; set; } = CoverScale.Medium;
    /// <summary>Última posición y tamaño de la ventana.</summary>
    public Area? Window { get; set; }
    public bool WindowMaximized { get; set; }
}

/// <summary>Lectura y escritura generadas al compilar: evita analizar las clases en cada arranque.</summary>
[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

public sealed class SettingsStore
{
    private readonly string _file;
    private readonly Lock _gate = new();

    public AppSettings Current { get; }
    public event Action? Changed;

    public SettingsStore(string file)
    {
        _file = file;
        Current = Load();
        Current.ProbeIntervalSeconds = Math.Clamp(Current.ProbeIntervalSeconds, 5, 600);
        Current.SignalLostDelaySeconds = Math.Clamp(Current.SignalLostDelaySeconds, 5, 3600);
        Current.CoverCacheLimitMb = Math.Clamp(Current.CoverCacheLimitMb, 50, 20000);
        // Las versiones anteriores a la 1.6 guardaban aquí el identificador incluido.
        if (Current.DiscordApplicationId?.Trim() is not { Length: > 0 } id || id == AppSettings.LinkPulseApplicationId) Current.DiscordApplicationId = "";
        Current.CustomHue = Math.Clamp(Current.CustomHue, 0, 359);
    }

    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            change(Current);
            // Escritura atómica: un corte de luz no deja el archivo a medias.
            var temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(Current, SettingsJson.Default.AppSettings));
            File.Move(temp, _file, overwrite: true);
        }
        Changed?.Invoke();
    }

    private AppSettings Load()
    {
        if (!File.Exists(_file)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllText(_file), SettingsJson.Default.AppSettings) ?? new AppSettings();
        }
        catch (JsonException ex)
        {
            Log.Error("Configuración dañada; se conserva una copia y se usan los valores por defecto", ex);
            File.Copy(_file, _file + ".danado", overwrite: true);
            return new AppSettings();
        }
    }
}
