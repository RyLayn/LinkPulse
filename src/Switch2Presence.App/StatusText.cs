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
            DiscordState.NotConfigured => new(Tr("Sin aplicación de Discord"), Tr("Esta copia se compiló sin el identificador de LinkPulse. Instala la versión publicada."), B("Warn")),
            DiscordState.InvalidApplicationId => new(Tr("Discord no reconoce LinkPulse"), Tr("Instala la última versión de LinkPulse."), B("Bad")),
            DiscordState.DiscordNotRunning => new(Tr("Discord está cerrado"), Tr("Ábrelo o conecta tu cuenta."), B("Warn")),
            DiscordState.NotResponding => new(Tr("Discord no responde"), Tr("Está abierto, pero no contesta. Ciérralo del todo desde su icono junto al reloj y ábrelo de nuevo."), B("Warn")),
            DiscordState.Offline => new(Tr("Sin conexión con Discord"), Tr("Se reintenta solo. Comprueba tu conexión a Internet."), B("Warn")),
            DiscordState.Connecting => new(Tr("Conectando"), Tr("Esperando respuesta de Discord."), B("Warn")),
            _ when error is not null => new(Tr("Discord rechazó la actividad"), error, B("Bad")),
            _ when d.UsesAccount => new(Tr("Cuenta conectada"), (d.UserName is null ? Tr("Con tu cuenta") : Tf($"Con la cuenta de {d.UserName}")) + (d.Published is null ? Tr(", al empezar a jugar.") : "."), B("Good")),
            _ => new(Tr("Conectado"), d.UserName is null ? Tr("Listo para publicar.") : Tf($"Sesión de {d.UserName}."), B("Good"))
        };
    }

    public static StatusInfo Signal(CaptureMonitor c) => c.State switch
    {
        SignalState.Signal => new(Tr("Señal presente"), c.LastFormatChange is { } t ? Tf($"Último cambio de formato: {t:HH:mm}.") : Tr("La consola envía imagen."), B("Good")),
        SignalState.NoSignal => new(Tr("Sin señal"), Tr("La capturadora no recibe imagen de la consola."), B("Bad")),
        SignalState.Unverified => new(Tr("Señal sin verificar"), Tr("La capturadora emite vídeo. Calíbrala para saber si viene de la consola."), B("Warn")),
        SignalState.NotDetectable => new(Tr("No detectable"), Tr("Este modelo se comporta igual con y sin señal. Detén la actividad a mano."), B("Muted")),
        SignalState.InUse => new(Tr("Capturadora en uso"), Tr("Otro programa la tiene abierta. La actividad no cambia."), B("Muted")),
        SignalState.Error => new(Tr("Error de captura"), SignalProbe.Explain(c.LastProbe?.HResult ?? 0), B("Bad")),
        SignalState.Viewing => new(Tr("Viendo la consola"), Tr("La imagen llega a LinkPulse."), B("Good")),
        SignalState.Checking => new(Tr("Comprobando"), Tr("Buscando la capturadora."), B("Muted")),
        SignalState.Disabled => new(Tr("No se vigila"), Tr("Detén la actividad cuando termines de jugar."), B("Muted")),
        _ => new(Tr("No se vigila"), Tr("Detén la actividad cuando termines de jugar."), B("Muted"))
    };

    public static StatusInfo Mode(CaptureMonitor c) => c.Mode switch
    {
        OperatingMode.Manual => new(Tr("Siempre manual"), Tr("Tú inicias y detienes la actividad."), B("Good")),
        OperatingMode.WithCard when c.Selected is { } d => new(Tr("Con capturadora"), d.DisplayName, B("Good")),
        _ when c.State == SignalState.ChoiceRequired => new(Tr("Sin capturadora"), Tr("Hay varias conectadas. Elige una en Configuración si quieres usarla."), B("Good")),
        _ => new(Tr("Sin capturadora"), Tr("Tú inicias y detienes la actividad."), B("Good"))
    };
}
