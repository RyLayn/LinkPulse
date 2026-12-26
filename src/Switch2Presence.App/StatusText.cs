using System.Windows.Media;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Discord;

namespace Switch2Presence.App;

public sealed record StatusInfo(string Title, string Detail, Brush Color);

/// <summary>Traduce los estados internos a frases que dicen qué pasa y qué hacer.</summary>
public static class StatusText
{
    private static Brush B(string key) => (Brush)System.Windows.Application.Current.FindResource(key);

    public static StatusInfo Discord(DiscordPresenceService d)
    {
        var error = d.LastResult?.Error;
        return d.State switch
        {
            DiscordState.NotConfigured => new("Sin aplicación de Discord", "Esta copia se compiló sin el identificador de LinkPulse. Instala la versión publicada.", B("Warn")),
            DiscordState.InvalidApplicationId => new("Discord no reconoce LinkPulse", "Instala la última versión de LinkPulse.", B("Bad")),
            DiscordState.DiscordNotRunning => new("Discord está cerrado", "Ábrelo o conecta tu cuenta.", B("Warn")),
            DiscordState.NotResponding => new("Discord no responde", "Está abierto, pero no contesta. Ciérralo del todo desde su icono junto al reloj y ábrelo de nuevo.", B("Warn")),
            DiscordState.Offline => new("Sin conexión con Discord", "Se reintenta solo. Comprueba tu conexión a Internet.", B("Warn")),
            DiscordState.Connecting => new("Conectando", "Esperando respuesta de Discord.", B("Warn")),
            _ when error is not null => new("Discord rechazó la actividad", error, B("Bad")),
            _ when d.UsesAccount => new("Cuenta conectada", (d.UserName is null ? "Con tu cuenta" : $"Con la cuenta de {d.UserName}") + (d.Published is null ? ", al empezar a jugar." : "."), B("Good")),
            _ => new("Conectado", d.UserName is null ? "Listo para publicar." : $"Sesión de {d.UserName}.", B("Good"))
        };
    }

    public static StatusInfo Signal(CaptureMonitor c) => c.State switch
    {
        SignalState.Signal => new("Señal presente", c.LastFormatChange is { } t ? $"Último cambio de formato: {t:HH:mm}." : "La consola envía imagen.", B("Good")),
        SignalState.NoSignal => new("Sin señal", "La capturadora no recibe imagen de la consola.", B("Bad")),
        SignalState.Unverified => new("Señal sin verificar", "La capturadora emite vídeo. Calíbrala para saber si viene de la consola.", B("Warn")),
        SignalState.NotDetectable => new("No detectable", "Este modelo se comporta igual con y sin señal. Detén la actividad a mano.", B("Muted")),
        SignalState.InUse => new("Capturadora en uso", "Otro programa la tiene abierta. La actividad no cambia.", B("Muted")),
        SignalState.Error => new("Error de captura", SignalProbe.Explain(c.LastProbe?.HResult ?? 0), B("Bad")),
        SignalState.Viewing => new("Viendo la consola", "La imagen llega a LinkPulse.", B("Good")),
        SignalState.Checking => new("Comprobando", "Buscando la capturadora.", B("Muted")),
        SignalState.Disabled => new("No se vigila", "Detén la actividad cuando termines de jugar.", B("Muted")),
        _ => new("No se vigila", "Detén la actividad cuando termines de jugar.", B("Muted"))
    };

    public static StatusInfo Mode(CaptureMonitor c) => c.Mode switch
    {
        OperatingMode.Manual => new("Siempre manual", "Tú inicias y detienes la actividad.", B("Good")),
        OperatingMode.WithCard when c.Selected is { } d => new("Con capturadora", d.Vid is null ? d.DisplayName : $"{d.DisplayName}, {d.Vid}:{d.Pid}", B("Good")),
        _ when c.State == SignalState.ChoiceRequired => new("Sin capturadora", "Hay varias conectadas. Elige una en Configuración si quieres usarla.", B("Good")),
        _ => new("Sin capturadora", "Tú inicias y detienes la actividad.", B("Good"))
    };
}
