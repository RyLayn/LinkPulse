using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Library;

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
        foreach (var (text, filter) in FilterItems)
        {
            var chip = new RadioButton { Content = Tr(text), Style = (Style)FindResource("Chip"), GroupName = "filtro", IsChecked = filter == LibraryFilter.All };
            chip.Checked += (_, _) => { _filter = filter; FilterBox.SelectedIndex = Filters.Children.IndexOf(chip); Sort.IsEnabled = filter is not (LibraryFilter.Recent or LibraryFilter.MostUsed or LibraryFilter.NewReleases or LibraryFilter.Upcoming); Reload(scrollToTop: true); }; // Esos cuatro ya tienen su propio orden.
            Filters.Children.Add(chip);
            FilterBox.Items.Add(new ComboBoxItem { Content = Tr(text) });
        }
        FilterBox.SelectedIndex = 0;
        SizeChanged += (_, _) => Adapt();
        _typing.Tick += (_, _) => { _typing.Stop(); Reload(scrollToTop: true); };
    }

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
        if (FilterBox.SelectedIndex >= 0 && Filters.Children[FilterBox.SelectedIndex] is RadioButton { IsChecked: not true } chip) chip.IsChecked = true;
    }

    public void FocusSearch() { Search.Focus(); Search.SelectAll(); }
    /// <summary>Muestra uno de los filtros, como si se pulsara.</summary>
    public void Choose(LibraryFilter filter) { Search.Text = ""; _typing.Stop(); _toTop = !IsLoaded; ((RadioButton)Filters.Children[Array.FindIndex(FilterItems, f => f.Filter == filter)]).IsChecked = true; }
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
        if (!App.Host.Library.Loaded) { CountText.Text = Tr("Cargando juegos…"); return; } // Avisa al terminar.
        CountText.Text = _games.Count == 1 ? Tr("1 juego") : Tf($"{_games.Count:N0} juegos");
        Empty.Visibility = _games.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyAdd.Visibility = Search.Text.Length > 0 || _filter == LibraryFilter.Custom ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = Search.Text.Length > 0 ? Tf($"No hay ningún juego que coincida con «{Search.Text.Trim()}». Puedes añadirlo tú.") : _filter switch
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
        var tile = App.Host.Settings.Current.CoverScale switch { CoverScale.Small => 132, CoverScale.Large => 226, _ => 172 };
        var columns = Math.Max(2, (int)(width / tile));
        CardWidth = Math.Floor(width / columns);
        CoverSize = CardWidth - 16;
        CoverPixels = (CoverSize * System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX) switch { <= 250 => 240, <= 340 => 330, _ => 500 };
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
        Add(Tr("Editar información y portada…"), () => new GameEditDialog(game) { Owner = Window.GetWindow(this) }.ShowDialog());
        if (game.IsEdited) Add(Tr("Restaurar datos originales"), () => lib.RestoreOriginal(game));
        if (game.IsCustom) Add(Tr("Eliminar juego…"), () =>
        {
            if (Ask.Confirm(this, Tf($"¿Eliminar {game.Title}?"), Tr("Se quitará de la biblioteca. Las partidas ya jugadas siguen en el historial."), Tr("Eliminar"))) lib.DeleteCustom(game);
        });
    }
}
