using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Discord;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

public partial class HomePage : UserControl, IPage
{
    private string? _describedId;
    private string? _recentKey, _favoritesKey;
    private (string?, ActivityStatus, DateTime)? _playedKey;
    private string? _shownId;
    private DateTime _day = DateTime.Today;
    private (int, int, string?, ActivityStatus)? _listsKey;
    private (StatusInfo, StatusInfo, StatusInfo)? _status;
    /// <summary>Juego al que pertenece lo escrito en el mensaje.</summary>
    private string? _noteGame;
    private bool _filling;
    private (int, DateTime, object, object)? _shelvesKey;
    private string? _pendingKey, _newKey, _soonKey;
    private object? _art;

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
        Loaded += (_, _) =>
        {
            App.Host.History.Changed += OnHistory;
            App.Host.Settings.Changed += OnSettings;
            Adapt(); // Antes de la entrada: los bloques deben estar ya en su sitio.
            // Entra por bloques, de arriba abajo.
            var delay = 0;
            foreach (var block in new[] { Hero }.Concat(Top.Children.OfType<FrameworkElement>().Skip(1)).Concat(Blocks.Children.OfType<FrameworkElement>()).Take(6)) Motion.Enter(block, 22, delay += 60);
            Motion.Pop(Cover);
        };
        Unloaded += (_, _) => { App.Host.History.Changed -= OnHistory; App.Host.Settings.Changed -= OnSettings; };
    }

    /// <summary>Desde el móvil se pueden borrar o recibir partidas con esta página a la vista.</summary>
    private void OnHistory() => Dispatcher.BeginInvoke(() => { (_playedKey, _shelvesKey, _listsKey) = (null, null, null); Refresh(); });

    /// <summary>Se ordenaron los bloques, o se eligió otro aspecto.</summary>
    private void OnSettings() => Dispatcher.BeginInvoke(() => { if (IsLoaded) Adapt(); });

    /// <summary>Reparte el espacio según el tamaño de la ventana: la portada crece o encoge y los bloques pasan de fila a columna.</summary>
    private void Adapt()
    {
        if (ActualWidth == 0) return;
        var pad = ActualWidth < 620 ? 20 : 32;
        Root.Margin = new Thickness(pad, ActualHeight < 560 ? 18 : 28, pad, 28);
        var width = Math.Min(ActualWidth - 2 * pad, Root.MaxWidth);
        // Con anchura de sobra, la semana va al lado de la partida; si no, debajo.
        var stacked = width < 760;
        var side = Arrange(width >= 1180, stacked, width < 640 ? 20 : 28);
        WeekColumn.Width = new GridLength(side ? Math.Clamp(width * 0.27, 340, 460) : 0);
        Week.BarArea = side ? 170 : 64;
        var hero = width - (side ? WeekColumn.Width.Value : 0);
        HeroBody.Margin = new Thickness(width < 640 ? 16 : 24);
        Cover.Width = Cover.Height = Math.Clamp(Math.Min(hero * 0.29, ActualHeight * 0.42), 140, 380);
        GameTitle.FontSize = width < 640 ? 23 : width < 1000 ? 28 : 34;
        Clock.FontSize = width < 640 || ActualHeight < 560 ? 34 : 46;
        var column = width < 400; // Portada arriba y texto debajo.
        Place(Info, column);
        Info.Margin = column ? new Thickness(0, 16, 0, 0) : new Thickness(width < 640 ? 20 : 28, 0, 0, 0);
        Info.HorizontalAlignment = HorizontalAlignment.Left;
        Info.MaxWidth = hero > 1000 ? hero * 0.8 - Cover.Width : double.PositiveInfinity;
        ArtEdge.Color = hero > 1000 ? Colors.Black : Color.FromArgb(0x58, 0, 0, 0); // En estrecho hay texto hasta el borde.
        StatusGrid.Columns = width < 560 ? 1 : 3;
        foreach (FrameworkElement e in StatusGrid.Children) e.Margin = StatusMargin;
        PreviewPanel.Width = _paired || stacked ? double.NaN : 620;
        PreviewPanel.HorizontalAlignment = _paired || stacked ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        if (_paired) _pair.ColumnDefinitions[Grid.GetColumn(PreviewPanel)].Width = new GridLength(width * 0.4);
        (_shelfFits, _quickFits) = (Math.Max(1, (int)((width + 8) / 150)), Math.Max(1, (int)((_paired ? width * 0.6 - 28 : width) / 118)));
        foreach (var list in new[] { Pending, NewGames, Soon }.Concat(_lists.Values.Select(l => l.Row))) Fit(list, _shelfFits);
        foreach (var list in new[] { Recent, Favorites }) Fit(list, _quickFits);
    }

    private int _shelfFits = 1, _quickFits = 1;
    private string? _order;
    /// <summary>La vista previa y los recientes comparten fila si van seguidos.</summary>
    private bool _paired;
    private readonly Grid _pair = new();
    private readonly Dictionary<string, (StackPanel Shelf, ItemsControl Row)> _lists = [];

    /// <summary>Coloca los bloques elegidos en su orden. Los ocultos no se crean en pantalla ni se calculan.</summary>
    /// <returns>True si la semana va al lado de la partida.</returns>
    private bool Arrange(bool wide, bool stacked, double gap)
    {
        var lists = App.Host.Personal.Data.Lists;
        var ids = HomeLayout.Of(App.Host.Settings.Current.HomeBlocks, lists.Select(l => l.Id)).Where(b => b.Visible).Select(b => b.Id).ToList();
        var side = wide && ids.FirstOrDefault() == HomeLayout.Week;
        var order = $"{side}|{stacked}|{gap}|{string.Join('|', ids)}";
        if (order == _order) return side;
        var again = _order is not null;
        _order = order;
        Top.Children.Remove(WeekPanel);
        Blocks.Children.Clear();
        _pair.Children.Clear();
        _pair.ColumnDefinitions.Clear();
        _paired = false;
        foreach (var gone in _lists.Keys.Except(ids).ToList()) _lists.Remove(gone);
        if (side) { ids.RemoveAt(0); Top.Children.Add(WeekPanel); Grid.SetColumn(WeekPanel, 1); WeekPanel.Margin = new Thickness(20, 0, 0, 0); }
        for (var i = 0; i < ids.Count; i++)
        {
            FrameworkElement block = BlockOf(ids[i]);
            if (!stacked && i + 1 < ids.Count && (ids[i], ids[i + 1]) is (HomeLayout.Preview, HomeLayout.Recent) or (HomeLayout.Recent, HomeLayout.Preview))
            {
                var next = BlockOf(ids[++i]);
                foreach (var (column, part) in new[] { (0, block), (1, next) })
                {
                    _pair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    Grid.SetColumn(part, column);
                    part.Margin = new Thickness(column * 28, 0, 0, 0);
                    _pair.Children.Add(part);
                }
                (block, _paired) = (_pair, true);
            }
            block.Margin = new Thickness(0, Blocks.Children.Count == 0 ? 20 : gap, 0, 0);
            Blocks.Children.Add(block);
        }
        _shelvesKey = null; // Un estante recién mostrado aún no tiene juegos.
        ShowShelves();
        if (again) foreach (FrameworkElement b in Blocks.Children) Motion.Settle(b);
        return side;
    }

    private FrameworkElement BlockOf(string id)
    {
        switch (id)
        {
            case HomeLayout.Week: return WeekPanel;
            case HomeLayout.Status: return StatusPanel;
            case HomeLayout.Preview: return PreviewPanel;
            case HomeLayout.Recent: return RecentPanel;
            case HomeLayout.Code: return CodePanel;
            case HomeLayout.Pending: return PendingShelf;
            case HomeLayout.New: return NewShelf;
            case HomeLayout.Soon: return SoonShelf;
        }
        if (_lists.TryGetValue(id, out var known)) return known.Shelf;
        var row = new ItemsControl { Focusable = false, ItemTemplate = (DataTemplate)FindResource("Shelf"), ItemsPanel = (ItemsPanelTemplate)FindResource("ShelfRow") };
        var shelf = new StackPanel { Visibility = Visibility.Collapsed, Children = { new DockPanel { Margin = new Thickness(0, 0, 0, 8) }, row } };
        _lists[id] = (shelf, row);
        return shelf;
    }

    private readonly Dictionary<string, string?> _listShown = [];
    private void ShowLists()
    {
        var h = App.Host;
        var data = h.Personal.Data;
        foreach (var list in data.Lists)
        {
            if (!_lists.TryGetValue(HomeLayout.ListPrefix + list.Id, out var x)) { _listShown.Remove(list.Id); continue; }
            var head = (DockPanel)x.Shelf.Children[0];
            if (!Equals(head.Tag, list))
            {
                (head.Tag, var name) = (list, Form.Named(list.Icon, list.Name, Controls.Icon.Tint(list.Color)));
                ((TextBlock)name.Children[1]).Style = (Style)FindResource("H2");
                var all = Form.Button(Tr("Ver todos"), "Link", () => Main.OpenList(list.Id));
                DockPanel.SetDock(all, Dock.Right);
                head.Children.Clear();
                head.Children.Add(all);
                head.Children.Add(name);
            }
            var shown = _listShown.GetValueOrDefault(list.Id);
            if (x.Row.Tag is null) shown = null;
            Fill(x.Row, x.Shelf, [.. data.Games.Where(g => g.Value.Lists.Contains(list.Id)).Select(g => h.Library.Find(g.Key)).OfType<Game>().OrderBy(g => g.Title, StringComparer.CurrentCultureIgnoreCase).Take(16)], _shelfFits, ref shown);
            _listShown[list.Id] = shown;
        }
    }

    private void Customize(object s, RoutedEventArgs e) => PersonalDialogs.Home(this);

    private object? _profilesOf;
    private bool _profilesOwn;
    /// <summary>Un toque cambia de perfil. Si el juego tiene el suyo, se cambia ese.</summary>
    private void ShowProfiles()
    {
        var h = App.Host;
        var (data, game) = (h.Personal.Data, h.Activity.Game);
        var own = game is not null && data.Own(game.Id).Profile is not null;
        var current = data.ProfileFor(game?.Id);
        ProfileNote.Visibility = Show(own);
        ProfileNote.Text = Tr("Este juego tiene su propio perfil: lo que elijas aquí solo cambia este juego.");
        if (!ReferenceEquals(_profilesOf, data) || _profilesOwn != own)
        {
            (_profilesOf, _profilesOwn) = (data, own);
            var key = string.Join('|', data.Profiles.Select(p => p.Id + p.Shown + p.Icon));
            if (!Equals(Profiles.Tag, key))
            {
                Profiles.Tag = key;
                Profiles.Children.Clear();
                foreach (var p in data.Profiles)
                {
                    var chip = new RadioButton { Content = Form.Named(p.Icon, p.Shown), Tag = p.Id, Style = (Style)FindResource("Chip"), GroupName = "perfil" };
                    System.Windows.Automation.AutomationProperties.SetName(chip, Tr("Perfil ") + p.Shown);
                    chip.SetResourceReference(BackgroundProperty, "Raised");
                    chip.Checked += (_, _) => { if (!_filling) UseProfile(p); };
                    Profiles.Children.Add(chip);
                }
                var edit = Form.Mini("\uE70F", Tr("Cambiar este perfil"), () => PersonalDialogs.Profile(this, h.Activity.Profile));
                edit.Margin = new Thickness(0, 0, 0, 8);
                Profiles.Children.Add(edit);
            }
        }
        _filling = true;
        foreach (var chip in Profiles.Children.OfType<RadioButton>()) chip.IsChecked = (string)chip.Tag == current.Id;
        _filling = false;
    }

    private static void UseProfile(PresenceProfile p)
    {
        var h = App.Host;
        if (h.Activity.Game is { } g && h.Personal.Data.Own(g.Id) is { Profile: not null } own) h.Personal.Save(g.Id, own with { Profile = p.Id }); else h.Personal.Use(p);
    }

    private void ShowCode()
    {
        var friend = App.Host.Personal.Data.Friend;
        CodePanel.Visibility = Show(friend.Code.Length > 0);
        (CodeText.Text, CodeShown.IsChecked) = (friend.Code, friend.Show);
    }
    private void ToggleCode(object s, RoutedEventArgs e) => App.Host.Personal.Save(App.Host.Personal.Data.Friend with { Show = CodeShown.IsChecked == true });
    private void CopyCode(object s, RoutedEventArgs e)
    {
        if (!PersonalDialogs.Copy(CodeText.Text)) return;
        CodeCopy.Content = Tr("Copiado");
        Motion.Settle(CodeCopy);
    }

    /// <summary>Solo se crean las portadas que caben en la fila: las demás quedarían ocultas, pero el teclado entraría en ellas.</summary>
    private static void Fit(ItemsControl list, int count)
    {
        if (list.Tag is not IReadOnlyList<Game> all || list.ItemsSource is not ObservableCollection<Game> shown) return;
        count = Math.Min(count, all.Count);
        while (shown.Count > count) shown.RemoveAt(shown.Count - 1);
        while (shown.Count < count) shown.Add(all[shown.Count]);
    }

    private static void Put(ItemsControl list, IReadOnlyList<Game> games, int fits)
    {
        list.Tag = games;
        list.ItemsSource = new ObservableCollection<Game>();
        Fit(list, fits);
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
        StateLabel.Text = game is null ? Greeting() : a.Status switch { ActivityStatus.Playing => Tr("Jugando ahora"), ActivityStatus.Paused => Tr("En pausa"), _ => Tr("Actividad detenida") };
        GameTitle.Text = game?.Title ?? Tr("¿A qué jugamos hoy?");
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
        ChooseButton.Style = (Style)FindResource(game is null ? "BtnPrimary" : "Btn");
        LoadDescription(game);
        ShowArt();
        if (_playedKey != (game?.Id, a.Status, DateTime.Today))
        {
            _playedKey = (game?.Id, a.Status, DateTime.Today);
            var (sessions, total) = game is null ? default : h.History.TotalFor(game.Id);
            Played.Visibility = Show(sessions > 0);
            Played.Text = Tf($"{(stopped ? Tr("Has jugado") : Tr("Antes habías jugado"))} {PlayClock.Words(total)} en {(sessions == 1 ? Tr("1 sesión") : Tf($"{sessions} sesiones"))}.");
            var card = game is null ? null : h.History.Card(game.Id);
            CardLine.Text = card is null ? "" : string.Join("  ", new[] { card.State == CardState.None ? "" : GameCard.Label(card.State), StarBar.Text(card.Rating) }.Where(t => t.Length > 0));
            CardLine.Visibility = Show(CardLine.Text.Length > 0);
            ShowWeek();
        }
        CardButton.Visibility = Show(game is not null);
        ShowShelves();
        ShowProfiles();
        ShowCode();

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

        // Con la consola abierta esta página se actualiza cada segundo: sin cambios no se recorre la biblioteca.
        var lists = (h.Library.Revision, h.Library.FavoritesRevision, game?.Id, a.Status);
        if (_listsKey == lists) return;
        _listsKey = lists;
        var recent = h.Library.Query(null, LibraryFilter.Recent, LibrarySort.TitleAscending).Take(8).ToList();
        var favorites = h.Library.Query(null, LibraryFilter.Favorites, LibrarySort.TitleAscending).Take(8).ToList();
        static string Key(List<Game> games) => string.Join('|', games.Select(g => g.Id + g.CoverUrl));
        if (Key(recent) is var key && key != _recentKey)
        {
            _recentKey = key;
            Put(Recent, recent, _quickFits);
            RecentHeader.Visibility = Show(recent.Count > 0);
        }
        if (Key(favorites) is var liked && liked != _favoritesKey)
        {
            _favoritesKey = liked;
            Put(Favorites, favorites, _quickFits);
            FavoritesHeader.Visibility = Show(favorites.Count > 0);
        }
        FavoritesHeader.Margin = new Thickness(0, recent.Count > 0 ? 18 : 0, 0, 10);
    }

    private static string Greeting() => DateTime.Now.Hour switch { >= 6 and < 13 => Tr("Buenos días"), >= 13 and < 20 => Tr("Buenas tardes"), _ => Tr("Buenas noches") };

    private void ShowArt()
    {
        HeroArt.Opacity = ThemeManager.Palette.IsLight ? 0.34 : 0.46;
        var art = App.Host.Activity.Game is null ? null : ThemeManager.TinyCover;
        if (ReferenceEquals(art, _art)) return;
        _art = art;
        HeroArt.Background = art is null ? null : new ImageBrush(art) { Stretch = Stretch.UniformToFill };
    }

    private void ShowWeek()
    {
        var history = App.Host.History;
        var (sum, days) = (history.Summary(), history.Streak());
        WeekStats.Children.Clear();
        foreach (var (label, value) in new[] { (Tr("Últimos 7 días"), PlayClock.Words(sum.LastSevenDays)), (Tr("Tiempo total"), PlayClock.Words(sum.Total)), (Tr("Racha"), days == 1 ? Tr("1 día") : Tf($"{days} días")) })
        {
            var p = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
            p.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Note") });
            p.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("H2"), FontSize = 19, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            WeekStats.Children.Add(p);
        }
        Week.Show(history.Days(), DateTime.Today);
    }

    /// <summary>Los estantes solo se rehacen si cambian la biblioteca, las fichas o el día.</summary>
    private void ShowShelves()
    {
        var h = App.Host;
        if (!h.Library.Loaded || _shelvesKey == (h.Library.Revision, DateTime.Today, h.Personal.Data.Lists, h.Personal.Data.Games) || _order is null) return;
        _shelvesKey = (h.Library.Revision, DateTime.Today, h.Personal.Data.Lists, h.Personal.Data.Games);
        ShowLists();
        if (PendingShelf.Parent is not null) Fill(Pending, PendingShelf, [.. h.History.Cards().Where(c => c.State == CardState.Pending).OrderByDescending(c => c.At).Select(c => h.Library.Find(c.GameId)).OfType<Game>().Take(16)], _shelfFits, ref _pendingKey);
        if (NewShelf.Parent is not null) Fill(NewGames, NewShelf, h.Shelf(LibraryFilter.NewReleases), _shelfFits, ref _newKey);
        if (SoonShelf.Parent is not null) Fill(Soon, SoonShelf, h.Shelf(LibraryFilter.Upcoming), _shelfFits, ref _soonKey);
    }

    private static void Fill(ItemsControl list, UIElement shelf, IReadOnlyList<Game> games, int fits, ref string? shown)
    {
        var key = string.Join('|', games.Select(g => g.Id + g.CoverUrl));
        if (key == shown) return;
        shown = key;
        Put(list, games, fits);
        shelf.Visibility = Show(games.Count > 0);
        Motion.Cascade(list, delay: 160);
    }

    public void Tick()
    {
        if (_day != DateTime.Today) { _day = DateTime.Today; Refresh(); }
        var a = App.Host.Activity;
        Clock.Text = PlayClock.Format(a.Elapsed);
        PreviewTime.Text = a.Status == ActivityStatus.Playing && a.Profile.ShowTime ? Clock.Text : "";
    }

    private void RefreshPreview()
    {
        var h = App.Host;
        var game = h.Activity.Game;
        var asName = h.Discord.LastResult?.GameAsName ?? h.Settings.Current.TitleMode == TitleMode.Automatic;
        (PreviewCover.Url, PreviewCover.AltUrl, PreviewCover.Title) = (h.Activity.PublishedCover, null, "");
        PreviewTitle.Text = game is null ? Tr("Sin juego") : asName ? game.Title : h.Discord.LastResult?.ReturnedName ?? "Nintendo Switch";
        var (first, second) = h.Activity.Lines;
        PreviewLine1.Text = asName ? first : game?.Title;
        // Sin el juego como título, Discord recibe el texto y el detalle en una sola línea.
        PreviewLine2.Text = asName ? "" : Presence.Join(first, second);
        PreviewLine1.Visibility = Show(game is not null && PreviewLine1.Text?.Length > 0);
        PreviewLine2.Visibility = Show(game is not null && PreviewLine2.Text.Length > 0);
        PreviewLine3.Text = second;
        PreviewLine3.Visibility = Show(asName && game is not null && second.Length > 0);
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
            var english = Lang.English;
            if (await App.Host.Catalog.GetDescriptionAsync(game.Id, timeout.Token) is not { } text || english != Lang.English) return;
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
    private void OpenCard(object s, RoutedEventArgs e) => GameCardDialog.Open(this, (Game)((FrameworkElement)s).DataContext);
    private void OpenOwnCard(object s, RoutedEventArgs e) { if (App.Host.Activity.Game is { } g) GameCardDialog.Open(this, g); }
    private void AllPending(object s, RoutedEventArgs e) => Main.OpenPending();
    private void AllNew(object s, RoutedEventArgs e) => Main.OpenLibrary(LibraryFilter.NewReleases);
    private void AllSoon(object s, RoutedEventArgs e) => Main.OpenLibrary(LibraryFilter.Upcoming);
    private void PlayRecent(object s, RoutedEventArgs e) => App.Host.Activity.Play((Game)((FrameworkElement)s).DataContext);
}
