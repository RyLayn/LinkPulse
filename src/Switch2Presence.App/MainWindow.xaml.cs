using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Switch2Presence.App.Views;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App;

/// <summary>Página que se refresca con los avisos del núcleo y, si lo necesita, cada segundo.</summary>
public interface IPage { void Refresh(); void Tick(); }

public partial class MainWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private LibraryPage? _library;
    private bool _refreshQueued;
    private long _navigatedAt;
    private int _beat;
    private bool _rail;
    private ConsolePage? _console;
    private readonly CaptionButtons _buttons;
    /// <summary>Estado de la ventana antes de la pantalla completa; null si no lo está.</summary>
    private WindowState? _before;

    public MainWindow()
    {
        InitializeComponent();
        Localize.Apply(this);
        var h = App.Host;
        Grid.SetColumnSpan(_buttons = new CaptionButtons(this), 2);
        Whole.Children.Add(_buttons);
        Place(h.Settings.Current.Window);
        if (h.Settings.Current.WindowMaximized) WindowState = WindowState.Maximized;
        SizeChanged += (_, _) => Adapt();
        Closing += (_, _) => { (Page.Content as SettingsPage)?.Commit(); _console?.Shut(); SavePlace(); };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplay;
        h.Discord.Changed += QueueRefresh;
        h.Activity.Changed += QueueRefresh;
        h.Personal.Changed += OnPersonal;
        h.Capture.Changed += QueueRefresh;
        h.Viewer.Changed += QueueRefresh;
        h.UpdateChanged += QueueRefresh;
        h.Library.Changed += OnLibraryChanged;
        h.Library.FavoritesChanged += OnLibraryChanged;
        ThemeManager.Changed += OnTheme;
        _timer.Tick += (_, _) => Tick();
        // El reloj solo corre con la ventana a la vista.
        StateChanged += (_, _) => { if (WindowState == WindowState.Minimized) _timer.Stop(); else { _timer.Start(); Tick(); } };
        Closed += (_, _) =>
        {
            _timer.Stop();
            Controls.CoverLoader.Release();
            h.Discord.Changed -= QueueRefresh;
            h.Activity.Changed -= QueueRefresh;
            h.Personal.Changed -= OnPersonal;
            h.Capture.Changed -= QueueRefresh;
            h.Viewer.Changed -= QueueRefresh;
            h.UpdateChanged -= QueueRefresh;
            h.Library.Changed -= OnLibraryChanged;
            h.Library.FavoritesChanged -= OnLibraryChanged;
            ThemeManager.Changed -= OnTheme;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplay;
        };
        // Con doble clic en un juego, el segundo clic caería sobre "DETENER ACTIVIDAD" de la página recién abierta.
        PreviewMouseLeftButtonDown += (_, e) => e.Handled = Environment.TickCount64 - _navigatedAt < System.Windows.Forms.SystemInformation.DoubleClickTime;
        PreviewKeyDown += OnKey;
        _timer.Start();
        NavHome.IsChecked = true;
        Loaded += (_, _) => MoveMark();
        OnTheme();
    }

    /// <summary>Ctrl+1 a Ctrl+5 cambian de página y Ctrl+F busca un juego.</summary>
    private void OnKey(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.KeyboardDevice.Modifiers == System.Windows.Input.ModifierKeys.None && Page.Content is ConsolePage console) { if (!e.IsRepeat) e.Handled = console.Key(e.Key); return; }
        if (e.KeyboardDevice.Modifiers != System.Windows.Input.ModifierKeys.Control) return;
        var page = e.Key switch
        {
            System.Windows.Input.Key.D1 or System.Windows.Input.Key.NumPad1 => NavHome,
            System.Windows.Input.Key.D2 or System.Windows.Input.Key.NumPad2 or System.Windows.Input.Key.F => NavLibrary,
            System.Windows.Input.Key.D3 or System.Windows.Input.Key.NumPad3 => NavHistory,
            System.Windows.Input.Key.D4 or System.Windows.Input.Key.NumPad4 => NavConsole,
            System.Windows.Input.Key.D5 or System.Windows.Input.Key.NumPad5 => NavSettings,
            _ => null
        };
        if (page is null) return;
        _console?.LeaveFull();
        page.IsChecked = true;
        if (e.Key == System.Windows.Input.Key.F) _library?.FocusSearch();
        e.Handled = true;
    }

    private void Place(Area? saved)
    {
        // Windows da los monitores en píxeles; WPF mide en unidades del monitor principal.
        var primary = System.Windows.Forms.Screen.PrimaryScreen!;
        var scale = primary.Bounds.Width / SystemParameters.PrimaryScreenWidth;
        var screens = System.Windows.Forms.Screen.AllScreens.OrderByDescending(s => s.Primary)
            .Select(s => new Area(s.WorkingArea.X / scale, s.WorkingArea.Y / scale, s.WorkingArea.Width / scale, s.WorkingArea.Height / scale)).ToList();
        (Left, Top, Width, Height) = WindowFit.Place(saved, screens, 1180, 780);
    }

    private void SavePlace()
    {
        var b = RestoreBounds;
        if (b.IsEmpty) return;
        var spot = WindowState == WindowState.Normal ? MiniWindow.Spot(this) : new Area(b.X, b.Y, b.Width, b.Height);
        App.Host.Settings.Update(s => (s.Window, s.WindowMaximized) = (spot, WindowState == WindowState.Maximized));
    }

    /// <summary>Al cambiar de resolución o quitar un monitor, la ventana no debe quedar fuera ni ser mayor que la pantalla.</summary>
    private void OnDisplay(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        if (WindowState == WindowState.Normal && _before is null) Place(MiniWindow.Spot(this));
    });

    /// <summary>En ventanas estrechas la barra lateral se queda en los iconos.</summary>
    private void Adapt()
    {
        if (_before is not null || ActualWidth == 0) return;
        var zoom = ThemeManager.Zoom;
        var rail = ActualWidth < 900 * zoom;
        NowPanel.Tag = ActualHeight < 470 * zoom;
        if (rail != _rail || zoom != _zoom)
        {
            (_rail, _zoom) = (rail, zoom);
            Side.LayoutTransform = zoom == 1 ? null : new System.Windows.Media.ScaleTransform(zoom, zoom);
            Magnify();
            SideColumn.Width = new GridLength(Rail);
            Side.Margin = rail ? new Thickness(8, 14, 8, 14) : new Thickness(14, 18, 14, 18);
            Brand.Margin = rail ? new Thickness(3, 0, 0, 14) : new Thickness(6, 0, 0, 22);
            Logo.Width = Logo.Height = rail ? 42 : 46;
            BrandText.Visibility = AuthorText.Visibility = NowState.Visibility = NowTitle.Visibility = NowTime.Visibility = rail ? Visibility.Collapsed : Visibility.Visible;
            AuthorIcon.Visibility = rail ? Visibility.Visible : Visibility.Collapsed;
            NowPanel.Margin = rail ? new Thickness(19, 0, 0, 6) : default;
            foreach (var b in Nav.Children.OfType<System.Windows.Controls.RadioButton>())
            {
                var name = AutomationProperties.GetName(b);
                b.Content = rail ? null : name;
                b.ToolTip = rail ? name : null;
                b.Padding = rail ? new Thickness(15, 10, 0, 10) : new Thickness(12, 10, 12, 10);
            }
            Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, MoveMark);
        }
        ShowNow();
    }

    private double _zoom = 1;
    private double Rail => (_rail ? 64 : 220) * _zoom;
    /// <summary>Amplía la página según el tamaño de texto. La consola no: su imagen se coloca por píxeles.</summary>
    private void Magnify()
    {
        if (Page.Content is FrameworkElement page && page is not ConsolePage) page.LayoutTransform = _zoom == 1 ? System.Windows.Media.Transform.Identity : new System.Windows.Media.ScaleTransform(_zoom, _zoom);
    }

    /// <summary>Solo la consola, sin barra lateral ni bordes, en el monitor donde esté la ventana.</summary>
    public void SetFullScreen(bool on)
    {
        if (on == _before is not null) return;
        if (on)
        {
            _before = WindowState;
            SideBar.Visibility = Backdrop.Visibility = TitleFade.Visibility = Visibility.Collapsed;
            SideColumn.Width = TitleRow.Height = new GridLength(0);
            _buttons.Frame(false);
            // Ya maximizada, Windows no recalcula el tamaño y dejaría ver la barra de tareas.
            WindowState = WindowState.Normal;
            (WindowStyle, ResizeMode) = (WindowStyle.None, ResizeMode.NoResize);
            WindowState = WindowState.Maximized;
        }
        else
        {
            var state = _before!.Value;
            _before = null;
            WindowState = WindowState.Normal;
            (WindowStyle, ResizeMode) = (WindowStyle.SingleBorderWindow, ResizeMode.CanResize);
            _buttons.Frame(true);
            TitleRow.Height = new GridLength(CaptionButtons.BarHeight);
            WindowState = state;
            SideBar.Visibility = TitleFade.Visibility = Visibility.Visible;
            SideColumn.Width = new GridLength(Rail);
            OnTheme();
            Adapt();
        }
    }

    private void ShowNow()
    {
        var a = App.Host.Activity;
        NowPanel.Visibility = a.Game is null || a.Status == ActivityStatus.Stopped || NowPanel.Tag is true ? Visibility.Collapsed : Visibility.Visible;
        NowState.Text = a.Status == ActivityStatus.Paused ? Tr("En pausa") : Tr("Jugando ahora");
        NowPanel.ToolTip = _rail ? $"{NowState.Text}: {a.Game?.Title}" : null;
    }

    /// <summary>Fondo según el ajuste. La portada va muy tenue para que el texto siga siendo legible.</summary>
    private void OnTheme()
    {
        var style = App.Host.Settings.Current.Backdrop;
        Backdrop.Visibility = style == BackdropStyle.Plain ? Visibility.Collapsed : Visibility.Visible;
        var cover = style == BackdropStyle.Cover ? ThemeManager.TinyCover : null;
        if (!ReferenceEquals(BackCover.Source, cover)) { BackCover.Source = cover; Motion.Fade(Backdrop, 0.2, 500); }
        Adapt();
        BackCover.Opacity = ThemeManager.Palette.IsLight ? 0.13 : 0.18;
        QueueRefresh();
    }

    private void MoveMark()
    {
        if (Nav.Children.OfType<System.Windows.Controls.RadioButton>().FirstOrDefault(b => b.IsChecked == true) is { ActualHeight: > 0 } b)
            Motion.SlideTo(NavMark, b.TranslatePoint(new Point(0, (b.ActualHeight - NavMark.Height) / 2), Nav).Y);
    }

    private void OpenAuthor(object s, RoutedEventArgs e) => OpenAuthor();
    public static void OpenAuthor() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://github.com/RyLayn") { UseShellExecute = true });

    public static void OpenReleases() => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Core.Infrastructure.UpdateCheck.Page) { UseShellExecute = true });

    public void OpenLibrary() => NavLibrary.IsChecked = true;
    public void OpenLibrary(Core.Library.LibraryFilter filter) { OpenLibrary(); _library?.Choose(filter); }
    public void OpenList(string id) { OpenLibrary(); _library?.ChooseList(id); }
    public void OpenPending() { NavHistory.IsChecked = true; (Page.Content as HistoryPage)?.Choose(CardState.Pending); }
    public void OpenConsole() => NavConsole.IsChecked = true;
    public void OpenSettings() => NavSettings.IsChecked = true;
    public void OpenHome() => NavHome.IsChecked = true;

    private void Navigate(object sender, RoutedEventArgs e)
    {
        _navigatedAt = Environment.TickCount64;
        (Page.Content as SettingsPage)?.Commit(); // Con los atajos de teclado, lo que se está escribiendo no pierde el foco a tiempo.
        Page.Content = sender == NavLibrary ? _library ??= new LibraryPage() : sender == NavHistory ? new HistoryPage() : sender == NavConsole ? _console ??= new ConsolePage() : sender == NavSettings ? new SettingsPage() : new HomePage();
        Magnify();
        Refresh();
        Motion.Enter((FrameworkElement)Page.Content);
        MoveMark();
    }

    private void OnLibraryChanged() => Dispatcher.BeginInvoke(() => { _library?.Reload(); Refresh(); });

    private void OnPersonal() => Dispatcher.BeginInvoke(() => { _library?.ReloadPersonal(); Refresh(); });

    /// <summary>Vuelve a crear la página de ajustes: cambiaron todos a la vez, por ejemplo al elegir un tema guardado.</summary>
    public void ReopenSettings() { if (Page.Content is SettingsPage) Navigate(NavSettings, new RoutedEventArgs()); }

    private void QueueRefresh()
    {
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(() => { _refreshQueued = false; Refresh(); });
    }

    private void Refresh()
    {
        var a = App.Host.Activity;
        ShowNow();
        NowDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, a.Status == ActivityStatus.Paused ? "Warn" : "Good");
        NowTitle.Text = a.Game?.Title;
        (Page.Content as IPage)?.Refresh();
        Tick();
    }

    private void Tick()
    {
        NowTime.Text = PlayClock.Format(App.Host.Activity.Elapsed);
        if (IsActive && App.Host.Activity.Status == ActivityStatus.Playing && ++_beat % 2 == 0) Motion.Beat(NowRing);
        (Page.Content as IPage)?.Tick();
    }
}
