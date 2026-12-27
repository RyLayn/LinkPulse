using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Personal;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

/// <summary>Cuadrícula virtualizada: solo existen las filas visibles, aunque haya más de 20.000 juegos.</summary>
public partial class LibraryPage : UserControl, IPage
{
    private static readonly (string Text, LibraryFilter Filter)[] FilterItems =
    [
        ("Todos", LibraryFilter.All), ("Switch 2", LibraryFilter.Switch2), ("Switch", LibraryFilter.Switch), ("Favoritos", LibraryFilter.Favorites), ("Novedades", LibraryFilter.NewReleases), ("Próximos", LibraryFilter.Upcoming),
        ("Recientes", LibraryFilter.Recent), ("Más utilizados", LibraryFilter.MostUsed), ("Añadidos por mí", LibraryFilter.Custom)
    ];

    public static readonly DependencyProperty CardWidthProperty = DependencyProperty.Register(nameof(CardWidth), typeof(double), typeof(LibraryPage), new PropertyMetadata(170.0));
    public static readonly DependencyProperty CoverSizeProperty = DependencyProperty.Register(nameof(CoverSize), typeof(double), typeof(LibraryPage), new PropertyMetadata(154.0));
    public static readonly DependencyProperty CoverPixelsProperty = DependencyProperty.Register(nameof(CoverPixels), typeof(int), typeof(LibraryPage), new PropertyMetadata(240));
    /// <summary>Tamaño al que se leen las portadas, por escalones: nítidas también con portadas grandes o la pantalla ampliada.</summary>
    public int CoverPixels { get => (int)GetValue(CoverPixelsProperty); set => SetValue(CoverPixelsProperty, value); }
    public double CardWidth { get => (double)GetValue(CardWidthProperty); set => SetValue(CardWidthProperty, value); }
    public double CoverSize { get => (double)GetValue(CoverSizeProperty); set => SetValue(CoverSizeProperty, value); }

    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(180) };
    private LibraryFilter _filter = LibraryFilter.All;
    private IReadOnlyList<Game> _games = [];
    private int _columns;

    public LibraryPage()
    {
        InitializeComponent();
        Localize.Apply(this);
        foreach (var (icon, name, view) in new[] { ("\uE8A9", Tr("Cuadrícula"), LibraryView.Grid), ("\uE8FD", Tr("Lista compacta"), LibraryView.List), ("\uE91B", Tr("Portadas grandes"), LibraryView.Covers) })
        {
            var b = new RadioButton { Content = icon, ToolTip = name, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), Style = (Style)FindResource("Chip"), GroupName = "vista", IsChecked = App.Host.Settings.Current.LibraryView == view, Margin = new Thickness(0, 0, 4, 0) };
            System.Windows.Automation.AutomationProperties.SetName(b, name);
            b.Checked += (_, _) => { App.Host.Settings.Update(s => s.LibraryView = view); ShowView(); Layout(force: true); Motion.Enter(Rows, 10); };
            Views.Children.Add(b);
        }
        ShowView();
        BuildTabs();
        ShowConditions();
        SizeChanged += (_, _) => Adapt();
        _typing.Tick += (_, _) => { _typing.Stop(); Reload(scrollToTop: true); };
    }

    /// <summary>Un filtro de serie, una lista del usuario o uno de sus filtros guardados.</summary>
    private sealed record Tab(string Key, string Text, LibraryFilter Base, GameList? List = null, GameFilter? Saved = null);
    private List<Tab> _tabs = [];
    private Tab _tab = new("", "", LibraryFilter.All);
    /// <summary>Condiciones que se suman al filtro elegido.</summary>
    private GameFilter _extra = new();
    private IReadOnlyList<GameList> _lists = [];
    private IReadOnlyList<GameFilter> _saved = [];
    private bool _filling;

    private void ShowView() => Rows.ItemTemplate = (DataTemplate)FindResource(App.Host.Settings.Current.LibraryView switch { LibraryView.List => "RowList", LibraryView.Covers => "RowCovers", _ => "RowGrid" });

    private void BuildTabs()
    {
        var data = App.Host.Personal.Data;
        (_lists, _saved) = (data.Lists, data.Filters);
        _tabs = [.. FilterItems.Select(f => new Tab(f.Filter.ToString(), Tr(f.Text), f.Filter)), .. _lists.Select(l => new Tab("lista:" + l.Id, l.Name, LibraryFilter.All, List: l)), .. _saved.Select(f => new Tab("filtro:" + f.Id, f.Name, LibraryFilter.All, Saved: f))];
        var chosen = _tabs.Find(t => t.Key == _tab.Key) ?? _tabs[0];
        _filling = true;
        Filters.Children.Clear();
        FilterBox.Items.Clear();
        foreach (var t in _tabs)
        {
            object Face() => t.List is { } l ? Form.Named(l.Icon, l.Name, Controls.Icon.Tint(l.Color)) : t.Saved is not null ? Glyphed("\uE71C", t.Text) : t.Text;
            var chip = new RadioButton { Content = Face(), Style = (Style)FindResource("Chip"), GroupName = "filtro", IsChecked = t == chosen };
            System.Windows.Automation.AutomationProperties.SetName(chip, t.Text);
            chip.Checked += (_, _) => Select(t);
            Filters.Children.Add(chip);
            FilterBox.Items.Add(new ComboBoxItem { Content = Face() });
        }
        var add = Form.Button(Tr("+ Lista"), "Link", () => NewList(this, new RoutedEventArgs()));
        (add.ToolTip, add.Margin) = (Tr("Nueva lista…"), new Thickness(0, 0, 0, 8));
        Filters.Children.Add(add);
        FilterBox.SelectedIndex = _tabs.IndexOf(chosen);
        _filling = false;
        Take(chosen);
    }

    private static StackPanel Glyphed(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Children = { new TextBlock { Text = glyph, FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) }, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } }
    };

    /// <summary>Adopta la pestaña: entre las de serie se conservan las condiciones; una lista o un filtro guardado traen las suyas.</summary>
    private void Take(Tab t)
    {
        var plain = _tab is { List: null, Saved: null };
        if (t.Saved is { } f) _extra = f;
        else if (t.List is not null) { if (t.Key != _tab.Key) _extra = new(); }
        else if (!plain) _extra = new();
        if (_extra.List is { } gone && _lists.All(l => l.Id != gone)) _extra = _extra with { List = null };
        (_tab, _filter) = (t, t.Base);
        Sort.IsEnabled = _filter is not (LibraryFilter.Recent or LibraryFilter.MostUsed or LibraryFilter.NewReleases or LibraryFilter.Upcoming); // Esos cuatro ya tienen su propio orden.
        EditTab.Visibility = t.List is null ? Visibility.Collapsed : Visibility.Visible;
        EditTab.Content = Tr("Cambiar lista…");
    }

    private void Select(Tab t)
    {
        if (_filling) return;
        Take(t);
        FilterBox.SelectedIndex = _tabs.IndexOf(t);
        ShowConditions();
        Reload(scrollToTop: true);
    }

    /// <summary>Cambiaron las listas, los filtros o lo propio de algún juego.</summary>
    public void ReloadPersonal()
    {
        var data = App.Host.Personal.Data;
        if (!data.Lists.SequenceEqual(_lists) || !data.Filters.SequenceEqual(_saved)) { BuildTabs(); ShowConditions(); }
        if (_tab.List is not null || _extra.List is not null) Reload();
    }

    public void ChooseList(string id) => Pick(_tabs.FindIndex(t => t.List?.Id == id));

    private void ShowConditions()
    {
        _filling = true;
        void Fill(ComboBox box, int selected, params IEnumerable<string> items) { box.Items.Clear(); foreach (var i in items) box.Items.Add(new ComboBoxItem { Content = i }); box.SelectedIndex = Math.Max(0, selected); }
        Fill(ByPlatform, _extra.Platform, Tr("Cualquier consola"), "Nintendo Switch", "Nintendo Switch 2");
        Fill(ByState, _extra.State is { } s ? (int)s + 1 : 0, [Tr("Cualquier estado"), .. Enum.GetValues<CardState>().Select(GameCard.Label)]);
        Fill(ByStars, _extra.Stars, [Tr("Cualquier puntuación"), .. Enumerable.Range(1, 5).Select(n => n == 5 ? "★★★★★" : Tf($"{new string('★', n)} o más"))]);
        Fill(ByList, _extra.List is null ? 0 : _lists.ToList().FindIndex(l => l.Id == _extra.List) + 1, [Tr("Cualquier lista"), .. _lists.Select(l => l.Name)]);
        ByList.Visibility = _tab.List is null && _lists.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ByFavorite.IsChecked = _extra.Favorites;
        _filling = false;
        ShowActive();
    }

    private void ShowActive()
    {
        var count = new[] { _extra.Platform != 0, _extra.State is not null, _extra.Stars > 0, _extra.List is not null, _extra.Favorites }.Count(x => x);
        FilterButton.Content = Glyphed("\uE71C", count == 0 ? Tr("Filtros") : Tf($"Filtros ({count})"));
        FilterButton.SetResourceReference(ForegroundProperty, count == 0 ? "Text" : "AccentText");
        System.Windows.Automation.AutomationProperties.SetName(FilterButton, count == 0 ? Tr("Filtros") : Tf($"Filtros ({count})"));
        KeepFilter.Content = _tab.Saved is null ? Tr("Guardar filtro…") : Tr("Guardar cambios");
        KeepFilter.IsEnabled = !_extra.IsEmpty && (_tab.Saved is null ? _tab.List is null : _extra != _tab.Saved);
        DropFilter.Visibility = _tab.Saved is null ? Visibility.Collapsed : Visibility.Visible;
        ClearFilter.IsEnabled = count > 0;
    }

    private void ToggleConditions(object s, RoutedEventArgs e)
    {
        var open = Conditions.Visibility != Visibility.Visible;
        Conditions.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        if (open) Motion.Enter(Conditions, -8);
    }

    private void OnCondition(object s, RoutedEventArgs e)
    {
        if (_filling) return;
        _extra = _extra with
        {
            Platform = Math.Max(0, ByPlatform.SelectedIndex), State = ByState.SelectedIndex > 0 ? (CardState)(ByState.SelectedIndex - 1) : null, Stars = Math.Max(0, ByStars.SelectedIndex),
            List = ByList.SelectedIndex > 0 ? _lists[ByList.SelectedIndex - 1].Id : null, Favorites = ByFavorite.IsChecked == true
        };
        ShowActive();
        Reload(scrollToTop: true);
    }

    private void SaveFilter(object s, RoutedEventArgs e)
    {
        if (_tab.Saved is { } known) { App.Host.Personal.Save(_extra with { Id = known.Id, Name = known.Name, Order = known.Order }); return; }
        if (PersonalDialogs.AskName(this, Tr("Guardar filtro")) is not { } name) return;
        // Lo que ya filtraba la pestaña elegida entra en el filtro, si es una condición.
        var f = _extra with { Id = PersonalStore.NewId(), Name = name, Order = PersonalStore.Now, Favorites = _extra.Favorites || _filter == LibraryFilter.Favorites, Platform = _extra.Platform != 0 ? _extra.Platform : _filter switch { LibraryFilter.Switch => 1, LibraryFilter.Switch2 => 2, _ => 0 } };
        App.Host.Personal.Save(f);
        ReloadPersonal();
        Pick(_tabs.FindIndex(t => t.Saved?.Id == f.Id));
    }

    private void RemoveFilter(object s, RoutedEventArgs e)
    {
        if (_tab.Saved is not { } f || !Ask.Confirm(this, Tf($"¿Eliminar el filtro «{f.Name}»?"), Tr("Los juegos no cambian."), Tr("Eliminar"))) return;
        App.Host.Personal.Remove(f);
        ReloadPersonal();
        Reload(scrollToTop: true);
    }

    private void ClearConditions(object s, RoutedEventArgs e) { _extra = new(); ShowConditions(); Reload(scrollToTop: true); }

    private void NewList(object s, RoutedEventArgs e)
    {
        if (PersonalDialogs.List(this) is not { } made) return;
        ReloadPersonal();
        ChooseList(made.Id);
    }

    private void EditSelected(object s, RoutedEventArgs e) { if (_tab.List is { } l) { PersonalDialogs.List(this, l); ReloadPersonal(); Reload(); } }

    private void Pick(int index) { if (index >= 0) { Search.Text = ""; _typing.Stop(); _toTop = !IsLoaded; ((RadioButton)Filters.Children[index]).IsChecked = true; } }

    /// <summary>En poco espacio los filtros pasan a una lista desplegable para dejar sitio a las portadas.</summary>
    private void Adapt()
    {
        var (narrow, small) = (ActualWidth < 620, ActualWidth < 700 || ActualHeight < 540);
        Root.Margin = new Thickness(narrow ? 20 : 32, ActualHeight < 540 ? 16 : 28, narrow ? 10 : 20, 0);
        Header.Margin = new Thickness(0, 0, 0, ActualHeight < 540 ? 10 : 16);
        Filters.Visibility = small ? Visibility.Collapsed : Visibility.Visible;
        FilterBox.Visibility = small ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumnSpan(SearchPanel, small ? 2 : 1);
        Grid.SetRow(Sort, small ? 1 : 0);
        Sort.Margin = small ? new Thickness(8, 8, 0, 0) : new Thickness(12, 0, 0, 0);
        Sort.Width = small ? 150 : 170;
    }

    private void OnFilterBox(object s, SelectionChangedEventArgs e)
    {
        if (!_filling && FilterBox.SelectedIndex >= 0 && Filters.Children[FilterBox.SelectedIndex] is RadioButton { IsChecked: not true } chip) chip.IsChecked = true;
    }

    public void FocusSearch() { Search.Focus(); Search.SelectAll(); }
    /// <summary>Muestra uno de los filtros, como si se pulsara.</summary>
    public void Choose(LibraryFilter filter) { _extra = new(); Pick(Array.FindIndex(FilterItems, f => f.Filter == filter)); ShowConditions(); }
    /// <summary>La página conserva su desplazamiento: al llegar desde Inicio se empieza por arriba.</summary>
    private bool _toTop;
    public void Refresh() { }
    public void Tick() { }
    public void Reload() => Reload(scrollToTop: false);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Reload(_toTop);
        _toTop = false;
        Search.Focus();
    }

    private void Reload(bool scrollToTop)
    {
        if (!IsLoaded) return;
        _games = App.Host.Library.Query(Search.Text, _filter, (LibrarySort)Math.Max(0, Sort.SelectedIndex));
        var wanted = _tab.List is { } mine ? _extra with { List = mine.Id } : _extra;
        if (!wanted.IsEmpty)
        {
            var cards = wanted.State is null && wanted.Stars == 0 ? [] : App.Host.History.Cards().ToDictionary(c => c.GameId);
            _games = [.. _games.Where(wanted.Matches(cards, App.Host.Personal.Data.Games))];
        }
        if (!App.Host.Library.Loaded) { CountText.Text = Tr("Cargando juegos…"); return; } // Avisa al terminar.
        CountText.Text = _games.Count == 1 ? Tr("1 juego") : Tf($"{_games.Count:N0} juegos");
        Empty.Visibility = _games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyAdd.Visibility = Search.Text.Length > 0 || _filter == LibraryFilter.Custom ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = Search.Text.Length > 0 ? Tf($"No hay ningún juego que coincida con «{Search.Text.Trim()}». Puedes añadirlo tú.")
            : !_extra.IsEmpty ? Tr("Ningún juego cumple estas condiciones.")
            : _tab.List is not null ? Tr("Esta lista está vacía. Haz clic derecho en cualquier juego para añadirlo.")
            : _filter switch
        {
            LibraryFilter.Favorites => Tr("Haz clic derecho en un juego para añadirlo a favoritos."),
            LibraryFilter.Recent or LibraryFilter.MostUsed => Tr("Aquí aparecerán los juegos que publiques."),
            LibraryFilter.NewReleases or LibraryFilter.Upcoming => Tr("No hay fechas que mostrar. Actualiza el catálogo en Configuración."),
            LibraryFilter.Custom => Tr("Todavía no has añadido ningún juego."),
            _ => Tr("La biblioteca está vacía. Actualiza el catálogo en Configuración.")
        };
        Layout(force: true);
        if (scrollToTop) Motion.Enter(Rows, 8);
        if (scrollToTop) (Rows.Template.FindName("Scroll", Rows) as ScrollViewer)?.ScrollToTop();
    }

    private void Layout(bool force)
    {
        var width = Rows.ActualWidth - 22;
        if (width < 100) return;
        var (view, scale) = (App.Host.Settings.Current.LibraryView, App.Host.Settings.Current.CoverScale);
        var tile = view switch
        {
            LibraryView.List => 380,
            LibraryView.Covers => scale switch { CoverScale.Small => 220, CoverScale.Large => 360, _ => 280 },
            _ => scale switch { CoverScale.Small => 132, CoverScale.Large => 226, _ => 172 }
        };
        var columns = Math.Max(view == LibraryView.List ? 1 : 2, (int)(width / tile));
        CardWidth = Math.Floor(width / columns);
        CoverSize = CardWidth - 16;
        CoverPixels = ((view == LibraryView.List ? 46 : CoverSize) * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX * ThemeManager.Zoom) switch { <= 125 => 120, <= 250 => 240, <= 340 => 330, _ => 500 };
        if (columns == _columns && !force) return;
        // Al cambiar el número de columnas se sigue viendo la misma parte de la lista.
        var scroll = columns != _columns ? Rows.Template.FindName("Scroll", Rows) as ScrollViewer : null;
        var place = scroll is { ExtentHeight: > 0 } ? scroll.VerticalOffset / scroll.ExtentHeight : 0;
        _columns = columns;
        Rows.ItemsSource = _games.Chunk(columns).ToArray();
        if (place > 0) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => scroll!.ScrollToVerticalOffset(place * scroll.ExtentHeight));
    }

    /// <summary>Prepara las dos pantallas siguientes en el sentido en que se va, y la anterior: al llegar, las portadas ya están.</summary>
    private void OnScroll(object s, ScrollChangedEventArgs e)
    {
        if (e.OriginalSource is not ScrollViewer { ExtentHeight: > 0 } scroll || scroll.TemplatedParent != Rows || Rows.ItemsSource is not Game[][] rows || rows.Length == 0) return;
        var height = scroll.ExtentHeight / rows.Length;
        var (first, last) = ((int)(scroll.VerticalOffset / height), (int)((scroll.VerticalOffset + scroll.ViewportHeight) / height));
        var (page, down) = (last - first + 1, e.VerticalChange >= 0);
        IEnumerable<int> below = Enumerable.Range(last + 1, down ? page * 2 : page), above = Enumerable.Range(1, down ? page : page * 2).Select(n => first - n);
        Controls.CoverLoader.Prepare((down ? below.Concat(above) : above.Concat(below)).Where(n => n >= 0 && n < rows.Length).SelectMany(n => rows[n]).Select(g => (g.CoverUrl, g.AltCoverUrl)), CoverPixels, page * _columns);
    }

    private void OnSize(object s, SizeChangedEventArgs e) => Layout(force: false);
    private void OnFilter(object s, SelectionChangedEventArgs e) => Reload(scrollToTop: true);

    private void OnSearch(object s, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _typing.Stop();
        _typing.Start();
    }

    private void Play(object s, RoutedEventArgs e)
    {
        App.Host.Activity.Play((Game)((FrameworkElement)s).DataContext);
        ((MainWindow)Window.GetWindow(this)!).OpenHome();
    }

    private void AddGame(object s, RoutedEventArgs e) => new GameEditDialog(null, Search.Text.Trim()) { Owner = Window.GetWindow(this) }.ShowDialog();

    /// <summary>Submenús para poner el juego en listas y darle un perfil, sin abrir su ficha.</summary>
    private void AddLists(ContextMenu menu, Game game)
    {
        var store = App.Host.Personal;
        var (data, own) = (store.Data, store.Data.Own(game.Id));
        var lists = new MenuItem { Header = Tr("Listas") };
        foreach (var l in data.Lists)
        {
            var i = new MenuItem { Header = new TextBlock { Text = l.Name }, IsChecked = own.Lists.Contains(l.Id), Icon = Controls.Icon.Make(l.Icon, 15, Controls.Icon.Tint(l.Color)) };
            if (i.IsChecked) i.InputGestureText = "✓";
            i.Click += (_, _) => store.Save(game.Id, own with { Lists = own.Lists.Contains(l.Id) ? [.. own.Lists.Where(x => x != l.Id)] : [.. own.Lists, l.Id] });
            lists.Items.Add(i);
        }
        if (lists.Items.Count > 0) lists.Items.Add(new Separator());
        var add = new MenuItem { Header = Tr("Nueva lista…") };
        add.Click += (_, _) => { if (PersonalDialogs.List(this) is { } made) store.Save(game.Id, store.Data.Own(game.Id) is var now ? now with { Lists = [.. now.Lists, made.Id] } : now); };
        lists.Items.Add(add);
        menu.Items.Add(lists);
        var profiles = new MenuItem { Header = Tr("Perfil de Discord") };
        foreach (var (name, id) in data.Profiles.Select(p => (p.Shown, (string?)p.Id)).Prepend((Tr("El de siempre"), null)))
        {
            var i = new MenuItem { Header = new TextBlock { Text = name } };
            if (own.Profile == id) i.InputGestureText = "✓";
            i.Click += (_, _) => store.Save(game.Id, own with { Profile = id });
            profiles.Items.Add(i);
        }
        menu.Items.Add(profiles);
    }

    private void BuildMenu(object sender, ContextMenuEventArgs e)
    {
        var button = (Button)sender;
        var game = (Game)button.DataContext;
        var lib = App.Host.Library;
        var menu = button.ContextMenu!;
        menu.Items.Clear();
        void Add(string text, Action action) { var i = new MenuItem { Header = text }; i.Click += (_, _) => action(); menu.Items.Add(i); }
        Add(Tr("Publicar en Discord"), () => Play(button, e));
        Add(game.IsFavorite ? Tr("Quitar de favoritos") : Tr("Añadir a favoritos"), () => { lib.SetFavorite(game, !game.IsFavorite); Reload(); });
        Add(Tr("Ficha del juego…"), () => GameCardDialog.Open(this, game));
        AddLists(menu, game);
        Add(Tr("Editar información y portada…"), () => new GameEditDialog(game) { Owner = Window.GetWindow(this) }.ShowDialog());
        if (game.IsEdited) Add(Tr("Restaurar datos originales"), () => lib.RestoreOriginal(game));
        if (game.IsCustom) Add(Tr("Eliminar juego…"), () =>
        {
            if (Ask.Confirm(this, Tf($"¿Eliminar {game.Title}?"), Tr("Se quitará de la biblioteca. Las partidas ya jugadas siguen en el historial."), Tr("Eliminar"))) lib.DeleteCustom(game);
        });
    }
}
