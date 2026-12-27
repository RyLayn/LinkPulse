using System.Windows;
using System.Windows.Controls;
using Switch2Presence.Core.Discord;

namespace Switch2Presence.App.Views;

/// <summary>Conecta o desconecta la cuenta de Discord. Se usa en Inicio y en Configuración.</summary>
public partial class AccountCard : UserControl
{
    private AccountState? _shown;

    public AccountCard() { InitializeComponent(); Localize.Apply(this); }

    /// <summary>Sin la biblioteca oficial o sin identificador, esta copia no puede conectar cuentas.</summary>
    public static bool Available => SocialClient.Included && DiscordPresenceService.IsValidApplicationId(App.Host.Settings.Current.ActiveApplicationId);

    public void Refresh()
    {
        var a = App.Host.Account;
        // Si se cambió de aplicación de Discord, el permiso anterior ya no sirve.
        var state = a.State == AccountState.SignedIn && !a.Works(App.Host.Settings.Current.ActiveApplicationId) ? AccountState.Expired : a.State;
        var signed = state == AccountState.SignedIn;
        (Out.Visibility, In.Visibility) = (signed ? Visibility.Collapsed : Visibility.Visible, signed ? Visibility.Visible : Visibility.Collapsed);
        var expired = state == AccountState.Expired;
        Heading.Text = expired ? Tr("Vuelve a conectar tu cuenta") : Tr("Muestra tu juego sin abrir Discord");
        Explain.Text = expired ? Tr("El permiso caducó o lo retiraste en Discord. Mientras tanto, LinkPulse usa el Discord abierto en este PC.")
            : Tr("Conecta tu cuenta una vez y LinkPulse publicará tu juego aunque Discord esté cerrado o no esté instalado.");
        ConnectText.Text = expired ? Tr("Volver a conectar") : Tr("Conectar con Discord");
        System.Windows.Automation.AutomationProperties.SetName(ConnectButton, ConnectText.Text);
        Who.Text = a.Name ?? Tr("Tu cuenta de Discord");
        (Face.Url, Face.Title) = (a.Avatar, a.Name is { Length: > 0 } n ? n[..1].ToUpperInvariant() : "");
        if (_shown is not null && _shown != state) { if (signed) Motion.Pop(Ring); Motion.Enter(signed ? In : Out, 8); }
        _shown = state;
    }

    private void Connect(object s, RoutedEventArgs e) { new LoginWindow { Owner = Window.GetWindow(this) }.ShowDialog(); Refresh(); }

    private async void Disconnect(object s, RoutedEventArgs e)
    {
        if (!Ask.Confirm(this, Tr("¿Desconectar tu cuenta?"), Tr("Se borrará el permiso guardado en este PC y se pedirá a Discord que lo anule. Tu juego dejará de verse si Discord está cerrado."), Tr("Desconectar"))) return;
        Leave.IsEnabled = false;
        try
        {
            if (!await App.Host.Account.SignOutAsync())
                Ask.Tell(this, Tr("Cuenta desconectada"), Tr("El permiso ya no está en este PC, pero Discord no confirmó que lo haya anulado. Puedes quitarlo tú en Discord: Ajustes de usuario > Aplicaciones autorizadas."));
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { Ask.Tell(this, Tr("No se pudo borrar el permiso"), ex.Message); }
        finally { Leave.IsEnabled = true; Refresh(); }
    }
}
