using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Capture;
using Switch2Presence.Core.Covers;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Remote;

namespace Switch2Presence.App.Views;

public partial class SettingsPage : UserControl, IPage
{
    private bool _loading = true;
    /// <summary>Se recuperó una copia: lo que muestran los controles ya no vale.</summary>
    private bool _discard;
    private bool _busy;
    private string _deviceKey = "\0";
    /// <summary>Se recuerda mientras la aplicación siga abierta.</summary>
    private static int _section;

    public SettingsPage()
    {
        InitializeComponent();
        Localize.Apply(this);
        (string Icon, string Title, string Note, StackPanel Panel)[] sections =
        [
            ("\uE790", Tr("Apariencia"), Tr("Tema, colores, fondo y animaciones. Los cambios se ven al momento."), SecLook),
            ("\uE8BD", "Discord", Tr("La conexión y lo que ven tus amigos."), SecDiscord),
            ("\uE8EA", Tr("Móvil"), Tr("Usa la app de Android como mando a distancia."), SecPhone),
            ("\uE7F4", Tr("Capturadora"), Tr("Opcional. Todo lo demás funciona igual sin ella."), SecCapture),
            ("\uE7E8", Tr("Inicio y ventana"), Tr("Cómo arranca y qué hace al cerrarla."), SecStart),
            ("\uE8F1", Tr("Biblioteca"), Tr("Juegos nuevos y espacio en disco."), SecLibrary),
            ("\uE946", Tr("Acerca de"), Tr("Versión, autor y datos."), SecAbout)
        ];
        for (var i = 0; i < sections.Length; i++)
        {
            var (index, x) = (i, sections[i]);
            x.Panel.Visibility = Visibility.Collapsed;
            var item = new RadioButton { Tag = x.Icon, Content = x.Title, GroupName = "seccion", Style = (Style)FindResource("Nav") };
            item.Checked += (_, _) =>
            {
                _section = index;
                foreach (var other in sections) other.Panel.Visibility = other.Panel == x.Panel ? Visibility.Visible : Visibility.Collapsed;
                (SectionTitle.Text, SectionNote.Text) = (x.Title, x.Note);
                Scroll.ScrollToTop();
                if (!_loading) Motion.Enter(Root, 10);
            };
            Categories.Children.Add(item);
        }
        ((RadioButton)Categories.Children[_section]).IsChecked = true;
        SizeChanged += (_, _) => Adapt();
        Fill();
        _loading = false;
        Loaded += (_, _) => { Host.Remote.Changed += OnRemote; Host.CoversChanged += ShowCovers; ShowCovers(); };
        Unloaded += (_, _) => { Host.Remote.Changed -= OnRemote; Host.CoversChanged -= ShowCovers; };
        PreviewKeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter && e.OriginalSource is TextBox) Commit(); };
    }

    private static AppHost Host => App.Host;

    /// <summary>Categorías a la izquierda si hay sitio; si no, arriba en una fila que se parte.</summary>
    private void Adapt()
    {
        var narrow = ActualWidth < 740;
        var low = ActualHeight < 560;
        var pad = ActualWidth < 620 ? 20 : 32;
        ListPanel.Margin = new Thickness(pad, low ? 16 : 28, narrow ? pad : 0, 0);
        Header.Margin = new Thickness(0, 0, 0, low ? 10 : 16);
        Header.Visibility = narrow && low ? Visibility.Collapsed : Visibility.Visible;
        Categories.Width = narrow ? double.NaN : 200;
        ListColumn.Width = narrow ? new GridLength(0) : GridLength.Auto;
        Grid.SetColumnSpan(ListPanel, narrow ? 2 : 1);
        Grid.SetRowSpan(ListPanel, narrow ? 1 : 2);
        Grid.SetRow(Scroll, narrow ? 1 : 0);
        Grid.SetRowSpan(Scroll, narrow ? 1 : 2);
        Root.Margin = narrow ? new Thickness(pad, 8, pad, 10) : new Thickness(28, low ? 16 : 28, 32, 14);
        SectionTitle.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        var style = (Style)FindResource(narrow ? "Chip" : "Nav");
        foreach (RadioButton item in Categories.Children) { if (item.Style != style) item.Style = style; item.Width = narrow ? double.NaN : 200; }
    }

    private void Fill()
    {
        var s = Host.Settings.Current;
        GameAsTitle.IsChecked = s.TitleMode == TitleMode.Automatic;
        SmallImage.Text = s.SmallImage;
        ShowPersonal();
        SmallNote.Text = Tr(SmallHelp);
        (ModeAuto.IsChecked, ModeManual.IsChecked) = (s.CaptureEnabled, !s.CaptureEnabled);
        StopOnLost.IsChecked = s.StopOnSignalLost;
        ResumeOnReturn.IsChecked = s.OnSignalReturn == SignalReturnAction.ResumeAutomatically;
        LostDelay.Text = s.SignalLostDelaySeconds.ToString();
        ProbeInterval.Text = s.ProbeIntervalSeconds.ToString();
        StartWithWindows.IsChecked = AutoStart.IsEnabled;
        RemoteOn.IsChecked = s.RemoteEnabled;
        Tray.IsChecked = s.MinimizeToTray;
        ResumeLast.IsChecked = s.ResumeLastGameOnStart;
        AutoCatalog.IsChecked = s.AutoUpdateCatalog;
        CacheLimit.Text = s.CoverCacheLimitMb.ToString();
        Animate.IsChecked = s.Animations;
        AutoUpdate.IsChecked = s.CheckUpdates;
        FillLook(s);
        ShowUpdate();
        AboutNote.Text = Tf($"Versión {typeof(App).Assembly.GetName().Version?.ToString(3)}. Aplicación no oficial, sin relación con Nintendo ni Discord. Nombres y portadas: Nintendo.");
        ShowCache();
        ShowCatalog();
    }

    private static void Tint(TextBlock t, string brush) => t.SetResourceReference(TextBlock.ForegroundProperty, brush);

    /// <summary>Cada opción se aplica al pulsarla, para verla en el momento.</summary>
    private void FillLook(AppSettings s)
    {
        void Chips<T>(Panel panel, T current, Action<AppSettings, T> set, params (string Text, T Value)[] options)
        {
            foreach (var (text, value) in options)
            {
                var chip = new RadioButton { Content = text, Style = (Style)FindResource("Chip"), GroupName = panel.Name, IsChecked = Equals(value, current) };
                chip.SetResourceReference(BackgroundProperty, "Raised");
                chip.Checked += (_, _) => { Host.Settings.Update(x => set(x, value)); ShowLook(); };
                panel.Children.Add(chip);
            }
        }
        Chips(Tones, s.Tone, (x, v) => x.Tone = v, (Tr("Según Windows"), ThemeTone.System), (Tr("Claro"), ThemeTone.Light), (Tr("Oscuro"), ThemeTone.Dark), (Tr("Negro"), ThemeTone.Black));
        foreach (var w in Swatch.All)
        {
            var dot = new RadioButton { Style = (Style)FindResource("Dot"), GroupName = "color", ToolTip = Tr(w.Name), IsChecked = s.ThemeColor == w.Id, Background = new LinearGradientBrush(ThemeManager.ToColor(w.Main), ThemeManager.ToColor(w.Second), 45) };
            System.Windows.Automation.AutomationProperties.SetName(dot, Tr(w.Name));
            dot.Checked += (_, _) => { Host.Settings.Update(x => x.ThemeColor = w.Id); ShowLook(); };
            (w.FromGames ? Games : Plain).Children.Add(dot);
        }
        foreach (var (text, id) in new[] { (Tr("Color del juego"), Swatch.OfGame), (Tr("A tu gusto"), Swatch.Custom) })
        {
            var chip = new RadioButton { Content = text, Style = (Style)FindResource("Chip"), GroupName = "color", IsChecked = s.ThemeColor == id };
            chip.SetResourceReference(BackgroundProperty, "Raised");
            chip.Checked += (_, _) => { Host.Settings.Update(x => x.ThemeColor = id); ShowLook(); };
            Special.Children.Add(chip);
        }
        Chips(Backdrops, s.Backdrop, (x, v) => x.Backdrop = v, (Tr("Liso"), BackdropStyle.Plain), (Tr("Degradado"), BackdropStyle.Gradient), (Tr("Portada del juego"), BackdropStyle.Cover));
        Chips(Scales, s.CoverScale, (x, v) => x.CoverScale = v, (Tr("Pequeñas"), CoverScale.Small), (Tr("Medianas"), CoverScale.Medium), (Tr("Grandes"), CoverScale.Large));
        Chips(Paces, s.Pace, (x, v) => x.Pace = v, (Tr("Tranquilo"), Pace.Calm), (Tr("Normal"), Pace.Normal), (Tr("Rápido"), Pace.Fast));
        Chips(Edges, s.Corners, (x, v) => x.Corners = v, (Tr("Rectas"), Corners.Straight), (Tr("Suaves"), Corners.Soft), (Tr("Redondas"), Corners.Round));
        Chips(Glasses, s.Glass, (x, v) => x.Glass = v, (Tr("Sólidos"), Glass.Solid), (Tr("Translúcidos"), Glass.Soft), (Tr("Cristal"), Glass.Clear));
        Chips(Sizes, s.TextSize, (x, v) => x.TextSize = v, (Tr("Pequeño"), TextSize.Small), (Tr("Normal"), TextSize.Normal), (Tr("Grande"), TextSize.Large), (Tr("Muy grande"), TextSize.Huge));
        foreach (var (text, value) in new[] { (Tr("Según Windows"), AppLanguage.Automatic), ("Español", AppLanguage.Spanish), ("English", AppLanguage.English) })
        {
            var chip = new RadioButton { Content = text, Style = (Style)FindResource("Chip"), GroupName = "idioma", IsChecked = s.Language == value };
            chip.SetResourceReference(BackgroundProperty, "Raised");
            // Se vuelve a crear la ventana: antes tiene que terminar esta pulsación.
            chip.Checked += (_, _) => { Commit(); Host.Settings.Update(x => x.Language = value); Dispatcher.BeginInvoke(((App)Application.Current).ReloadLanguage); };
            Languages.Children.Add(chip);
        }
        Chips(Limits, s.AutoStopHours, (x, v) => x.AutoStopHours = v, (Tr("Nunca"), 0), ("4 h", 4), ("6 h", 6), ("8 h", 8), ("12 h", 12), ("24 h", 24));
        Hue.Value = s.CustomHue;
        _hue.Tick += (_, _) => { _hue.Stop(); Host.Settings.Update(x => x.CustomHue = (int)Hue.Value); };
        ShowLook();
    }

    private void ShowLook()
    {
        var id = Host.Settings.Current.ThemeColor;
        PacePanel.Visibility = Host.Settings.Current.Animations ? Visibility.Visible : Visibility.Collapsed;
        HuePanel.Visibility = id == Swatch.Custom ? Visibility.Visible : Visibility.Collapsed;
        ColorNote.Text = id switch { Swatch.OfGame => Tr("Cambia solo con la portada del juego que elijas."), Swatch.Custom => Tr("Mueve el tono hasta que te guste."), _ => Tf($"Elegido: {Tr(Swatch.Find(id).Name)}.") };
    }

    private readonly System.Windows.Threading.DispatcherTimer _hue = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private void OnHue(object s, RoutedPropertyChangedEventArgs<double> e) { if (!_loading) { _hue.Stop(); _hue.Start(); } }
    private const string FriendHelp = "Lo encuentras en la consola, en tu página de usuario. Se guarda en tus equipos.";

    private object? _personal;
    /// <summary>Perfiles, código de amigo y temas. También cambian desde el móvil.</summary>
    private void ShowPersonal()
    {
        var data = Host.Personal.Data;
        if (ReferenceEquals(_personal, data)) return;
        _personal = data;
        if (!FriendCode.IsKeyboardFocused) FriendCode.Text = data.Friend.Code;
        FriendShown.IsChecked = data.Friend.Show;
        FriendCopy.IsEnabled = FriendShown.IsEnabled = data.Friend.Code.Length > 0;
        if (FriendNote.Text.Length == 0) FriendNote.Text = Tr(FriendHelp);
        ProfileRows.Children.Clear();
        foreach (var p in data.Profiles)
        {
            var edit = Form.Button(Tr("Cambiar…"), "BtnGhost", () => PersonalDialogs.Profile(this, p));
            System.Windows.Automation.AutomationProperties.SetName(edit, Tr("Cambiar el perfil ") + p.Shown);
            DockPanel.SetDock(edit, Dock.Right);
            var text = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            text.Children.Add(Form.Text(p.Shown, "Body"));
            var (first, second) = Host.Activity.LinesOf(p);
            text.Children.Add(Form.Text(string.Join(" / ", new[] { first, second }.Where(t => t.Length > 0)) is { Length: > 0 } sample ? sample : Tr("Solo el nombre del juego")));
            var face = new DockPanel();
            var icon = Controls.Icon.Make(p.Icon, 20);
            DockPanel.SetDock(icon, Dock.Left);
            face.Children.Add(icon);
            face.Children.Add(text);
            var use = new RadioButton { Content = face, GroupName = "perfil en uso", IsChecked = p.Id == data.Active.Id, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(10, 6, 0, 6) };
            System.Windows.Automation.AutomationProperties.SetName(use, p.Shown);
            use.Checked += (_, _) => Host.Personal.Use(p);
            ProfileRows.Children.Add(new DockPanel { Children = { edit, use } });
        }
        ShowThemes(data);
    }

    private void ShowThemes(PersonalData data)
    {
        Themes.Children.Clear();
        foreach (var look in data.Looks)
        {
            var swatch = look.Look.Color switch { Swatch.Custom => Swatch.FromHue(look.Look.Hue), Swatch.OfGame => Swatch.All[0], var id => Swatch.Find(id) };
            var dot = new System.Windows.Shapes.Ellipse { Width = 18, Height = 18, Margin = new Thickness(0, 0, 9, 0), Fill = new LinearGradientBrush(ThemeManager.ToColor(swatch.Main), ThemeManager.ToColor(swatch.Second), 45) };
            var face = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, new TextBlock { Text = look.Name, VerticalAlignment = VerticalAlignment.Center } } };
            var apply = new Button { Content = face, Style = (Style)FindResource("Btn"), Padding = new Thickness(12, 7, 14, 7), ToolTip = Tr("Usar este tema") };
            System.Windows.Automation.AutomationProperties.SetName(apply, Tr("Usar el tema ") + look.Name);
            apply.Click += (_, _) => Apply(look);
            var share = Form.Mini("\uE72D", Tr("Compartir ") + look.Name, () => PersonalDialogs.Share(this, look));
            var remove = Form.Mini("\uE74D", Tr("Eliminar ") + look.Name, () => { if (Ask.Confirm(this, Tf($"¿Eliminar el tema «{look.Name}»?"), Tr("El aspecto de ahora no cambia."), Tr("Eliminar"))) Host.Personal.Remove(look); });
            Themes.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 12, 8), Children = { apply, share, remove } });
        }
    }

    private void Apply(SavedLook look)
    {
        Commit();
        Host.Settings.Update(look.Look.ApplyTo);
        _discard = true; // Los controles aún enseñan el tema de antes: la página se vuelve a crear.
        Dispatcher.BeginInvoke(() => (Window.GetWindow(this) as MainWindow)?.ReopenSettings());
    }

    private void SaveTheme(object s, RoutedEventArgs e)
    {
        if (PersonalDialogs.AskName(this, Tr("Guardar este tema")) is { } name) Host.Personal.Save(new SavedLook(PersonalStore.NewId(), name, Look.Of(Host.Settings.Current), PersonalStore.Now));
    }

    private void ImportTheme(object s, RoutedEventArgs e)
    {
        if (PersonalDialogs.Import(this) is not { } look) return;
        Host.Personal.Save(look);
        Apply(look);
    }

    private void CustomizeHome(object s, RoutedEventArgs e) => PersonalDialogs.Home(this);
    private void NewProfile(object s, RoutedEventArgs e) { if (PersonalDialogs.Profile(this) is { } p) Host.Personal.Use(p); }

    private void OnFriend(object s, RoutedEventArgs e)
    {
        if (_loading || _discard) return;
        var code = PlayDetail.FriendCode(FriendCode.Text);
        FriendNote.Text = code is null ? Tr("No se ha guardado: son doce cifras, como SW-1234-5678-9012.") : Tr(FriendHelp);
        Tint(FriendNote, code is null ? "Bad" : "Muted");
        if (code is null) return;
        FriendCode.Text = code;
        Host.Personal.Save(new FriendCard(code, code.Length > 0 && FriendShown.IsChecked == true));
    }

    private void CopyFriend(object s, RoutedEventArgs e)
    {
        OnFriend(s, e);
        if (!PersonalDialogs.Copy(Host.Personal.Data.Friend.Code)) return;
        FriendCopy.Content = Tr("Copiado");
        Motion.Settle(FriendCopy);
    }
    private const string SmallHelp = "Dirección https de una imagen. Aparece en la esquina de la portada.";
    private void OpenAuthor(object s, RoutedEventArgs e) => MainWindow.OpenAuthor();
    private void OpenReleases(object s, RoutedEventArgs e) => MainWindow.OpenReleases();

    private void ShowUpdate()
    {
        InstallButton.Visibility = Host.NewVersion is null ? Visibility.Collapsed : Visibility.Visible;
        InstallButton.IsEnabled = UpdateButton.IsEnabled = Host.UpdateProgress is null;
        UpdateNote.Text = Host.UpdateProgress is { } done ? Tf($"Descargando la versión nueva: {done:P0}. LinkPulse se cerrará y volverá a abrirse solo.") : UpdateState();
    }

    private void InstallUpdate(object s, RoutedEventArgs e) => Updater.Run(this);

    private async void SaveBackup(object s, RoutedEventArgs e)
    {
        Commit();
        var ask = new Microsoft.Win32.SaveFileDialog { FileName = $"LinkPulse {DateTime.Now:yyyy-MM-dd}.json", DefaultExt = ".json", Filter = Tr("Copia de LinkPulse") + "|*.json" };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try { await Task.Run(() => Host.ExportBackup(ask.FileName)); BackupNote.Text = Tf($"Copia guardada: {System.IO.Path.GetFileName(ask.FileName)}."); }
        catch (Exception ex) { Log.Error("Copia", ex); Ask.Tell(this, Tr("No se pudo guardar la copia"), ex.Message); }
    }

    private async void LoadBackup(object s, RoutedEventArgs e)
    {
        var ask = new Microsoft.Win32.OpenFileDialog { Filter = Tr("Copia de LinkPulse") + "|*.json" };
        if (ask.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var copy = await Task.Run(() => Core.Data.Backup.Open(ask.FileName));
            if (!Ask.Confirm(this, Tr("¿Recuperar esta copia?"), Tf($"Es del {copy.CreatedUtc.ToLocalTime():d} y trae {copy.Sessions.Count} partidas. Se añaden a las que ya tienes, sin borrar ni repetir ninguna. Tus ajustes se cambian por los de la copia."), Tr("Recuperar"))) return;
            var result = await Task.Run(() => Host.ImportBackup(copy));
            _discard = true;
            // Los ajustes nuevos se ven al volver a crear la ventana.
            Ask.Tell(this, Tr("Copia recuperada"), Tf($"Partidas nuevas: {result.Sessions}. Juegos nuevos: {result.Games}."));
            _ = Dispatcher.BeginInvoke(((App)Application.Current).ReloadLanguage);
        }
        catch (Exception ex) { Log.Error("Copia", ex); Ask.Tell(this, Tr("No se pudo recuperar la copia"), ex.Message); }
    }

    private string UpdateState() => Host.NewVersion is { } v ? Tf($"LinkPulse {v} ya está disponible. Se instala encima de la actual y conserva tus datos.")
        : Host.Settings.Current.LastUpdateCheckUtc is { } t ? Tf($"Tienes la última versión. Comprobado el {t.ToLocalTime():d}.") : Tr("LinkPulse pregunta a GitHub una vez al día. No instala nada por su cuenta.");

    private async void CheckUpdate(object s, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        UpdateNote.Text = Tr("Comprobando…");
        try { await Host.CheckUpdateAsync(); ShowUpdate(); }
        catch (Exception ex) { Log.Warn("Versión nueva sin comprobar: " + ex.Message); UpdateNote.Text = Tr("No se pudo consultar GitHub. Comprueba tu conexión."); }
        finally { UpdateButton.IsEnabled = true; }
    }

    private bool _updating;
    public void Tick() { }

    public void Refresh()
    {
        Account.Visibility = AccountCard.Available ? Visibility.Visible : Visibility.Collapsed;
        Account.Refresh();
        ShowPersonal();
        var info = StatusText.Discord(Host.Discord);
        (DiscordNote.Text, DiscordNote.Foreground) = ($"{info.Title}. {info.Detail}", info.Color);

        OwnApp.Visibility = Host.Settings.Current.DiscordApplicationId.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (Host.UpdateProgress is not null || _updating) { _updating = Host.UpdateProgress is not null; ShowUpdate(); }
        ShowRemote();

        var c = Host.Capture;
        var mode = StatusText.Mode(c);
        ModeNote.Text = Tf($"Ahora: {mode.Title.ToLowerInvariant()}. {mode.Detail}");
        CardPanel.Visibility = Host.Settings.Current.CaptureEnabled ? Visibility.Visible : Visibility.Collapsed;
        var key = string.Join('|', c.Devices.Select(d => d.Path)) + "#" + c.Selected?.Path;
        if (key != _deviceKey)
        {
            _deviceKey = key;
            _loading = true;
            DeviceBox.Items.Clear();
            foreach (var d in c.Devices) DeviceBox.Items.Add(new ComboBoxItem { Tag = d, Content = d.IsCaptureCard ? d.DisplayName : Tf($"{d.DisplayName} (no parece una capturadora)") });
            DeviceBox.SelectedItem = DeviceBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => ((CaptureDevice)i.Tag).Path == c.Selected?.Path);
            Formats.Visibility = Visibility.Collapsed;
            _loading = false;
        }
        var signal = StatusText.Signal(c);
        var profile = c.Selected is { } dev ? c.ProfileFor(dev) : null;
        DeviceNote.Text = c.Selected is null
            ? c.Devices.Count == 0 ? Tr("No hay ninguna conectada. Si conectas una por USB, se detectará sola.") : Tr("No se ha elegido ninguna. Las cámaras web nunca se abren si no las eliges tú.")
            : $"{signal.Title}. {signal.Detail} " + (profile is null ? Tr("Sin calibrar.") : Tf($"Calibrada el {profile.CalibratedUtc.ToLocalTime():d}: {Describe(profile.Criterion)}"));
        CalibrateButton.IsEnabled = FormatsButton.IsEnabled = c.Selected is not null && !_busy;
        ForgetButton.Visibility = profile is null ? Visibility.Collapsed : Visibility.Visible;
    }

    public static string Describe(SignalCriterion c) => c switch
    {
        SignalCriterion.FramesStop => Tr("deja de enviar vídeo cuando no hay señal."),
        SignalCriterion.FormatsChange => Tr("cambia sus formatos cuando no hay señal."),
        SignalCriterion.CompressedSize => Tr("envía una pantalla fija reconocible por su tamaño cuando no hay señal."),
        _ => Tr("se comporta igual con y sin señal, así que no se puede detectar.")
    };

    /// <summary>Guarda lo que se esté escribiendo: al cerrar la ventana, el cuadro no llega a perder el foco.</summary>
    public void Commit() { if (FriendCode.IsKeyboardFocused) OnFriend(this, new RoutedEventArgs()); OnChange(this, new RoutedEventArgs()); }

    /// <summary>El límite solo se guarda si se escribió: también lo cambia la descarga de portadas, y guardar el de antes las borraría.</summary>
    private bool _limitEdited;
    private void LimitEdited(object s, TextChangedEventArgs e) { if (CacheLimit.IsKeyboardFocused) _limitEdited = true; }

    private void OnChange(object sender, RoutedEventArgs e)
    {
        if (_loading || _discard) return;
        int Number(TextBox box, int min, int max, int current)
        {
            var value = int.TryParse(box.Text, out var n) ? Math.Clamp(n, min, max) : current;
            box.Text = value.ToString();
            return value;
        }
        var small = SmallImage.Text.Trim();
        var smallOk = small.Length == 0 || !small.Contains(':') || CoverCache.ValidateUrl(small).Ok;
        SmallNote.Text = smallOk ? Tr(SmallHelp) : Tr("No se ha guardado: ") + CoverCache.ValidateUrl(small).Problem;
        Tint(SmallNote, smallOk ? "Muted" : "Bad");
        PacePanel.Visibility = Animate.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Host.Settings.Update(s =>
        {
            s.TitleMode = GameAsTitle.IsChecked == true ? TitleMode.Automatic : TitleMode.Compatible;
            if (smallOk) s.SmallImage = small;
            s.CaptureEnabled = ModeAuto.IsChecked == true;
            s.StopOnSignalLost = StopOnLost.IsChecked == true;
            s.OnSignalReturn = ResumeOnReturn.IsChecked == true ? SignalReturnAction.ResumeAutomatically : SignalReturnAction.DoNothing;
            s.SignalLostDelaySeconds = Number(LostDelay, 5, 3600, s.SignalLostDelaySeconds);
            s.ProbeIntervalSeconds = Number(ProbeInterval, 5, 600, s.ProbeIntervalSeconds);
            s.RemoteEnabled = RemoteOn.IsChecked == true;
            s.MinimizeToTray = Tray.IsChecked == true;
            s.ResumeLastGameOnStart = ResumeLast.IsChecked == true;
            s.AutoUpdateCatalog = AutoCatalog.IsChecked == true;
            s.CheckUpdates = AutoUpdate.IsChecked == true;
            s.Animations = Animate.IsChecked == true;
            if (_limitEdited) s.CoverCacheLimitMb = Number(CacheLimit, 50, 20000, s.CoverCacheLimitMb);
        });
        _limitEdited = false;
        Refresh();
    }

    private void ResetDiscord(object s, RoutedEventArgs e) { Host.Settings.Update(x => x.DiscordApplicationId = ""); Refresh(); }

    private string? _remoteKey;
    /// <summary>Resultado de «Permitir en el cortafuegos».</summary>
    private (string Text, string Brush)? _firewall;
    private void OnRemote() => Dispatcher.BeginInvoke(ShowRemote);

    private void ShowRemote()
    {
        var r = Host.Remote;
        RemotePanel.Visibility = Host.Settings.Current.RemoteEnabled ? Visibility.Visible : Visibility.Collapsed;
        PairButton.IsEnabled = r.IsRunning;
        RemoteNote.Text = r.Error ?? _firewall?.Text ?? (r.IsRunning ? Tr("Activo en tu red local.") : Tr("Iniciando…"));
        Tint(RemoteNote, r.Error is not null ? "Bad" : _firewall?.Brush ?? "Muted");
        var connected = r.ConnectedDevices;
        // Con la consola abierta se refresca cada segundo: rehacer los botones quitaría el foco y anularía pulsaciones.
        var key = string.Join('|', Host.Settings.Current.RemoteDevices.Select(d => d.Id + d.Name + connected.Contains(d.Id)));
        if (key == _remoteKey) return;
        _remoteKey = key;
        Devices.Children.Clear();
        foreach (var d in Host.Settings.Current.RemoteDevices)
        {
            var remove = new Button { Content = Tr("Desvincular"), Style = (Style)FindResource("BtnGhost"), Padding = new Thickness(10, 4, 10, 4) };
            System.Windows.Automation.AutomationProperties.SetName(remove, Tr("Desvincular ") + d.Name);
            remove.Click += (_, _) => { if (Ask.Confirm(this, Tf($"¿Desvincular {d.Name}?"), Tr("Dejará de controlar este PC. Para volver a usarlo tendrás que escanear otra vez el código."), Tr("Desvincular"))) r.Unpair(d.Id); };
            DockPanel.SetDock(remove, Dock.Right);
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(remove);
            row.Children.Add(new TextBlock { Text = d.Name + (connected.Contains(d.Id) ? Tr(", conectado") : Tf($", vinculado el {d.PairedUtc.ToLocalTime():d}")), Style = (Style)FindResource("Body"), VerticalAlignment = VerticalAlignment.Center });
            Devices.Children.Add(row);
        }
    }

    private void Pair(object s, RoutedEventArgs e)
    {
        if (Host.Remote.IsRunning) new PairDialog { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    /// <summary>Regla solo para este programa y solo para la red local. La autoriza el usuario en el aviso de Windows.</summary>
    private async void AllowFirewall(object s, RoutedEventArgs e)
    {
        const string Rule = "LinkPulse (red local)", OldRule = "Switch 2 Discord Presence (red local)";
        var command = $"/c netsh advfirewall firewall delete rule name=\"{OldRule}\" & netsh advfirewall firewall delete rule name=\"{Rule}\" & netsh advfirewall firewall add rule name=\"{Rule}\" dir=in action=allow program=\"{Environment.ProcessPath}\" remoteip=localsubnet profile=any enable=yes";
        try
        {
            using var p = Process.Start(new ProcessStartInfo(System.IO.Path.Combine(Environment.SystemDirectory, "cmd.exe"), command) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden })!;
            await p.WaitForExitAsync();
            _firewall = p.ExitCode == 0 ? (Tr("Permitido en el cortafuegos para tu red local."), "Good") : (Tr("Windows no pudo crear la regla del cortafuegos."), "Bad");
            ShowRemote();
        }
        catch (System.ComponentModel.Win32Exception) { } // El usuario canceló el aviso de Windows.
    }

    private void OnAutoStart(object s, RoutedEventArgs e)
    {
        if (_loading) return;
        try { AutoStart.Set(StartWithWindows.IsChecked == true); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException)
        {
            Log.Error("Inicio con Windows", ex);
            _loading = true;
            StartWithWindows.IsChecked = AutoStart.IsEnabled;
            _loading = false;
            Ask.Tell(this, Tr("Windows no permitió cambiar el inicio automático"), ex.Message);
        }
    }

    private async void OnDevice(object s, SelectionChangedEventArgs e)
    {
        if (_loading || DeviceBox.SelectedItem is not ComboBoxItem { Tag: CaptureDevice d }) return;
        Host.Capture.Select(d);
        if (Host.Viewer.State == Core.Viewer.ViewerState.Closed) return;
        try { await Host.Viewer.RestartAsync(); } // Si se está viendo la consola, pasa al dispositivo nuevo.
        catch (Exception ex) { Log.Error("Visor", ex); }
    }

    private void Calibrate(object s, RoutedEventArgs e) { new CalibrationDialog { Owner = Window.GetWindow(this) }.ShowDialog(); Refresh(); }
    private void Forget(object s, RoutedEventArgs e) { Host.Capture.ForgetCalibration(); Refresh(); }

    private async void ShowFormats(object s, RoutedEventArgs e)
    {
        if (Host.Capture.Selected is not { } d) return;
        if (Host.Viewer.State is Core.Viewer.ViewerState.Open or Core.Viewer.ViewerState.Opening)
        {
            Formats.Visibility = Visibility.Visible;
            Formats.Text = Tr("Estás viendo la consola en LinkPulse. Ciérrala en la página «Consola» para consultar los formatos.");
            return;
        }
        _busy = true;
        Refresh();
        Formats.Visibility = Visibility.Visible;
        Formats.Text = Tr("Consultando el dispositivo…");
        try
        {
            var formats = await Task.Run(() => SignalProbe.GetFormats(d.Path));
            Formats.Text = Tf($"{d.DisplayName}, VID {d.Vid} PID {d.Pid}\nSe usará: {SignalProbe.ChooseLightest(formats)}\n\n") +
                string.Join("\n", formats.GroupBy(f => f.Name).Select(g => $"{g.Key}: {string.Join(", ", g.Select(f => Tf($"{f.Width}×{f.Height} a {f.Fps:0.##} Hz")).Distinct())}"));
        }
        catch (Exception ex) { Formats.Text = SignalProbe.FromHResult(ex.HResult).Outcome == ProbeOutcome.InUse ? Tr("Otro programa está usando la capturadora.") : SignalProbe.Explain(ex.HResult); }
        finally { _busy = false; Refresh(); }
    }

    private async void UpdateCatalog(object s, RoutedEventArgs e)
    {
        CatalogButton.IsEnabled = false;
        try
        {
            var missing = (await Host.MissingCoversAsync()).Count;
            var megas = missing * CoverKb / 1024.0;
            var all = missing < 30 ? // Nintendo ya no tiene la portada de algunos juegos: siempre faltan unas pocas.
                Tr("Ya tienes todas las portadas guardadas. Descarga solo las de los juegos nuevos.")
                : Tf($"Descarga también las {missing:N0} portadas que faltan y las guarda para siempre en este equipo: cargan antes y se ven sin Internet. Ocupan unos {Size(megas)} y tardan unos {Math.Max(1, Math.Round(megas / 2 / 60)):0} min, según tu conexión. Puedes seguir usando LinkPulse mientras tanto.");
            var choice = Ask.Choose(this, Tr("Actualizar el catálogo"), (Tr("Rápida"), Tr("Busca juegos nuevos. Las portadas se cargan por Internet la primera vez que las ves.")), (Tr("Completa, con todas las portadas"), all));
            if (choice < 0) return;
            if (choice == 1 && Host.Covers.FreeBytes() - Core.Covers.CoverCache.Reserve < megas * 1048576) { Ask.Tell(this, Tr("No hay espacio suficiente"), Tf($"Hacen falta unos {Size(megas + 500)} libres en el disco.")); return; }
            if (choice == 1) Host.Settings.Update(x => x.KeepAllCovers = true); // Desde ya: si se cierra LinkPulse a medias, seguirá al abrirlo.
            int added;
            try { (added, _) = await Host.UpdateCatalogAsync(new Progress<string>(t => CatalogNote.Text = t), all: choice == 1); }
            finally { if (choice == 1 && Host.Settings.Current.KeepAllCovers) KeepCovers(); } // Aunque el catálogo falle, las portadas de los juegos que ya hay sí se guardan.
            ShowCatalog();
            CatalogNote.Text = (added == 0 ? Tr("No hay juegos nuevos. ") : added == 1 ? Tr("1 juego nuevo. ") : Tf($"{added} juegos nuevos. ")) + CatalogNote.Text;
        }
        catch (Exception ex) { Log.Error("Actualizar catálogo", ex); CatalogNote.Text = Tr("No se pudo actualizar; la biblioteca sigue igual. ") + ex.Message; }
        finally { CatalogButton.IsEnabled = true; }
    }

    /// <summary>Lo que ocupa de media una portada del catálogo.</summary>
    private const int CoverKb = 79;
    private static string Size(double megas) => megas >= 1000 ? Tf($"{megas / 1024:0.0} GB") : Tf($"{Math.Max(1, megas):0} MB");

    private static bool _telling; // Un solo aviso aunque se pida dos veces.
    private async void KeepCovers()
    {
        if (_telling) { _ = Host.KeepAllCoversAsync(); return; }
        _telling = true;
        var window = Window.GetWindow(this); // Puede terminar con otra página delante.
        try
        {
            var added = await Host.KeepAllCoversAsync();
            Toast.Show(window, Tr("Portadas guardadas"), added == 0 ? Tr("Ya las tenías todas.") : Tf($"{added:N0} portadas nuevas. Ya se ven sin Internet."));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("Portadas del catálogo a medias: " + ex.Message); Toast.Show(window, Tr("Descarga de portadas a medias"), ex.Message + " " + Tr("Lo descargado se conserva; seguirá sola más tarde.")); }
        finally { _telling = false; }
        ShowCache();
    }

    private async void StopCovers(object s, RoutedEventArgs e) { await Host.StopCoversAsync(); ShowCache(); }

    private int _coverStep = -1;
    private void ShowCovers()
    {
        var p = Host.CoversProgress;
        var step = p is null ? -1 : p.Done / 500;
        if (step != _coverStep) { _coverStep = step; ShowCache(); } // Lo que ocupa, de vez en cuando.
        var hidden = CoversPanel.Visibility != Visibility.Visible;
        CoversPanel.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        if (p is null) return;
        if (hidden) Motion.Enter(CoversPanel, 8);
        Motion.Fill(CoversBar, (double)p.Done / p.Total);
        var spent = (Environment.TickCount64 - p.Since) / 1000.0;
        CoversNote.Text = p.Waiting ? Tf($"Guardadas {p.Done:N0} de {p.Total:N0}. Sin conexión: seguirá sola en cuanto vuelva.") : Tf($"Guardando portadas: {p.Done:N0} de {p.Total:N0}.") + (p.Done < 50 || spent < 5 ? "" : " " + Tf($"Quedan unos {Math.Max(1, Math.Round(spent / p.Done * (p.Total - p.Done) / 60)):0} min."));
    }

    private void ShowCatalog() => CatalogNote.Text = Tf($"{Host.Library.Count:N0} juegos guardados en este equipo. Datos y portadas de la web de Nintendo Europa.") +
        (Host.Settings.Current.LastCatalogUpdateUtc is { } t ? Tf($" Actualizado el {t.ToLocalTime():d}.") : "");

    private async void ShowCache()
    {
        var size = Size(await Task.Run(Host.Covers.SizeBytes) / 1048576.0);
        var all = Host.Settings.Current.KeepAllCovers;
        CacheNote.Text = Tf($"Ocupan {size}.") + (all ? " " + Tr("Las de todo el catálogo se guardan para siempre, sin límite de tamaño.") : "");
        if (!_limitEdited) CacheLimit.Text = Host.Settings.Current.CoverCacheLimitMb.ToString();
        CacheLimitPanel.Visibility = all ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void ClearCache(object s, RoutedEventArgs e)
    {
        if (Host.Settings.Current.KeepAllCovers)
        {
            if (!Ask.Confirm(this, Tr("¿Borrar todas las portadas?"), Tr("Se quitan las de todo el catálogo. Para verlas sin Internet tendrás que descargarlas otra vez."), Tr("Borrar"))) return;
            var limit = Host.Settings.Current.CoverCacheLimitMb;
            await Host.StopCoversAsync();
            Host.Settings.Update(x => x.CoverCacheLimitMb = limit);
        }
        await Task.Run(Host.Covers.Clear);
        ShowCache();
    }
    private void OpenData(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(Host.Paths.Root) { UseShellExecute = true });
}
