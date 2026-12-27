using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Remote;
using Switch2Presence.Core.Viewer;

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
    public const string DefaultPlatformText = "Jugando en Nintendo Switch 2";
    /// <summary>Desde la 1.14 esto, <see cref="ShowTime"/>, <see cref="FriendCode"/> y <see cref="LinkButton"/> viven en los perfiles (PersonalStore). Aquí solo se leen los de antes.</summary>
    public string PlatformText { get; set; } = DefaultPlatformText;
    public AppLanguage Language { get; set; }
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

    /// <summary>Imagen y sonido al ver la consola en LinkPulse. Vacío = elegir solo.</summary>
    public string ViewerFormat { get; set; } = "";
    public string ViewerInput { get; set; } = "";
    public string ViewerOutput { get; set; } = "";
    public int ViewerVolume { get; set; } = 100;
    public bool ViewerMuted { get; set; }
    /// <summary>Milisegundos que se retrasa el sonido, si va por delante de la imagen.</summary>
    public int ViewerAudioDelay { get; set; }
    public Picture ViewerPicture { get; set; } = new();
    public ColorRange ViewerRange { get; set; }
    public ColorMatrix ViewerMatrix { get; set; }
    /// <summary>El historial se abre por juegos en vez de por sesiones.</summary>
    public bool HistoryByGame { get; set; }
    /// <summary>Tener siempre a mano los últimos segundos, en memoria, para poder guardarlos. Desactivado hasta que lo pidas.</summary>
    public bool ClipsEnabled { get; set; }
    public int ClipSeconds { get; set; } = 30;
    /// <summary>Vacío = LinkPulse, dentro de Vídeos.</summary>
    public string CapturesFolder { get; set; } = "";
    /// <summary>Último sitio de la mini ventana.</summary>
    public Area? MiniWindow { get; set; }

    /// <summary>Control desde el móvil por la red local. Desactivado hasta que lo pidas.</summary>
    public bool RemoteEnabled { get; set; }
    public int RemotePort { get; set; } = RemoteServer.DefaultPort;
    public List<PairedDevice> RemoteDevices { get; set; } = [];

    public bool MinimizeToTray { get; set; } = true;
    public bool ResumeLastGameOnStart { get; set; }
    public string? LastGameId { get; set; }
    /// <summary>Detiene una partida olvidada tras estas horas seguidas sin tocarla. 0 = nunca.</summary>
    public int AutoStopHours { get; set; } = 12;
    /// <summary>Último modo de consola elegido. Se conserva de una partida a otra.</summary>
    public ConsoleMode ConsoleMode { get; set; }
    public bool ShowTime { get; set; } = true;
    public string FriendCode { get; set; } = "";
    public bool LinkButton { get; set; }

    public bool CheckUpdates { get; set; } = true;
    public DateTime? LastUpdateCheckUtc { get; set; }
    /// <summary>Última versión publicada que se conoce, y la que el usuario prefirió no ver.</summary>
    public string? LatestVersion { get; set; }
    public string? DismissedVersion { get; set; }

    public int CoverCacheLimitMb { get; set; } = 500;
    /// <summary>Guardar para siempre las portadas de todo el catálogo, también las de los juegos que vayan saliendo.</summary>
    public bool KeepAllCovers { get; set; }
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
    public Corners Corners { get; set; } = Corners.Soft;
    public Glass Glass { get; set; } = Glass.Solid;
    public Pace Pace { get; set; } = Pace.Normal;
    public TextSize TextSize { get; set; } = TextSize.Normal;
    public LibraryView LibraryView { get; set; }
    /// <summary>Orden y visibilidad de los bloques de Inicio (<see cref="HomeLayout"/>). Vacío = como viene de serie.</summary>
    public List<string> HomeBlocks { get; set; } = [];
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
        Clean(Current);
    }

    /// <summary>Deja en su sitio lo que venga fuera de rango, de un archivo editado a mano o de una copia.</summary>
    internal static void Clean(AppSettings Current)
    {
        Current.ProbeIntervalSeconds = Math.Clamp(Current.ProbeIntervalSeconds, 5, 600);
        Current.SignalLostDelaySeconds = Math.Clamp(Current.SignalLostDelaySeconds, 5, 3600);
        if (Current.RemotePort is < 1024 or > 65535) Current.RemotePort = new AppSettings().RemotePort;
        Current.CoverCacheLimitMb = Math.Clamp(Current.CoverCacheLimitMb, 50, 20000);
        // Las versiones anteriores a la 1.6 guardaban aquí el identificador incluido.
        if (Current.DiscordApplicationId?.Trim() is not { Length: > 0 } id || id == AppSettings.LinkPulseApplicationId) Current.DiscordApplicationId = "";
        Current.FriendCode = PlayDetail.FriendCode(Current.FriendCode) ?? "";
        Current.AutoStopHours = Math.Clamp(Current.AutoStopHours, 0, 48);
        Current.ViewerVolume = Math.Clamp(Current.ViewerVolume, 0, 100);
        Current.ViewerAudioDelay = Math.Clamp(Current.ViewerAudioDelay, 0, 300);
        Current.ViewerFormat = (Current.ViewerFormat ?? "").Replace(',', '.'); // Hasta la 1.10.8 dependía del formato regional.
        Current.ViewerPicture = (Current.ViewerPicture ?? new()).Clean();
        Current.CustomHue = Math.Clamp(Current.CustomHue, 0, 359);
        Current.ClipSeconds = Math.Clamp(Current.ClipSeconds, 15, 120);
        (Current.ViewerInput, Current.ViewerOutput, Current.SmallImage, Current.ThemeColor, Current.CapturesFolder) = (Current.ViewerInput ?? "", Current.ViewerOutput ?? "", Current.SmallImage ?? "", Current.ThemeColor ?? "rojo", Current.CapturesFolder ?? "");
        (Current.SignalProfiles, Current.RemoteDevices, Current.HomeBlocks) = (Current.SignalProfiles ?? [], Current.RemoteDevices ?? [], Current.HomeBlocks ?? []);
        // El texto de serie sigue al idioma; el que haya escrito el usuario no se toca.
        if (string.IsNullOrWhiteSpace(Current.PlatformText)) Current.PlatformText = AppSettings.DefaultPlatformText;
    }

    public void Update(Action<AppSettings> change)
    {
        lock (_gate)
        {
            change(Current);
            try { SafeFile.Write(_file, JsonSerializer.SerializeToUtf8Bytes(Current, SettingsJson.Default.AppSettings)); }
            // Con el disco lleno el cambio vale hasta cerrar; el siguiente guardado lo vuelve a intentar.
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Error("Configuración sin guardar", ex); }
        }
        Changed?.Invoke();
    }

    /// <summary>Un antivirus o una copia de seguridad pueden tenerlo ocupado un instante. Empezar de cero borraría los ajustes buenos.</summary>
    private string ReadText()
    {
        for (var n = 0; ; n++)
            try { return File.ReadAllText(_file); }
            catch (IOException) when (n < 15) { Thread.Sleep(100); }
    }

    private AppSettings Load()
    {
        if (!File.Exists(_file)) return new AppSettings();
        try
        {
            return JsonSerializer.Deserialize(ReadText(), SettingsJson.Default.AppSettings) ?? new AppSettings();
        }
        catch (JsonException ex)
        {
            Log.Error("Configuración dañada; se conserva una copia y se usan los valores por defecto", ex);
            File.Copy(_file, _file + ".danado", overwrite: true);
            return new AppSettings();
        }
    }
}
