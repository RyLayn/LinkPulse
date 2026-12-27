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
        (Tr("Brillo"), -100, p => p.Brightness, (p, v) => p with { Brightness = v }),
        (Tr("Contraste"), -100, p => p.Contrast, (p, v) => p with { Contrast = v }),
        (Tr("Saturación"), -100, p => p.Saturation, (p, v) => p with { Saturation = v }),
        (Tr("Gamma"), -100, p => p.Gamma, (p, v) => p with { Gamma = v }),
        (Tr("Tono"), -100, p => p.Hue, (p, v) => p with { Hue = v }),
        (Tr("Nitidez"), 0, p => p.Sharpness, (p, v) => p with { Sharpness = v })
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
    /// <summary>Desde cuándo llegan menos imágenes de las debidas; 0 si van bien.</summary>
    private long _short;
    private bool Short => _short > 0 && Environment.TickCount64 - _short > 5000;
    private bool _allFormats;
    private (ViewerState, bool) _shown = ((ViewerState)(-1), false);
    private MiniWindow? _mini;
    private MainWindow? _home;
    private readonly System.Windows.Threading.DispatcherTimer _miniWatch = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int _closed;
    private bool _saving;

    public ConsolePage()
    {
        InitializeComponent();
        Localize.Apply(this);
        Viewer.Changed += WatchPower;
        _filling = true;
        foreach (var (name, look) in Looks)
        {
            var chip = new RadioButton { Content = Tr(name), Style = (Style)FindResource("Chip"), GroupName = "aspecto", Tag = look };
            chip.SetResourceReference(BackgroundProperty, "Raised");
            chip.Checked += (_, _) => { if (!_filling) SetPicture(look); };
            Presets.Children.Add(chip);
        }
        foreach (var c in _controls)
        {
            var value = new TextBlock { Style = (Style)FindResource("Note"), VerticalAlignment = VerticalAlignment.Center };
            var slider = new Slider { Minimum = c.Min, Maximum = 100, SmallChange = 1, LargeChange = 10, IsSnapToTickEnabled = true, TickFrequency = 1, ToolTip = Tr("Doble clic para volver a cero") };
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
        foreach (var (text, seconds) in new[] { ("15 s", 15), ("30 s", 30), ("1 min", 60), ("2 min", 120) })
        {
            var chip = new RadioButton { Content = text, Style = (Style)FindResource("Chip"), GroupName = "clip", IsChecked = Settings.ClipSeconds == seconds };
            chip.SetResourceReference(BackgroundProperty, "Raised");
            chip.Checked += (_, _) => { if (_filling) return; Host.Settings.Update(x => x.ClipSeconds = seconds); _ = Run(Viewer.ApplyClipsAsync); };
            ClipLengths.Children.Add(chip);
        }
        ClipsOn.IsChecked = Settings.ClipsEnabled;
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
        _miniWatch.Tick += (_, _) => WatchMini();
        _idle.Tick += (_, _) => WatchPointer();
        Video.Resized += () => Host.Viewer.Redraw();
        SizeChanged += (_, _) => Adapt();
        // Un desplegable siempre muestra lo que hay conectado en ese momento.
        OutputBox.DropDownOpened += (_, _) => _ = Run(FillAudioAsync);
        InputBox.DropDownOpened += (_, _) => _ = Run(FillAudioAsync);
        DeviceBox.DropDownOpened += (_, _) => _ = Run(FillDevicesAsync);
        Loaded += (_, _) => { _ = Run(FillAudioAsync); Refresh(); _ = Run(FillDevicesAsync); };
    }

    private static AppHost Host => App.Host;
    private static Core.Infrastructure.AppSettings Settings => Host.Settings.Current;
    private static ConsoleViewer Viewer => Host.Viewer;
    private MainWindow? Main => Window.GetWindow(this) as MainWindow;

    public void Refresh()
    {
        var state = Viewer.State;
        var open = state == ViewerState.Open;
        if ((state, _mini is not null) is var shown && shown != _shown)
        {
            _shown = shown;
            Video.Visibility = open ? Visibility.Visible : Visibility.Hidden;
            Empty.Visibility = open && _mini is null ? Visibility.Collapsed : Visibility.Visible;
            OpenButton.Visibility = _mini is not null || state is ViewerState.Closed or ViewerState.Failed ? Visibility.Visible : Visibility.Collapsed;
            OpenButton.Content = _mini is not null ? Tr("Traerla aquí") : state == ViewerState.Failed ? Tr("Reintentar") : Tr("Ver la consola");
            FullButton.IsEnabled = PhotoButton.IsEnabled = MiniButton.IsEnabled = open;
            CloseButton.IsEnabled = state != ViewerState.Closed;
            if (IsLoaded) _ = Run(FillDevicesAsync);
            if (state == ViewerState.Closed || state == ViewerState.Failed && !Viewer.Retrying) SetFull(false); // Un corte breve no saca de la pantalla completa.
        }
        // Al cambiar de dispositivo puede no verse el estado intermedio: se mira la lista, no el estado.
        if (!ReferenceEquals(_formats, Viewer.Formats)) FillFormats();
        EmptyTitle.Text = _mini is not null ? Tr("La consola está en la mini ventana") : state switch { ViewerState.Opening => Tr("Abriendo la capturadora…"), ViewerState.Failed => Tr("No se puede ver la consola"), _ => Tr("Juega sin abrir OBS") };
        EmptyNote.Text = _mini is not null ? Tr("Se queda encima de lo demás. Arrástrala por la imagen y agrándala por los bordes; con doble clic vuelve aquí.") : state switch
        {
            ViewerState.Opening => Tr("Suele tardar uno o dos segundos."),
            ViewerState.Failed => Viewer.Problem,
            _ => Tr("Mira y escucha aquí la imagen de tu capturadora. Conéctala por USB y cierra OBS, porque solo puede usarla un programa a la vez.")
        };
        Tick();
    }

    public void Tick()
    {
        var open = Viewer.State == ViewerState.Open;
        if (open)
        {
            var s = Viewer.Stats;
            var size = Viewer.Format is { } f ? Tf($"{f.Width}×{f.Height} a {f.Fps:0} Hz") : Tr("Vídeo");
            Status.Text = !Viewer.Receiving ? Tf($"{size}. No llega imagen: comprueba que la consola esté encendida y en el dock, o prueba otra resolución.")
                : Tf($"{size}   {s.Fps:0} imágenes por segundo   LinkPulse añade {s.VideoMs:0.0} ms a la imagen") + (s.AudioMs > 0 ? Tf($" y {s.AudioMs:0} ms al sonido") : "");
            Status.ToolTip = (s.Timed ? Tr("Medido desde que la capturadora entrega la imagen hasta que se manda a la pantalla. ") : Tr("Medido desde que Windows entrega la imagen; esta capturadora no indica cuándo la tomó. ")) + Tf($"Formato: {Viewer.Format?.Name}, {Viewer.Detail}. La capturadora, el monitor y los altavoces añaden su propio retraso.");
            BarStatus.Text = $"{s.Fps:0} FPS";
            _short = Viewer.Receiving && Viewer.Format is { } want && s.Fps < want.Fps * 0.8 ? _short > 0 ? _short : Environment.TickCount64 : 0;
            if (Viewer.Device is { IsCamera: true } camera) Status.Text = Tf($"Estás viendo «{camera.DisplayName}», que parece una cámara. Elige tu capturadora en el desplegable de arriba.");
        }
        else Status.Text = "";
        Status.SetResourceReference(TextBlock.ForegroundProperty, open && Viewer.Device?.IsCamera == true ? "Warn" : "Muted");
        var refresh = open ? Video.RefreshRate : 0;
        FormatNote.Text = !open || Viewer.Format is not { } now ? Tr("Con «más fluidez» se usan hasta 120 Hz si tu capturadora los da; con «más detalle», hasta 4K.")
            : Viewer.Reduced ? Tf($"Este equipo no puede con más: se usa {now.Width}×{now.Height} a {now.Fps:0} Hz.")
            : Short && ViewerFormats.Compressed(now, Viewer.Formats) is not null ? Tf($"Solo llegan {Viewer.Stats.Fps:0} de {now.Fps:0} imágenes por segundo. Prueba el mismo modo con «comprimida»: suele ir más fluido.")
            : Short && Viewer.Stats is { Timed: true, VideoMs: > 40 } ? Tr("Este equipo no llega a esta resolución y la imagen va con retraso. ") + (PowerUse.Saver ? Tr("Desactiva el ahorro de batería") : PowerUse.OnBattery ? Tr("Conecta el cargador") : Tr("Pon el modo de energía de Windows en «Mejor rendimiento»")) + Tr(" o usa la automática.")
            : refresh is > 0 and < 100 && now.Fps >= 100 ? Tf($"Tu pantalla va a {refresh} Hz: verás {refresh} imágenes por segundo de las {now.Fps:0} que llegan.")
            : now.Name == "P010" ? Viewer.Hdr ? Tr("HDR adaptado a una pantalla normal.") : Tr("Color de 10 bits. Si juegas en HDR y la imagen se ve apagada, elige «HDR10» en Norma de color.")
            : ViewerFormats.Menu(Viewer.Formats).Any(m => m.Format is null) ? Tr("Lo que aparece en gris no lo ofrece tu capturadora.") + (ViewerFormats.Menu(Viewer.Formats)[0].Format is null ? Tr(" Si esperabas verlo, conéctala a un puerto USB 3.") : "") : "";
        FormatNote.Visibility = FormatNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        var clips = Settings.ClipsEnabled;
        ClipButton.Visibility = BarClip.Visibility = clips ? Visibility.Visible : Visibility.Collapsed;
        ClipButton.IsEnabled = BarClip.IsEnabled = open && Viewer.ClipsReady && !_saving;
        ClipLengths.Visibility = clips ? Visibility.Visible : Visibility.Collapsed;
        ClipNote.Text = !clips ? Tr("Guarda en un vídeo lo que acaba de pasar, con un botón o la tecla C. Actívalo antes de jugar.")
            : Viewer.ClipsFailed ? Tr("Este equipo no pudo comprimir el vídeo. Las fotos sí funcionan.") : Tr("Los últimos segundos se tienen en memoria mientras ves la consola. Solo van al disco si los guardas.");
        ClipNote.SetResourceReference(TextBlock.ForegroundProperty, clips && Viewer.ClipsFailed ? "Warn" : "Muted");
        AudioNote.Text = !open ? "" : Viewer.AudioProblem ?? (Viewer.OutputIsBluetooth ? Tr("Los auriculares Bluetooth retrasan el sonido por su cuenta. Con cable o altavoces irá a la par de la imagen.") : Viewer.OutputName is { } n ? Tf($"Suena por {n}.") : "");
        AudioNote.Visibility = AudioNote.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AudioNote.SetResourceReference(TextBlock.ForegroundProperty, open && (Viewer.AudioProblem is not null || Viewer.OutputIsBluetooth) ? "Warn" : "Muted");
    }

    /// <summary>La pantalla no debe apagarse por estar jugando con el mando. Llega cada segundo con la consola abierta, también desde otra página. Sin imagen, la pantalla puede apagarse como siempre.</summary>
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

    private async void OnOpen(object s, RoutedEventArgs e) { if (_mini is not null) Back(); else await Run(() => Viewer.OpenAsync(Video.Handle)); }
    private async void OnClose(object s, RoutedEventArgs e) { LeaveMini(); await Run(Viewer.CloseAsync); }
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
            return new Choice(d.Path, d.DisplayName + (n > 1 ? $" ({n})" : "") + (d.IsCaptureCard ? "" : d.IsCamera ? Tr(" (cámara)") : Tr(" (no parece una capturadora)")));
        })];
        items.Add(new(Automatic, devices.Count == 0 ? Tr("Ningún dispositivo conectado") : Tr("Automático: tu capturadora")));
        _filling = true;
        try
        {
            if (!items.SequenceEqual(DeviceBox.Items.OfType<Choice>())) { DeviceBox.Items.Clear(); foreach (var i in items) DeviceBox.Items.Add(i); }
            DeviceBox.SelectedItem = current is not null ? items.First(i => i.Id == current.Path) : items[^1];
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

    private async Task FillAudioAsync()
    {
        IReadOnlyList<AudioDevice> outputs = [], inputs = [];
        // Preguntar a Windows puede tardar, sobre todo con Bluetooth.
        try { (outputs, inputs) = await Task.Run(() => (AudioDevices.Outputs(), AudioDevices.Inputs())); }
        catch (Exception ex) when (ex is COMException or InvalidCastException) { Core.Infrastructure.Log.Warn("Equipos de audio: " + ex.Message); }
        _filling = true;
        try
        {
            Fill(OutputBox, new("", Tr("Automática (la que use Windows)")), outputs, Settings.ViewerOutput);
            Fill(InputBox, new("", Tr("Automática (la de tu capturadora)")), inputs, Settings.ViewerInput);
        }
        finally { _filling = false; }

        static void Fill(ComboBox box, Choice first, IReadOnlyList<AudioDevice> devices, string current)
        {
            List<Choice> items = [first, .. devices.Select(d => new Choice(d.Id, d.Name))];
            if (current.Length > 0 && items.All(i => i.Id != current)) items.Add(new(current, Tr("La elegida (desconectada)")));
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
        var name = Settings.ViewerMuted ? Tr("Activar el sonido") : Tr("Silenciar");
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
        FormatBox.Items.Add(new Choice("", Tr("Automática: más fluidez")));
        FormatBox.Items.Add(new Choice(ViewerFormats.Detail, Tr("Automática: más detalle")));
        if (Viewer.Formats.Count > 0)
            {
            var menu = ViewerFormats.Menu(Viewer.Formats);
            foreach (var (name, f, main) in menu)
            {
                // Las capturadoras ofrecen decenas de variantes: solo se enseñan si se piden, además de la que esté en uso.
                if (f is null) FormatBox.Items.Add(new Choice("", name + Tr(": tu capturadora no lo da"), false));
                else if (main || _allFormats || ViewerFormats.Key(f) == Settings.ViewerFormat) FormatBox.Items.Add(new Choice(ViewerFormats.Key(f), name));
            }
            if (!_allFormats && menu.Any(m => !m.Main)) FormatBox.Items.Add(new Choice(More, Tr("Ver todos los formatos…")));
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

    // Fotos y clips

    private void OnPhoto(object s, RoutedEventArgs e) => _ = Run(PhotoAsync);
    private void OnClip(object s, RoutedEventArgs e) => _ = Run(ClipAsync);
    private Window? Near => (Window?)_mini ?? Main;

    /// <summary>La carpeta es la del juego publicado en ese momento.</summary>
    private static string NextFile(string extension) => CapturePath.Next(Host.CapturesFolder, Host.Activity.Status == Core.Sessions.ActivityStatus.Stopped ? null : Host.Activity.Game?.Title, DateTime.Now, extension);

    private async Task PhotoAsync()
    {
        if (Viewer.State != ViewerState.Open || _saving) return;
        _saving = true;
        try
        {
            var shot = await Viewer.ShotAsync();
            var file = await Task.Run(() =>
            {
                var path = NextFile(".png");
                var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(shot.Width, shot.Height, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, shot.Pixels, shot.Width * 4)));
                var part = path + ".part"; // Con el disco lleno no debe quedar una foto a medias.
                try
                {
                    using (var to = System.IO.File.Create(part)) png.Save(to);
                    System.IO.File.Move(part, path);
                }
                finally { System.IO.File.Delete(part); }
                return path;
            });
            Toast.Show(Near, Tr("Foto guardada"), Where(file), null, 2.5);
        }
        catch (Exception ex) { Core.Infrastructure.Log.Warn("Foto: " + ex.Message); Toast.Show(Near, Tr("No se pudo hacer la foto"), ex is TimeoutException or OperationCanceledException ? Tr("No llega imagen de la consola.") : ex.Message); }
        finally { _saving = false; Tick(); }
    }

    private async Task ClipAsync()
    {
        if (Viewer.State != ViewerState.Open || !Settings.ClipsEnabled || _saving) return;
        _saving = true;
        Tick();
        try
        {
            var file = await Task.Run(() => NextFile(".mp4"));
            var length = await Viewer.SaveClipAsync(file);
            Toast.Show(Near, Tf($"Clip guardado: {length.TotalSeconds:0} s"), Where(file), null, 2.5);
        }
        catch (Exception ex) { Core.Infrastructure.Log.Warn("Clip: " + ex.Message); Toast.Show(Near, Tr("No se pudo guardar el clip"), ex.Message); }
        finally { _saving = false; Tick(); }
    }

    private static string Where(string file) => Tf($"En {System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(file))}, dentro de tus capturas.");

    private void OnClips(object s, RoutedEventArgs e)
    {
        if (_filling) return;
        Host.Settings.Update(x => x.ClipsEnabled = ClipsOn.IsChecked == true);
        Tick();
        _ = Run(Viewer.ApplyClipsAsync);
    }

    private void OpenCaptures(object s, RoutedEventArgs e)
    {
        try
        {
            System.IO.Directory.CreateDirectory(Host.CapturesFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Host.CapturesFolder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            Toast.Show(Near, Tr("No se puede abrir la carpeta"), Tf($"Comprueba que esté disponible: {Host.CapturesFolder}"));
        }
    }

    // Mini ventana

    private void OnMini(object s, RoutedEventArgs e) { if (_mini is null) EnterMini(); else Back(); }

    private void EnterMini()
    {
        if (_mini is not null || Viewer.State != ViewerState.Open) return;
        LeaveFull();
        Stage.Children.Remove(Video);
        List<(string, string, Action)> buttons = [("\uE767", Tr("Silenciar o activar el sonido"), Mute), ("\uE722", Tr("Hacer una foto"), () => _ = Run(PhotoAsync))];
        if (Settings.ClipsEnabled) buttons.Add(("\uE74E", Tr("Guardar los últimos segundos"), () => _ = Run(ClipAsync)));
        buttons.Add(("\uE8A7", Tr("Volver a LinkPulse"), Back));
        var ratio = Viewer.Format is { Width: > 0, Height: > 0 } f ? (double)f.Width / f.Height : 16.0 / 9;
        _mini = new MiniWindow(Video, ratio, buttons, Back);
        _mini.Place(Settings.MiniWindow);
        _mini.PreviewKeyDown += (_, e) => { if (!e.IsRepeat && Keyboard.Modifiers == ModifierKeys.None) e.Handled = Key(e.Key); };
        _mini.Closing += OnMiniClosing;
        _home = Main;
        _closed = 0;
        _mini.Show();
        _miniWatch.Start();
        Refresh();
        Viewer.Redraw();
    }

    /// <summary>Alt+F4 en la mini ventana la devuelve a su página.</summary>
    private void OnMiniClosing(object? s, System.ComponentModel.CancelEventArgs e) { LeaveMini(); ShowHome(); }

    private void Back() { LeaveMini(); ShowHome(); }

    /// <summary>LinkPulse puede estar minimizado o en otra página.</summary>
    private void ShowHome()
    {
        if (_home is not { } home || _shut) return;
        if (home.WindowState == WindowState.Minimized) home.WindowState = WindowState.Normal;
        home.OpenConsole();
        home.Activate();
    }

    /// <summary>Un corte breve se arregla solo, así que la mini ventana espera y dice qué pasa. Se va si la consola queda cerrada de verdad.</summary>
    private void WatchMini()
    {
        if (_mini is not { } mini) return;
        _closed = Viewer.State == ViewerState.Closed ? _closed + 1 : 0;
        if (_closed > 6) { LeaveMini(); return; }
        mini.Say(Viewer.State == ViewerState.Failed ? Viewer.Problem ?? "" : Tr("Abriendo la capturadora…"));
        Refresh();
    }

    private void LeaveMini()
    {
        if (_mini is not { } mini) return;
        _mini = null;
        _miniWatch.Stop();
        mini.Closing -= OnMiniClosing;
        Host.Settings.Update(x => x.MiniWindow = MiniWindow.Spot(mini));
        mini.Release();
        Stage.Children.Add(Video);
        try { mini.Close(); } catch (InvalidOperationException) { } // Ya se estaba cerrando.
        Refresh();
        Viewer.Redraw();
    }

    // Pantalla completa

    private void OnFull(object s, RoutedEventArgs e) { if (_mini is not null) Back(); SetFull(!_full); }
    private void OnScreenClick(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2 && Viewer.State == ViewerState.Open && _mini is null) SetFull(!_full); }

    /// <returns>True si la tecla era para esta página.</returns>
    public bool Key(Key key)
    {
        var letters = Viewer.State == ViewerState.Open && Keyboard.FocusedElement is not ComboBox and not ComboBoxItem;
        if (key == System.Windows.Input.Key.F11 && (_full || Viewer.State == ViewerState.Open)) { if (_mini is not null) Back(); SetFull(!_full); }
        else if (key == System.Windows.Input.Key.Escape && _full) SetFull(false);
        else if (key == System.Windows.Input.Key.Escape && _mini is not null) Back();
        else if (key == System.Windows.Input.Key.M && letters) Mute();
        else if (key == System.Windows.Input.Key.F && letters) _ = Run(PhotoAsync);
        else if (key == System.Windows.Input.Key.C && letters && Settings.ClipsEnabled) _ = Run(ClipAsync);
        else if (key == System.Windows.Input.Key.V && letters) OnMini(this, new RoutedEventArgs());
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
        Bar.PopupAnimation = Motion.Enabled ? System.Windows.Controls.Primitives.PopupAnimation.Slide : System.Windows.Controls.Primitives.PopupAnimation.None;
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
        LeaveMini();
        Viewer.Changed -= WatchPower;
        KeepAwake(false);
        if (_save.IsEnabled) { _save.Stop(); Host.Settings.Update(_ => { }); }
        _ = Run(Viewer.CloseAsync);
    }
}
