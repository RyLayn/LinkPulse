using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App.Views;

/// <summary>
/// Navegador interno para iniciar sesión en la página de Discord. Es privado y temporal: no guarda la sesión, ni contraseñas, ni historial,
/// y no puede salir de discord.com. LinkPulse solo recibe el código con el que Discord concede el permiso.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly CancellationTokenSource _closed = new();
    private LoginAttempt? _attempt;
    private WebView2? _view;
    private bool _ok, _busy;

    public LoginWindow()
    {
        InitializeComponent();
        Localize.Apply(this);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 20);
        Loaded += (_, _) => Animate();
        Closed += (_, _) => { _closed.Cancel(); _ = CleanAsync(); };
    }

    private void Animate()
    {
        Motion.Enter(HeroApp, 18);
        Motion.Enter(HeroDiscord, 18, 90);
        var delay = 160;
        foreach (FrameworkElement f in Facts.Children) { Motion.Enter(f, 16, delay); delay += 70; }
        var step = 0;
        foreach (var dot in new[] { Dot1, Dot2, Dot3 }) Motion.Wave(dot, 420 + 170 * step++, 4);
    }

    private async void Start(object s, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;
        Go.IsEnabled = false;
        try
        {
            _attempt = LoginAttempt.Create(App.Host.Settings.Current.ActiveApplicationId);
            _view = new WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x31, 0x33, 0x38), CreationProperties = new() { UserDataFolder = App.Host.Paths.LoginBrowser, IsInPrivateModeEnabled = true, Language = Core.Infrastructure.Lang.English ? "en-US" : "es" } };
            Holder.Children.Add(_view);
            Address.Text = Tr("Abriendo discord.com…");
            Show(Web);
            Motion.Slide(Bar, true, ActualWidth);
            await _view.EnsureCoreWebView2Async();
            if (_closed.IsCancellationRequested || _view is null) return;
            var core = _view.CoreWebView2;
            var o = core.Settings;
            o.IsPasswordAutosaveEnabled = o.IsGeneralAutofillEnabled = o.AreDevToolsEnabled = o.AreHostObjectsAllowed = o.IsWebMessageEnabled = o.AreDefaultContextMenusEnabled = o.IsStatusBarEnabled = false;
            core.NavigationStarting += OnNavigating;
            core.SourceChanged += (_, _) => { if (Uri.TryCreate(core.Source, UriKind.Absolute, out var u) && LoginAttempt.IsDiscord(u)) Address.Text = u.Host; };
            core.NavigationCompleted += OnLoaded;
            core.NewWindowRequested += (_, a) => { a.Handled = true; if (Uri.TryCreate(a.Uri, UriKind.Absolute, out var u) && LoginAttempt.IsDiscord(u)) Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); };
            core.LaunchingExternalUriScheme += (_, a) => a.Cancel = true; // No abre la app de Discord.
            core.PermissionRequested += (_, a) => a.State = CoreWebView2PermissionState.Deny;
            core.DownloadStarting += (_, a) => a.Cancel = true;
            core.ProcessFailed += (_, a) => { if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) Fail(Tr("El navegador interno se cerró. Vuelve a intentarlo.")); };
            core.Navigate(_attempt.Url.AbsoluteUri);
        }
        catch (WebView2RuntimeNotFoundException) { Fail(Tr("Falta Microsoft Edge WebView2, que viene con Windows 11. Instálalo desde la web de Microsoft y vuelve a intentarlo.")); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            if (_closed.IsCancellationRequested) return;
            Log.Error("Navegador interno", ex);
            Fail(Tr("No se pudo abrir el navegador interno. Cierra LinkPulse, ábrelo y prueba otra vez."));
        }
    }

    private void OnNavigating(object? s, CoreWebView2NavigationStartingEventArgs e)
    {
        var uri = Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) ? u : null;
        if (uri is not null && LoginAttempt.IsRedirect(uri)) { e.Cancel = true; _ = CompleteAsync(uri); return; }
        if (uri is null || !LoginAttempt.IsDiscord(uri)) { e.Cancel = true; Log.Warn("Navegador interno: se bloqueó una página ajena a Discord"); return; }
        Motion.Slide(Bar, true, ActualWidth);
    }

    private void OnLoaded(object? s, CoreWebView2NavigationCompletedEventArgs e)
    {
        Motion.Slide(Bar, false, ActualWidth);
        if (!e.IsSuccess && _view is not null && e.WebErrorStatus is not (CoreWebView2WebErrorStatus.OperationCanceled or CoreWebView2WebErrorStatus.ConnectionAborted or CoreWebView2WebErrorStatus.Unknown))
            Fail(Tr("No se pudo abrir la página de Discord. Comprueba tu conexión a Internet."));
    }

    private async Task CompleteAsync(Uri redirect)
    {
        if (_attempt is not { } attempt) return;
        _attempt = null; // Cada inicio sirve una sola vez.
        try
        {
            if (attempt.ReadCode(redirect) is not { } code) { Fail(Tr("No diste el permiso, así que no se ha guardado nada."), Tr("Conexión cancelada")); return; }
            Address.Text = Tr("Guardando el permiso…");
            await App.Host.Account.SignInAsync(attempt, code, _closed.Token);
            RemoveBrowser();
            _ok = true;
            ResultTitle.Text = App.Host.Account.Name is { } name ? Tf($"¡Listo, {name}!") : Tr("¡Cuenta conectada!");
            ResultText.Text = Tr("Elige un juego y aparecerá en tu perfil, aunque Discord esté cerrado.");
            (ResultButton.Content, ResultClose.Visibility) = (Tr("Empezar"), Visibility.Collapsed);
            Paint(true);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TimeoutException or DiscordAccount.OAuthException or IOException) { Log.Warn("Inicio de sesión: " + ex.Message); Fail(ex.Message); }
    }

    private void Fail(string text, string title = "No se pudo conectar")
    {
        RemoveBrowser();
        _ok = false;
        (ResultTitle.Text, ResultText.Text) = (Tr(title), text);
        (ResultButton.Content, ResultClose.Visibility) = (Tr("Volver a intentarlo"), Visibility.Visible);
        Paint(false);
    }

    private void Paint(bool ok)
    {
        Disc.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ok ? "Good" : "Warn");
        (Check.Visibility, Cross.Visibility) = (ok ? Visibility.Visible : Visibility.Collapsed, ok ? Visibility.Collapsed : Visibility.Visible);
        Show(Result);
        Motion.Pop(Disc);
        if (ok) { Motion.Draw(Check, 62, 200); Motion.Beat(Halo); } else Motion.Pop(Cross);
        Motion.Enter(ResultTitle, 14, 160);
        Motion.Enter(ResultText, 14, 220);
        Motion.Enter(ResultButton, 14, 280);
        ResultButton.Focus();
    }

    private void Finish(object s, RoutedEventArgs e)
    {
        if (_ok) { Close(); return; }
        (_busy, Go.IsEnabled) = (false, true);
        Show(Intro);
    }

    private void Show(FrameworkElement view)
    {
        foreach (var f in new FrameworkElement[] { Intro, Web, Result }) f.Visibility = f == view ? Visibility.Visible : Visibility.Collapsed;
        if (view != Web) Motion.Enter(view, 12); // El navegador es una ventana de Windows y no admite transparencias.
    }

    private void RemoveBrowser()
    {
        var view = _view;
        _view = null;
        if (view is null) return;
        Holder.Children.Clear();
        // Fuera del aviso que lo está usando.
        Dispatcher.BeginInvoke(view.Dispose);
    }

    /// <summary>Borra la carpeta temporal cuando el navegador termina de cerrarse.</summary>
    private async Task CleanAsync()
    {
        RemoveBrowser();
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(500);
            if (Application.Current.Windows.OfType<LoginWindow>().Any()) return;
            try { if (Directory.Exists(App.Host.Paths.LoginBrowser)) Directory.Delete(App.Host.Paths.LoginBrowser, true); return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
