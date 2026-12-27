using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

public partial class HomePage : UserControl, IPage
{
    private string? _describedId;
    private string? _recentKey, _favoritesKey;
    private (string?, ActivityStatus)? _playedKey;
    private string? _shownId;
    private (StatusInfo, StatusInfo, StatusInfo)? _status;
    /// <summary>Juego al que pertenece lo escrito en el mensaje.</summary>
    private string? _noteGame;
    private bool _filling;

    public HomePage()
    {
        InitializeComponent();
        Localize.Apply(this);
        SizeChanged += (_, _) => Adapt();
        foreach (var mode in Enum.GetValues<ConsoleMode>())
        {
            var chip = new RadioButton { Content = PlayDetail.Label(mode), Tag = mode, Style = (Style)FindResource("Chip"), GroupName = "consola" };
            chip.SetResourceReference(BackgroundProperty, "Raised");
            chip.Checked += (_, _) => { if (!_filling) SetDetail(d => d with { Mode = mode }); };
            Modes.Children.Add(chip);
        }
        foreach (var n in Enumerable.Range(1, 8)) Players.Items.Add(n == 1 ? Tr("Solo yo") : Tf($"{n} jugadores"));
        Loaded += (_, _) => App.Host.History.Changed += OnHistory;
        Unloaded += (_, _) => App.Host.History.Changed -= OnHistory;
    }

    /// <summary>Desde el móvil se pueden borrar o recibir partidas con esta página a la vista.</summary>
    private void OnHistory() => Dispatcher.BeginInvoke(() => { _playedKey = null; Refresh(); });

    /// <summary>Reparte el espacio según el tamaño de la ventana: la portada crece o encoge y los bloques pasan de fila a columna.</summary>
    private void Adapt()
    {
        var pad = ActualWidth < 620 ? 20 : 32;
        Root.Margin = new Thickness(pad, ActualHeight < 560 ? 18 : 28, pad, 28);
        var width = Math.Min(ActualWidth - 2 * pad, Root.MaxWidth);
        Cover.Width = Cover.Height = Math.Clamp(Math.Min(width * 0.29, ActualHeight * 0.42), 140, 380);
        GameTitle.FontSize = width < 640 ? 23 : width < 1000 ? 28 : 34;
        Clock.FontSize = width < 640 || ActualHeight < 560 ? 34 : 46;
        var column = width < 400; // Portada arriba y texto debajo.
        Place(Info, column);
        Info.Margin = column ? new Thickness(0, 16, 0, 0) : new Thickness(width < 640 ? 20 : 28, 0, 0, 0);
        StatusPanel.Margin = Lower.Margin = new Thickness(0, width < 640 ? 20 : 28, 0, 0);
        StatusGrid.Columns = width < 560 ? 1 : 3;
        foreach (FrameworkElement e in StatusGrid.Children) e.Margin = StatusMargin;
        var stacked = width < 760;
        Place(RecentPanel, stacked);
        RecentPanel.Margin = stacked ? new Thickness(0, 22, 0, 0) : new Thickness(28, 0, 0, 0);
        PreviewColumn.Width = stacked ? new GridLength(1, GridUnitType.Star) : new GridLength(width * 0.4);
        RecentColumn.Width = stacked ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    private Thickness StatusMargin => StatusGrid.Columns == 1 ? new(0, 5, 0, 5) : new(0, 0, 18, 0);

    /// <summary>Debajo del bloque anterior o a su derecha.</summary>
    private static void Place(UIElement e, bool below)
    {
        Grid.SetRow(e, below ? 1 : 0);
        Grid.SetColumn(e, below ? 0 : 1);
        Grid.SetColumnSpan(e, below ? 2 : 1);
    }

    private MainWindow Main => (MainWindow)Window.GetWindow(this)!;

    public void Refresh()
    {
        var h = App.Host;
        var a = h.Activity;
        var game = a.Game;
        var (playing, stopped) = (a.Status == ActivityStatus.Playing, a.Status == ActivityStatus.Stopped);

        SetupBanner.Visibility = Show(h.Discord.State == DiscordState.InvalidApplicationId);
        UpdateBanner.Visibility = Show(h.Settings.Current.CheckUpdates && h.NewVersion is { } v && v != h.Settings.Current.DismissedVersion);
        UpdateTitle.Text = Tf($"LinkPulse {h.NewVersion} ya está disponible");
        (UpdateNow.Content, UpdateNow.IsEnabled) = h.UpdateProgress is { } done ? (Tf($"Descargando {done:P0}"), false) : (AppHost.CanUpdate ? Tr("Actualizar") : Tr("Descargar"), true);
        BannerButton.Visibility = Show(h.Settings.Current.DiscordApplicationId.Length > 0); // Solo ayuda a quien puso su propia aplicación.
        // Solo cuando hace falta: Discord cerrado y sin cuenta, o con el permiso caducado.
        Account.Visibility = Show(AccountCard.Available && !h.Discord.UsesAccount && (h.Discord.State is DiscordState.DiscordNotRunning or DiscordState.NotResponding || h.Account.State == AccountState.Expired));
        Account.Refresh();
        StateLabel.Text = game is null ? Tr("Ningún juego seleccionado") : a.Status switch { ActivityStatus.Playing => Tr("Jugando ahora"), ActivityStatus.Paused => Tr("En pausa"), _ => Tr("Actividad detenida") };
        GameTitle.Text = game?.Title ?? Tr("Elige un juego de la biblioteca");
        // Solo al cambiar de juego: esta página se actualiza a menudo, también sin ningún juego elegido.
        var id = game?.Id ?? "";
        if (_shownId is not null && _shownId != id && game is not null) { Motion.Settle(Cover); Motion.Settle(GameTitle); }
        _shownId = id;
        (Cover.Url, Cover.AltUrl, Cover.Title) = (a.PublishedCover ?? game?.CoverUrl, game?.AltCoverUrl, game?.Title ?? Tr("Elige un juego"));
        Clock.Visibility = Show(!stopped);
        StopButton.Visibility = PauseButton.Visibility = Show(!stopped);
        PauseButton.Content = playing ? Tr("Pausar") : Tr("Reanudar");
        RepublishButton.Visibility = Show(stopped && game is not null);
        ChooseButton.Content = game is null ? Tr("Abrir biblioteca") : Tr("Elegir otro juego");
        LoadDescription(game);
        if (_playedKey != (game?.Id, a.Status))
        {
            _playedKey = (game?.Id, a.Status);
            var (sessions, total) = game is null ? default : h.History.TotalFor(game.Id);
            Played.Visibility = Show(sessions > 0);
            Played.Text = Tf($"{(stopped ? Tr("Has jugado") : Tr("Antes habías jugado"))} {PlayClock.Words(total)} en {(sessions == 1 ? Tr("1 sesión") : Tf($"{sessions} sesiones"))}.");
        }

        ModePanel.Visibility = ExtraPanel.Visibility = Show(game is not null);
        FillDetail(a.Detail);
        ModeNote.Text = a.Detail.Mode switch
        {
            ConsoleMode.Auto => a.Docked ? Tr("Ahora: dock, según la capturadora.") : Tr("Ahora: portátil. Cambia a dock en cuanto la capturadora reciba la consola."),
            ConsoleMode.Hidden => Tr("Tu perfil no dirá cómo juegas."),
            _ => Tr("Elegido por ti.")
        };

        var status = (StatusText.Discord(h.Discord), StatusText.Mode(h.Capture), StatusText.Signal(h.Capture));
        if (_status != status)
        {
            _status = status;
            StatusGrid.Children.Clear();
            StatusGrid.Children.Add(StatusView("Discord", status.Item1));
            StatusGrid.Children.Add(StatusView(Tr("Modo"), status.Item2));
            StatusGrid.Children.Add(StatusView(Tr("Señal HDMI"), status.Item3));
        }

        RefreshPreview();

        var recent = h.Library.Query(null, LibraryFilter.Recent, LibrarySort.TitleAscending).Take(8).ToList();
        var favorites = h.Library.Query(null, LibraryFilter.Favorites, LibrarySort.TitleAscending).Take(8).ToList();
        static string Key(List<Game> games) => string.Join('|', games.Select(g => g.Id + g.CoverUrl));
        if (Key(recent) is var key && key != _recentKey)
        {
            _recentKey = key;
            Recent.ItemsSource = recent;
            RecentHeader.Visibility = Show(recent.Count > 0);
        }
        if (Key(favorites) is var liked && liked != _favoritesKey)
        {
            _favoritesKey = liked;
            Favorites.ItemsSource = favorites;
            FavoritesHeader.Visibility = Show(favorites.Count > 0);
        }
        FavoritesHeader.Margin = new Thickness(0, recent.Count > 0 ? 18 : 0, 0, 10);
    }

    public void Tick()
    {
        var a = App.Host.Activity;
        Clock.Text = PlayClock.Format(a.Elapsed);
        PreviewTime.Text = a.Status == ActivityStatus.Playing && App.Host.Settings.Current.ShowTime ? Clock.Text : "";
    }

    private void RefreshPreview()
    {
        var h = App.Host;
        var game = h.Activity.Game;
        var asName = h.Discord.LastResult?.GameAsName ?? h.Settings.Current.TitleMode == TitleMode.Automatic;
        (PreviewCover.Url, PreviewCover.AltUrl, PreviewCover.Title) = (h.Activity.PublishedCover, null, "");
        PreviewTitle.Text = game is null ? Tr("Sin juego") : asName ? game.Title : h.Discord.LastResult?.ReturnedName ?? "Nintendo Switch";
        PreviewLine1.Text = asName ? h.Settings.Current.ShownPlatformText : game?.Title;
        // Sin el juego como título, Discord recibe el texto y el detalle en una sola línea.
        PreviewLine2.Text = asName ? "" : h.Activity.DetailText is { } d ? $"{h.Settings.Current.ShownPlatformText}, {char.ToLower(d[0])}{d[1..]}" : h.Settings.Current.ShownPlatformText;
        PreviewLine1.Visibility = Show(game is not null);
        PreviewLine2.Visibility = Show(!asName && game is not null);
        PreviewLine3.Text = h.Activity.DetailText;
        PreviewLine3.Visibility = Show(asName && game is not null && h.Activity.DetailText is not null);
        PreviewNote.Text = h.Activity.Status != ActivityStatus.Playing ? Tr("Ahora mismo no se muestra nada en tu perfil.")
            : h.Discord.Published is null ? h.Discord.State == DiscordState.DiscordNotRunning ? Tr("Pendiente: abre Discord o conecta tu cuenta.") : h.Discord.State == DiscordState.NotResponding ? Tr("Pendiente: reinicia Discord o conecta tu cuenta.") : Tr("Pendiente: se publicará cuando Discord esté conectado.")
            : h.Discord.LastResult is { CoverRegistered: true } ? Tr("Publicado. Discord ha registrado la portada.")
            : h.Activity.PublishedCover is null ? Tr("Publicado sin portada. Edita el juego para añadir una URL de imagen.")
            : h.Discord.UsesAccount ? Tr("Publicado con tu cuenta.")
            : Tr("Publicado. Discord no ha confirmado la portada; compruébala en tu perfil.");
    }

    /// <summary>El móvil también puede cambiarlos. Lo que se está escribiendo no se pisa.</summary>
    private void FillDetail(PlayDetail d)
    {
        _filling = true;
        foreach (RadioButton chip in Modes.Children) chip.IsChecked = (ConsoleMode)chip.Tag == d.Mode;
        Players.SelectedIndex = d.Players <= Players.Items.Count ? d.Players - 1 : -1;
        // El mensaje de un juego no debe pasar al siguiente, aunque el cursor siga en el cuadro.
        var id = App.Host.Activity.Game?.Id;
        if (!Message.IsKeyboardFocused || id != _noteGame) Message.Text = d.Note;
        _noteGame = id;
        _filling = false;
    }

    private static void SetDetail(Func<PlayDetail, PlayDetail> change)
    {
        var d = change(App.Host.Activity.Detail);
        App.Host.Activity.SetDetail(PlayDetail.Clean(d.Mode, d.Players, d.Note));
    }

    private void OnPlayers(object s, SelectionChangedEventArgs e) { if (!_filling && Players.SelectedIndex >= 0) SetDetail(d => d with { Players = Players.SelectedIndex + 1 }); }
    // Al salir del cuadro o pulsar Intro: publicar cada letra agotaría el límite de Discord.
    private void OnMessage(object s, RoutedEventArgs e) { if (_noteGame == App.Host.Activity.Game?.Id) SetDetail(d => d with { Note = Message.Text }); }
    private void OnMessageKey(object s, System.Windows.Input.KeyEventArgs e) { if (e.Key == System.Windows.Input.Key.Enter) OnMessage(s, e); }

    private async void LoadDescription(Game? game)
    {
        Description.Text = game?.Description ?? "";
        Description.Visibility = Show(!string.IsNullOrEmpty(game?.Description)); // Vacía: la quitó el usuario.
        if (game is null || game.Description is not null || game.IsCustom || _describedId == game.Id) return;
        _describedId = game.Id;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            if (await App.Host.Catalog.GetDescriptionAsync(game.Id, timeout.Token) is not { } text) return;
            App.Host.Library.SaveDescription(game, text);
            if (App.Host.Activity.Game?.Id != game.Id) return;
            Description.Text = text;
            Description.Visibility = Visibility.Visible;
        }
        catch (Exception ex) { Log.Warn("Descripción no disponible: " + ex.Message); }
    }

    private StackPanel StatusView(string label, StatusInfo s)
    {
        var title = new DockPanel { Margin = new Thickness(0, 4, 0, 2) };
        title.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = s.Color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
        title.Children.Add(new TextBlock { Text = s.Title, Style = (Style)FindResource("Body"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = s.Title });
        var panel = new StackPanel { Margin = StatusMargin };
        panel.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Note") });
        panel.Children.Add(title);
        panel.Children.Add(new TextBlock { Text = s.Detail, Style = (Style)FindResource("Note") });
        return panel;
    }

    private static Visibility Show(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
    private void Stop(object s, RoutedEventArgs e) => App.Host.Activity.Stop();
    private void Republish(object s, RoutedEventArgs e) => App.Host.Activity.Resume();
    private void PauseOrResume(object s, RoutedEventArgs e) { if (App.Host.Activity.Status == ActivityStatus.Playing) App.Host.Activity.Pause(); else App.Host.Activity.Resume(); }
    private void OpenUpdate(object s, RoutedEventArgs e) => Updater.Run(this);
    private void DismissUpdate(object s, RoutedEventArgs e) => App.Host.DismissUpdate();
    private void OpenLibrary(object s, RoutedEventArgs e) => Main.OpenLibrary();
    private void OpenSettings(object s, RoutedEventArgs e) => Main.OpenSettings();
    private void PlayRecent(object s, RoutedEventArgs e) => App.Host.Activity.Play((Game)((FrameworkElement)s).DataContext);
}
