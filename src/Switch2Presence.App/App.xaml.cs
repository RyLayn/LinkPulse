using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Switch2Presence.Core.Infrastructure;

namespace Switch2Presence.App;

public partial class App : System.Windows.Application
{
    private const string InstanceName = "Switch2DiscordPresence";
    private Mutex? _mutex;
    private EventWaitHandle? _showRequest, _exitRequest;
    private RegisteredWaitHandle? _showWait, _exitWait;
    private TrayIcon? _tray;
    private HwndSource? _messages;
    private MainWindow? _window;
    private bool _exiting, _reloading;

    public static AppHost Host { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // La carpeta de datos forma parte del nombre: así una copia de prueba no interfiere con la instalada.
        var suffix = Environment.GetEnvironmentVariable("S2DP_DATA") is { Length: > 0 } p ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(p)))[..12] : "";
        if (e.Args.Contains("--exit")) { Shutdown(CloseRunningInstance(InstanceName + suffix)); return; }
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + suffix + ".Show");
        _mutex = new Mutex(true, InstanceName + suffix, out var first);
        if (!first) { _showRequest.Set(); Shutdown(); return; }

        DispatcherUnhandledException += (_, a) =>
        {
            Log.Error("Error no controlado en la interfaz", a.Exception);
            a.Handled = true;
            System.Windows.MessageBox.Show(Tr("Ha ocurrido un error inesperado. La aplicación sigue funcionando y el detalle está en el registro.\n\n") + a.Exception.Message, "LinkPulse", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("Error fatal", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("Tarea con error", a.Exception); a.SetObserved(); };

        try { Host = new AppHost(); }
        catch (Exception ex) { FailStart(ex); return; }
        ThemeManager.Start();
        TitleBar.Start();

        ListenToWindows();
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showRequest, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, Timeout.Infinite, false);
        _exitRequest = new EventWaitHandle(false, EventResetMode.AutoReset, InstanceName + suffix + ".Exit");
        _exitWait = ThreadPool.RegisterWaitForSingleObject(_exitRequest, (_, _) => Dispatcher.BeginInvoke(() => _ = ExitAsync()), null, Timeout.Infinite, true);
        SessionEnding += (_, _) => Host.Activity.Stop(); // Guarda la sesión al apagar Windows.
        _ = StartHostAsync();
        Host.Menu.Suggested += game => Dispatcher.BeginInvoke(() => Suggest(game));
        if (!e.Args.Contains("--minimized")) ShowWindow();
        // El icono de la bandeja espera a que la ventana esté pintada.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowTray);
    }

    private void ShowTray() { if (!_exiting) _tray = new TrayIcon(Host, ShowWindow, () => _ = ExitAsync()); }

    /// <summary>Nunca cambia el juego por su cuenta: solo pregunta.</summary>
    private void Suggest(Core.Library.Game game)
    {
        if (_exiting) return;
        Toast.Show(_window, Tf($"¿Estás jugando a {game.Title}?"), Tr("Parece que lo acabas de abrir en la consola."), (Tr("Publicar"), () => Host.Activity.Play(game)), 15);
    }

    /// <summary>Vuelve a crear la ventana y la bandeja en el idioma elegido.</summary>
    public void ReloadLanguage()
    {
        // Primero se cierra: la ventana guarda al irse lo que tenía escrito, en su idioma.
        _reloading = true;
        try { _window?.Close(); } finally { _reloading = false; }
        Lang.Use(Host.Settings.Current.Language);
        Host.Library.UseLanguage();
        _tray?.Dispose();
        ShowTray();
        Host.Activity.Refresh(Host.Library);
        ShowWindow();
        _window!.OpenSettings();
    }

    private async Task StartHostAsync()
    {
        try { await Host.StartAsync(); }
        catch (Exception ex) { FailStart(ex); }
    }

    private void FailStart(Exception ex)
    {
        Log.Error("No se pudo iniciar", ex);
        System.Windows.MessageBox.Show(Tr("No se pudo abrir la biblioteca de juegos.\n\n") + ex.Message, "LinkPulse", MessageBoxButton.OK, MessageBoxImage.Error);
        Shutdown(1);
    }

    /// <summary>Lo usa el instalador: cierra la copia abierta guardando la sesión y espera a que termine.</summary>
    /// <returns>7: se cerró. 8: no estaba abierta. 9: no respondió a tiempo.</returns>
    private static int CloseRunningInstance(string name)
    {
        if (!Mutex.TryOpenExisting(name, out var running)) return 8;
        using (running)
        {
            if (!EventWaitHandle.TryOpenExisting(name + ".Exit", out var exit)) return 9;
            using (exit) exit.Set();
            // El mutex se libera al terminar el proceso; quedar "abandonado" también significa que terminó.
            try { if (!running.WaitOne(TimeSpan.FromSeconds(15))) return 9; }
            catch (AbandonedMutexException) { }
            running.ReleaseMutex();
            return 7;
        }
    }

    public void ShowWindow()
    {
        if (_exiting) return;
        if (_window is null)
        {
            _window = new MainWindow();
            _window.Closed += (_, _) =>
            {
                _window = null;
                if (_exiting || _reloading) return;
                if (!Host.Settings.Current.MinimizeToTray) { _ = ExitAsync(); return; }
                // En segundo plano no queda ninguna ventana: se libera su memoria.
                Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true); });
            };
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private async Task ExitAsync()
    {
        if (_exiting) return;
        _exiting = true;
        _window?.Close();
        Toast.Close();
        _showWait?.Unregister(null);
        _exitWait?.Unregister(null);
        _tray?.Dispose();
        _messages?.Dispose();
        try { await Host.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (Exception ex) { Log.Error("Cierre", ex); }
        Shutdown();
    }

    /// <summary>Ventana invisible que recibe los avisos de conexión y desconexión de hardware, sin sondeos.</summary>
    private void ListenToWindows()
    {
        const int DeviceChange = 0x0219, NodesChanged = 0x0007;
        var debounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        debounce.Tick += (_, _) => { debounce.Stop(); Host.Capture.NotifyDevicesChanged(); };
        _messages = new HwndSource(new HwndSourceParameters("Switch2DiscordPresence.Mensajes") { Width = 0, Height = 0, WindowStyle = unchecked((int)0x80000000) });
        _messages.AddHook((nint _, int msg, nint w, nint _, ref bool _) =>
        {
            if (msg == DeviceChange && w == NodesChanged) { debounce.Stop(); debounce.Start(); }
            return 0;
        });
        SystemEvents.PowerModeChanged += (_, a) =>
        {
            if (a.Mode == PowerModes.Suspend) Host.Activity.OnSystemSleep();
            if (a.Mode == PowerModes.Resume) { Host.Activity.OnSystemWake(); Host.Capture.NotifyDevicesChanged(); }
        };
    }
}
