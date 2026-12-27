using System.Windows;
using Switch2Presence.App.Views;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App;

/// <summary>«Actualizar» desde Inicio o desde Acerca de.</summary>
public static class Updater
{
    public static async void Run(DependencyObject from)
    {
        var h = App.Host;
        if (!AppHost.CanUpdate) { MainWindow.OpenReleases(); return; }
        if (h.UpdateProgress is not null) return;
        if (h.Activity.Status != ActivityStatus.Stopped && !Ask.Confirm(from, Tr("¿Actualizar ahora?"), Tr("LinkPulse se cerrará un momento. La partida en marcha se guarda en el historial y podrás continuarla al volver."), Tr("Actualizar"))) return;
        try { await h.UpdateAsync(); }
        catch (OperationCanceledException) { }
        catch (Exception)
        {
            if (Ask.Confirm(from, Tr("No se pudo actualizar"), Tr("Comprueba tu conexión e inténtalo de nuevo. También puedes descargar la versión nueva desde GitHub."), Tr("Abrir GitHub"))) MainWindow.OpenReleases();
        }
    }
}
