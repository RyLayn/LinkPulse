using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Viewer;

namespace Switch2Presence.App.Views;

/// <summary>Ver y oír la consola desde LinkPulse. Se conserva al cambiar de página: el sonido sigue mientras se mira otra cosa.</summary>
public partial class ConsolePage : UserControl, IPage
{
    private const uint Continuous = 0x80000000, SystemRequired = 1, DisplayRequired = 2;
    [LibraryImport("kernel32.dll")] private static partial uint SetThreadExecutionState(uint flags);

    private struct CursorPoint { public int X, Y; }
    [LibraryImport("user32.dll")] private static partial int GetCursorPos(out CursorPoint point);

    private sealed record Choice(string Id, string Name, bool Enabled = true) { public override string ToString() => Name; }

    private static readonly (string Name, Picture Value)[] Looks =
    [
        ("Original", new()), ("Viva", new(Contrast: 10, Saturation: 30)), ("Cine", new(Contrast: 14, Saturation: -8, Gamma: -8)), ("Nítida", new(Contrast: 6, Saturation: 12, Sharpness: 35))
    ];
    private readonly (string Name, int Min, Func<Picture, int> Get, Func<Picture, int, Picture> Set)[] _controls =
    [
        ("Brillo", -100, p => p.Brightness, (p, v) => p with { Brightness = v }),
        ("Contraste", -100, p => p.Contrast, (p, v) => p with { Contrast = v }),
        ("Saturación", -100, p => p.Saturation, (p, v) => p with { Saturation = v }),
        ("Gamma", -100, p => p.Gamma, (p, v) => p with { Gamma = v }),
        ("Tono", -100, p => p.Hue, (p, v) => p with { Hue = v }),
        ("Nitidez", 0, p => p.Sharpness, (p, v) => p with { Sharpness = v })
    ];
    private readonly List<(Slider Slider, TextBlock Value)> _sliders = [];
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private bool _filling, _full, _awake, _shut;
    private IReadOnlyList<VideoFormat>? _formats;
    /// <summary>Ajustes a la vista. Mientras no se elija, solo se enseñan si caben al lado de la imagen.</summary>
    private bool? _panel;
    private CursorPoint _cursor;
    private readonly PointerWatch _watch = new();
    private int _short;
    private bool _allFormats;
    private ViewerState _shown = (ViewerState)(-1);

    public ConsolePage()
    {
        InitializeComponent();
        Viewer.Changed += WatchPower;
        _filling = true;
        foreach (var (name, look) in Looks)
        {
            var chip = new RadioButton { Content = name, Style = (Style)FindResource("Chip"), GroupName = "aspecto", Tag = look };
            chip.SetResourceReference(BackgroundProperty, "Raised");
            chip.Checked += (_, _) => { if (!_filling) SetPicture(look); };
            Presets.Children.Add(chip);
        }
        foreach (var c in _controls)
        {
            var value = new TextBlock { Style = (Style)FindResource("Note"), VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Minimum = c.Min, Maximum = 100, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 1, ToolTip = "Doble clic para volver a cero" };
            AutomationProperties.SetName(slider, c.Name);
            slider.ValueChanged += (_, e) => { if (!_filling) SetPicture(c.Set(Settings.ViewerPicture, (int)e.NewValue)); };
            slider.PreviewMouseDoubleClick += (_, e) => { slider.Value = 0; e.Handled = true; };
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            DockPanel.SetDock(value, Dock.Right);
            row.Children.Add(value);
            row.Children.Add(new TextBlock { Text = c.Name, FontSize = 14 });
            Sliders.Children.Add(row);
            Sliders.Children.Add(slider);
            _sliders.Add((slider, value));
        }
        FillPicture();
        (RangeBox.SelectedIndex, MatrixBox.SelectedIndex) = ((int)Settings.ViewerRange, (int)Settings.ViewerMatrix);
        Volume.Value = BarVolume.Value = Settings.ViewerVolume;
        Delay.Value = Settings.ViewerAudioDelay;
        DelayText.Text = $"{Settings.ViewerAudioDelay} ms";
        _filling = false;
        // Los modos que la capturadora no da se ven, pero no se pueden elegir.
        var item = new Style(typeof(ComboBoxItem), TryFindResource(typeof(ComboBoxItem)) as Style);
        item.Setters.Add(new Setter(IsEnabledProperty, new System.Windows.Data.Binding(nameof(Choice.Enabled))));
        FormatBox.ItemContainerStyle = item;
        ShowVolume();
        // Escribir en disco en cada píxel del mando sería un derroche: se aplica al momento y se guarda al soltar.
        _save.Tick += (_, _) => { _save.Stop(); Host.Settings.Update(_ => { }); };
        _idle.Tick += (_, _) => WatchPointer();
        Video.Resized += () => Host.Viewer.Redraw();
        SizeChanged += (_, _) => Adapt();
        // Un desplegable siempre muestra lo que hay conectado en ese momento.
        OutputBox.DropDownOpened += (_, _) => FillAudio();
        InputBox.DropDownOpened += (_, _) => FillAudio();
        DeviceBox.DropDownOpened += (_, _) => _ = Run(FillDevicesAsync);
        Loaded += (_, _) => { FillAudio(); Refresh(); _ = Run(FillDevicesAsync); };
    }

    private static AppHost Host => App.Host;
    private static Core.Infrastructure.AppSettings Settings => Host.Settings.Current;
    private static ConsoleViewer Viewer => Host.Viewer;
    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    public void Refresh()
    {
        var state = Viewer.State;
        var open = state == ViewerState.Open;
        if (state != _shown)
        {
            _shown = state;
            Video.Visibility = open ? Visibility.Visible : Visibility.Hidden;
            Empty.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
            OpenButton.Visibility = state is ViewerState.Closed or ViewerState.Failed ? Visibility.Visible : Visibility.Collapsed;
            OpenButton.Content = state == ViewerState.Failed ? "Reintentar" : "Ver la consola";
            FullButton.IsEnabled = open;
            CloseButton.IsEnabled = state != ViewerState.Closed;
            if (IsLoaded) _ = Run(FillDevicesAsync);
            if (_full && state is ViewerState.Closed or ViewerState.Failed) SetFull(false);
        }
        // Al cambiar de dispositivo puede no verse el estado intermedio: se mira la lista, no el estado.
        if (!ReferenceEquals(_formats, Viewer.Formats)) FillFormats();
        EmptyTitle.Text = state switch { ViewerState.Opening => "Abriendo la capturadora…", ViewerState.Failed => "No se puede ver la consola", _ => "Juega sin abrir OBS" };
        EmptyNote.Text = state switch
        {
            ViewerState.Opening => "Suele tardar uno o dos segundos.",
            ViewerState.Failed => Viewer.Problem,
            _ => "Mira y escucha aquí la imagen de tu capturadora. Conéctala por USB y cierra OBS, porque solo puede usarla un programa a la vez."
        };
        Tick();
    }

    public void Tick()
    {
        var open = Viewer.State == ViewerState.Open;
        if (open)
        {
            var s = Viewer.Stats;
            var size = Viewer.Format is { } f ? $"{f.Width}×{f.Height} a {f.Fps:0} Hz" : "Vídeo";
            Status.Text = !Viewer.Receiving ? $"{size}. No llega imagen: comprueba que la consola esté encendida y en el dock, o prueba otra resolución."
                : $"{size}   {s.Fps:0} imágenes por segundo   LinkPulse añade {s.VideoMs:0.0} ms a la imagen" + (s.AudioMs > 0 ? $" y {s.AudioMs:0} ms al sonido" : "");
            Status.ToolTip = (s.Timed ? "Medido desde que la capturadora entrega la imagen hasta que se manda a la pantalla. " : "Medido desde que Windows entrega la imagen; esta capturadora no indica cuándo la tomó. ") + $"Formato: {Viewer.Format?.Name}, {Viewer.Detail}. La capturadora, el monitor y los altavoces añaden su propio retraso.";
            BarStatus.Text = $"{s.Fps:0} FPS";
            _short = Viewer.Receiving && Viewer.Format is { } want && s.Fps < want.Fps * 0.8 ? _short + 1 : 0;
            if (Viewer.Device is { IsCamera: true } camera) Status.Text = $"Estás viendo «{camera.DisplayName}», que parece una cámara. Elige tu capturadora en el desplegable de arriba.";
        }
        else Status.Text = "";
        Status.SetResourceReference(TextBlock.ForegroundProperty, open && Viewer.Device?.IsCamera == true ? "Warn" : "Muted");
        var refresh = open ? Video.RefreshRate : 0;
        FormatNote.Text = !open || Viewer.Format is not { } now ? "Con «más fluidez» se usan hasta 120 Hz si tu capturadora los da; con «más detalle», hasta 4K."
            : Viewer.Reduced ? $"Este equipo no puede con más: se usa {now.Width}×{now.Height} a {now.Fps:0} Hz."
            : _short >= 5 && ViewerFormats.Compressed(now, Viewer.Formats) is not null ? $"Solo llegan {Viewer.Stats.Fps:0} de {now.Fps:0} imágenes por segundo. Prueba el mismo modo con «comprimida»: suele ir más fluido."
            : _short >= 5 && Viewer.Stats is { Timed: true, VideoMs: > 40 } ? "Este equipo no llega a esta resolución y la imagen va con retraso. " + (PowerUse.Saver ? "Desactiva el ahorro de batería" : PowerUse.OnBattery ? "Conecta el cargador" : "Pon el modo de energía de Windows en «Mejor rendimiento»") + " o usa la automática."
            : refresh is > 0 and < 100 && now.Fps >= 100 ? $"Tu pantalla va a {refresh} Hz: verás {refresh} imágenes por segundo de las {now.Fps:0} que llegan."
            : now.Name == "P010" ? "HDR adaptado a una pantalla normal. Si los colores se ven raros, elige otra resolución."
            : ViewerFormats.Menu(Viewer.Formats).Any(m => m.Format is null) ? "Lo que aparece en gris no lo ofrece tu capturadora." + (ViewerFormats.Menu(Viewer.Formats)[0].Format is null ? " Si esperabas verlo, conéctala a un puerto USB 3." : "") : "";
        FormatNote.Visibility = FormatNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AudioNote.Text = !open ? "" : Viewer.AudioProblem ?? (Viewer.OutputIsBluetooth ? "Los auriculares Bluetooth retrasan el sonido por su cuenta. Con cable o altavoces irá a la par de la imagen." : Viewer.OutputName is { } n ? $"Suena por {n}." : "");
        AudioNote.Visibility = AudioNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AudioNote.SetResourceReference(TextBlock.ForegroundProperty, open && (Viewer.AudioProblem is not null || Viewer.OutputIsBluetooth) ? "Warn" : "Muted");
    }

    /// <summary>La pantalla no debe apagarse por estar jugando con el mando.</summary>
    /// <summary>Llega cada segundo con la consola abierta, también desde otra página. Sin imagen, la pantalla puede apagarse como siempre.</summary>
    private void WatchPower() => Dispatcher.BeginInvoke(() => KeepAwake(!_shut && Viewer.State == ViewerState.Open && Viewer.Receiving));

    private void KeepAwake(bool on)
    {
        if (on == _awake) return;
        _awake = on;
        SetThreadExecutionState(on ? Continuous | SystemRequired | DisplayRequired : Continuous);
    }

    private void Adapt()
    {
        var narrow = ActualWidth < 760;
        var panel = _panel ?? !narrow;
        Root.Margin = _full ? default : ActualWidth < 620 ? new Thickness(16, 14, 16, 12) : new Thickness(32, ActualHeight < 560 ? 16 : 28, 32, 16);
        Header.Visibility = Status.Visibility = _full ? Visibility.Collapsed : Visibility.Visible;
        SidePanel.Visibility = panel && !_full ? Visibility.Visible : Visibility.Collapsed;
        // Sin sitio al lado, los ajustes van debajo de la imagen.
        Grid.SetRow(SidePanel, narrow ? 3 : 1);
        Grid.SetColumn(SidePanel, narrow ? 0 : 1);
        Grid.SetColumnSpan(SidePanel, narrow ? 2 : 1);
        Grid.SetRowSpan(SidePanel, narrow ? 1 : 2);
        BelowRow.Height = narrow && panel && !_full ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        SidePanel.Width = narrow ? double.NaN : 300;
        SidePanel.Margin = narrow ? new Thickness(0, 10, 0, 0) : new Thickness(16, 0, 0, 0);
        Grid.SetColumnSpan(Screen, narrow ? 2 : 1);
        DockPanel.SetDock(Actions, narrow ? Dock.Bottom : Dock.Right);
        Actions.Margin = narrow ? new Thickness(0, 10, 0, 0) : default;
        // En ventana estrecha ocupa su propia línea y los botones caben juntos.
        DeviceBox.Width = ActualWidth < 620 ? Math.Max(200, ActualWidth - 40) : narrow ? 220 : 250;
        PlaceBar();
    }

    private async void OnOpen(object s, RoutedEventArgs e) => await Run(() => Viewer.OpenAsync(Video.Handle));
    private async void OnClose(object s, RoutedEventArgs e) => await Run(Viewer.CloseAsync);
    private static async Task Run(Func<Task> action)
    {
        try { await action(); }
        catch (Exception ex) { Core.Infrastructure.Log.Error("Visor", ex); }
    }

    private void OnPanel(object s, RoutedEventArgs e) { _panel = SidePanel.Visibility != Visibility.Visible; Adapt(); }

    // Dispositivo

    /// <summary>Muestra lo conectado sin abrirlo: no enciende ninguna cámara.</summary>
    private async Task FillDevicesAsync()
    {
        var devices = await Task.Run(Viewer.Devices);
        var current = Settings.CaptureDevicePath is { } path ? devices.FirstOrDefault(d => d.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) : null;
        current ??= CaptureEnumerator.Choose(devices, Settings.CaptureDevicePath);
        var seen = new Dictionary<string, int>();
        List<Choice> items = [.. devices.Select(d =>
        {
            var n = seen[d.DisplayName] = seen.GetValueOrDefault(d.DisplayName) + 1;
            return new Choice(d.Path, d.DisplayName + (n > 1 ? $" ({n})" : "") + (d.IsCaptureCard ? "" : d.IsCamera ? " (cámara)" : " (no parece una capturadora)"));
        })];
        items.Add(new(Automatic, devices.Count == 0 ? "Ningún dispositivo conectado" : "Buscar la capturadora"));
        _filling = true;
        try
        {
            if (!items.SequenceEqual(DeviceBox.Items.OfType<Choice>())) { DeviceBox.Items.Clear(); foreach (var i in items) DeviceBox.Items.Add(i); }
            DeviceBox.SelectedItem = current is not null ? items.First(i => i.Id == current.Path) : devices.Count == 0 ? items[0] : null;
        }
        finally { _filling = false; }
    }

    private const string Automatic = "";

    private async void OnDevice(object s, SelectionChangedEventArgs e)
    {
        if (_filling || DeviceBox.SelectedItem is not Choice c) return;
        await Run(async () =>
        {
            if (c.Id == Automatic) Host.Capture.SelectAutomatically();
            else if (await Task.Run(() => Viewer.Devices().FirstOrDefault(d => d.Path == c.Id)) is { } device) Host.Capture.Select(device);
            if (Viewer.State != ViewerState.Closed) await Viewer.RestartAsync();
            await FillDevicesAsync();
        });
    }

    // Sonido

    private void FillAudio()
    {
        _filling = true;
        try
        {
            Fill(OutputBox, new("", "Automática (la que use Windows)"), AudioDevices.Outputs(), Settings.ViewerOutput);
            Fill(InputBox, new("", "Automática (la de tu capturadora)"), AudioDevices.Inputs(), Settings.ViewerInput);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Core.Infrastructure.Log.Warn("Equipos de audio: " + ex.Message); }
        finally { _filling = false; }

        static void Fill(ComboBox box, Choice first, IReadOnlyList<AudioDevice> devices, string current)
        {
            List<Choice> items = [first, .. devices.Select(d => new Choice(d.Id, d.Name))];
            if (current.Length > 0 && items.All(i => i.Id != current)) items.Add(new(current, "La elegida (desconectada)"));
            if (!items.SequenceEqual(box.Items.OfType<Choice>())) { box.Items.Clear(); foreach (var i in items) box.Items.Add(i); }
            box.SelectedItem = items.First(i => i.Id == current);
        }
    }

    private async void OnOutput(object s, SelectionChangedEventArgs e)
    {
        if (_filling || OutputBox.SelectedItem is not Choice c) return;
        Host.Settings.Update(x => x.ViewerOutput = c.Id);
        await Run(Viewer.RestartAudioAsync);
    }

    private async void OnInput(object s, SelectionChangedEventArgs e)
    {
        if (_filling || InputBox.SelectedItem is not Choice c) return;
        Host.Settings.Update(x => x.ViewerInput = c.Id);
        await Run(Viewer.RestartAudioAsync);
    }

    private void OnVolume(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_filling || !IsInitialized) return;
        (Settings.ViewerVolume, Settings.ViewerMuted) = ((int)e.NewValue, false);
        Applied();
        ShowVolume();
    }

    private void OnDelay(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_filling || !IsInitialized) return;
        Settings.ViewerAudioDelay = (int)e.NewValue;
        DelayText.Text = $"{Settings.ViewerAudioDelay} ms";
        Applied();
    }

    private void OnDelayReset(object s, MouseButtonEventArgs e) { Delay.Value = 0; e.Handled = true; }

    private void OnMute(object s, RoutedEventArgs e) => Mute();
    private void Mute() { Settings.ViewerMuted = !Settings.ViewerMuted; Applied(); ShowVolume(); }

    private void ShowVolume()
    {
        _filling = true;
        Volume.Value = BarVolume.Value = Settings.ViewerVolume;
        _filling = false;
        VolumeText.Text = Settings.ViewerMuted ? "0 %" : $"{Settings.ViewerVolume} %";
        MuteButton.Content = BarMute.Content = Settings.ViewerMuted || Settings.ViewerVolume == 0 ? "\uE74F" : "\uE767";
        var name = Settings.ViewerMuted ? "Activar el sonido" : "Silenciar";
        foreach (var b in new[] { MuteButton, BarMute }) { AutomationProperties.SetName(b, name); b.ToolTip = name + " (M)"; }
    }

    // Imagen

    private void SetPicture(Picture p) { Settings.ViewerPicture = p.Clean(); Applied(); FillPicture(); }

    private void FillPicture()
    {
        var was = _filling;
        _filling = true;
        var p = Settings.ViewerPicture;
        for (var i = 0; i < _sliders.Count; i++) { var v = _controls[i].Get(p); _sliders[i].Slider.Value = v; _sliders[i].Value.Text = v > 0 && _controls[i].Min < 0 ? $"+{v}" : v.ToString(); }
        foreach (RadioButton chip in Presets.Children) chip.IsChecked = p.Equals(chip.Tag);
        _filling = was;
    }

    private void Applied() { Viewer.Apply(); _save.Stop(); _save.Start(); }

    private void OnRange(object s, SelectionChangedEventArgs e)
    {
        if (_filling) return;
        (Settings.ViewerRange, Settings.ViewerMatrix) = ((ColorRange)RangeBox.SelectedIndex, (ColorMatrix)MatrixBox.SelectedIndex);
        Applied();
    }

    private void FillFormats()
    {
        _filling = true;
        FormatBox.Items.Clear();
        FormatBox.Items.Add(new Choice("", "Automática: más fluidez"));
        FormatBox.Items.Add(new Choice(ViewerFormats.Detail, "Automática: más detalle"));
        if (Viewer.Formats.Count > 0)
            {
            var menu = ViewerFormats.Menu(Viewer.Formats);
            foreach (var (name, f, main) in menu)
            {
                // Las capturadoras ofrecen decenas de variantes: solo se enseñan si se piden, además de la que esté en uso.
                if (f is null) FormatBox.Items.Add(new Choice("", name + ": tu capturadora no lo da", false));
                else if (main || _allFormats || ViewerFormats.Key(f) == Settings.ViewerFormat) FormatBox.Items.Add(new Choice(ViewerFormats.Key(f), name));
            }
            if (!_allFormats && menu.Any(m => !m.Main)) FormatBox.Items.Add(new Choice(More, "Ver todos los formatos…"));
        }
        _formats = Viewer.Formats;
        FormatBox.SelectedItem = FormatBox.Items.OfType<Choice>().FirstOrDefault(c => c.Id == Settings.ViewerFormat) ?? FormatBox.Items[0];
        FormatBox.IsEnabled = Viewer.Formats.Count > 0;
        _filling = false;
    }

    private const string More = "más";

    private async void OnFormat(object s, SelectionChangedEventArgs e)
    {
        if (_filling || FormatBox.SelectedItem is not Choice c) return;
        if (c.Id == More)
        {
            _allFormats = true;
            FillFormats();
            _ = Dispatcher.BeginInvoke(() => FormatBox.IsDropDownOpen = true);
            return;
        }
        Host.Settings.Update(x => x.ViewerFormat = c.Id);
        await Run(Viewer.RestartAsync);
    }

    // Pantalla completa

    private void OnFull(object s, RoutedEventArgs e) => SetFull(!_full);
    private void OnScreenClick(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2 && Viewer.State == ViewerState.Open) SetFull(!_full); }

    /// <returns>True si la tecla era para esta página.</returns>
    public bool Key(Key key)
    {
        if (key == System.Windows.Input.Key.F11 && (_full || Viewer.State == ViewerState.Open)) SetFull(!_full);
        else if (key == System.Windows.Input.Key.Escape && _full) SetFull(false);
        else if (key == System.Windows.Input.Key.M && Viewer.State == ViewerState.Open && Keyboard.FocusedElement is not ComboBox and not ComboBoxItem) Mute();
        else return false;
        return true;
    }

    public void LeaveFull() { if (_full) SetFull(false); }

    private void SetFull(bool on)
    {
        if (on == _full || Main is not { } window) return;
        _full = on;
        _idle.Stop();
        Bar.IsOpen = false;
        Mouse.OverrideCursor = null;
        window.SetFullScreen(on);
        Adapt();
        window.Deactivated -= OnAway;
        if (on) window.Deactivated += OnAway;
        if (!on) return;
        var p = Cursor();
        _watch.Enter(p.X, p.Y, Environment.TickCount64);
        Bar.IsOpen = true;
        PlaceBar();
        _idle.Start();
    }

    /// <summary>Si Windows no lo dice, por ejemplo mientras pide permisos de administrador, vale el último sitio conocido.</summary>
    private new CursorPoint Cursor() { if (GetCursorPos(out var p) != 0) _cursor = p; return _cursor; }

    /// <summary>Se mira dónde está el puntero en vez de esperar avisos: al abrir o cerrar la barra, Windows manda movimientos que nadie hizo.</summary>
    private void WatchPointer()
    {
        if (!_full) return;
        if (Main is not { IsActive: true }) { OnAway(null, EventArgs.Empty); return; }
        var p = Cursor();
        var at = Screen.PointFromScreen(new Point(p.X, p.Y));
        _watch.Step(p.X, p.Y, at.X >= 0 && at.X <= Screen.ActualWidth && at.Y is >= 0 and <= 60, Mouse.LeftButton == MouseButtonState.Pressed, Environment.TickCount64);
        if (Bar.IsOpen != _watch.Bar) { Bar.IsOpen = _watch.Bar; PlaceBar(); }
        Mouse.OverrideCursor = _watch.Pointer ? null : Cursors.None;
    }

    /// <summary>Al cambiar de programa, la barra no debe quedarse encima.</summary>
    private void OnAway(object? s, EventArgs e) { Bar.IsOpen = false; Mouse.OverrideCursor = null; }

    private void PlaceBar()
    {
        if (!Bar.IsOpen) return;
        var b = (FrameworkElement)Bar.Child;
        b.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        (Bar.HorizontalOffset, Bar.VerticalOffset) = ((Screen.ActualWidth - b.DesiredSize.Width) / 2, 0);
    }

    /// <summary>La ventana se cierra: la capturadora queda libre.</summary>
    public void Shut()
    {
        LeaveFull();
        _shut = true;
        Viewer.Changed -= WatchPower;
        KeepAwake(false);
        if (_save.IsEnabled) { _save.Stop(); Host.Settings.Update(_ => { }); }
        _ = Run(Viewer.CloseAsync);
    }
}
