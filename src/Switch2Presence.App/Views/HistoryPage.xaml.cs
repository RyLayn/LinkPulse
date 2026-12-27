using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

public partial class HistoryPage : UserControl, IPage
{
    private static CultureInfo Culture => Core.Infrastructure.Lang.Culture;

    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(150) };

    private ObservableCollection<object> _rows = [];
    /// <summary>Juegos con los días a la vista. Se conservan al buscar o al llegar partidas nuevas.</summary>
    private readonly HashSet<string> _open = [];

    public HistoryPage()
    {
        InitializeComponent();
        Localize.Apply(this);
        StateBox.Items.Add(new ComboBoxItem { Content = Tr("Todos") });
        foreach (var s in Enum.GetValues<CardState>().Skip(1)) StateBox.Items.Add(new ComboBoxItem { Content = GameCard.Label(s) });
        TabGames.IsChecked = App.Host.Settings.Current.HistoryByGame;
        ShowStates();
        Loaded += (_, _) => { App.Host.History.Changed += OnHistory; Load(); Motion.Cascade(List); };
        Unloaded += (_, _) => App.Host.History.Changed -= OnHistory;
        SizeChanged += (_, _) => Adapt();
        _typing.Tick += (_, _) => { _typing.Stop(); Load(); };
    }

    private ActivityStatus _lastStatus = App.Host.Activity.Status;
    private string? _lastGame = App.Host.Activity.Game?.Id;

    /// <summary>También avisa desde la conexión con el móvil.</summary>
    private void OnHistory() => Dispatcher.BeginInvoke(Load);

    public void Refresh()
    {
        var a = App.Host.Activity;
        if (a.Status == _lastStatus && a.Game?.Id == _lastGame) return;
        (_lastStatus, _lastGame) = (a.Status, a.Game?.Id);
        Load();
    }

    private DateTime _day = DateTime.Today;
    /// <summary>Al pasar la medianoche, «Hoy» y la gráfica son otros.</summary>
    public void Tick() { if (_day != DateTime.Today) { _day = DateTime.Today; Load(); } }

    private void Adapt()
    {
        var (narrow, low) = (ActualWidth < 620, ActualHeight < 560);
        Root.Margin = new Thickness(narrow ? 20 : 32, low ? 16 : 28, narrow ? 10 : 20, 0);
        Header.Margin = new Thickness(0, 0, 0, low ? 8 : 16);
        Bar.Margin = new Thickness(0, low ? 12 : 20, 0, low ? 4 : 10);
        var chart = ActualWidth >= 780 && ActualHeight >= 560;
        Week.Visibility = chart ? Visibility.Visible : Visibility.Collapsed;
        Stats.Columns = ActualWidth < 440 ? 2 : ActualWidth < 760 ? 3 : chart ? ActualWidth >= 1250 ? 5 : ActualWidth >= 900 ? 3 : 2 : 5;
        // Con poca altura solo queda la primera fila de datos, para que se vea la lista.
        for (var i = 0; i < Stats.Children.Count; i++) Stats.Children[i].Visibility = low && i >= Stats.Columns ? Visibility.Collapsed : Visibility.Visible;
        Grid.SetRow(SearchPanel, narrow ? 1 : 0);
        Grid.SetColumn(SearchPanel, narrow ? 0 : 1);
        Grid.SetColumnSpan(SearchPanel, narrow ? 2 : 1);
        SearchPanel.Width = narrow ? double.NaN : 240;
        ClearText.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Load()
    {
        if (!IsLoaded) return;
        var h = App.Host.History;
        var s = h.Summary();
        Stats.Children.Clear();
        AddStat(Tr("Tiempo total"), PlayClock.Words(s.Total));
        AddStat(Tr("Últimos 7 días"), PlayClock.Words(s.LastSevenDays));
        AddStat(Tr("Sesiones"), s.Sessions.ToString("N0", Culture));
        AddStat(Tr("Juegos distintos"), s.Games.ToString("N0", Culture));
        AddStat(Tr("Sesión más larga"), PlayClock.Words(s.Longest));
        Week.Show(h.Days(), DateTime.Today);
        ClearButton.Visibility = s.Sessions > 0 ? Visibility.Visible : Visibility.Collapsed;
        Adapt();

        var rows = new List<object>();
        // La portada de ahora: es la que se conserva guardada, y la de entonces puede no existir ya.
        HistoryRow Now(HistoryRow r) => App.Host.Library.Find(r.GameId) is { } g ? r with { CoverUrl = g.CoverUrl, AltUrl = g.AltCoverUrl } : r;
        if (TabGames.IsChecked == true)
        {
            var words = TextKey.Normalize(Search.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var top = h.TopGames(2000);
            var cards = h.Cards().ToDictionary(c => c.GameId);
            var wanted = (CardState)Math.Max(0, StateBox.SelectedIndex);
            bool Fits(string id, string title) => (words.Length == 0 || TextKey.Normalize(title) is var key && words.All(key.Contains)) && (wanted == CardState.None || cards.GetValueOrDefault(id)?.State == wanted);
            var max = Math.Max(1, top.Count > 0 ? top[0].Total.TotalSeconds : 1);
            foreach (var g in top.Where(g => Fits(g.GameId, g.Title)))
            {
                var row = Now(new(0, g.GameId, g.Platform, g.Title, g.CoverUrl, Tf($"{Count(g.Sessions)}, última el {g.LastPlayed.LocalDateTime.ToString("d MMM yyyy", Culture)}"),
                    Badge(cards.GetValueOrDefault(g.GameId)), PlayClock.Words(g.Total), g.Total.TotalSeconds / max) { Opens = true });
                rows.Add(row);
                if (!_open.Contains(g.GameId)) continue;
                row.IsOpen = true;
                row.Lines.AddRange(Lines(g.GameId));
                rows.AddRange(row.Lines);
            }
            // Con ficha pero sin partidas: los pendientes, sobre todo.
            rows.AddRange(cards.Values.ExceptBy(top.Select(g => g.GameId), c => c.GameId).Where(c => Fits(c.GameId, c.Title)).OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase)
                .Select(c => Now(new(0, c.GameId, c.Platform, c.Title, c.CoverUrl, Tr("Sin partidas todavía"), Badge(c), "", 0))));
        }
        else foreach (var day in h.Sessions(Search.Text, 20_000).GroupBy(x => x.Started.LocalDateTime.Date))
        {
            rows.Add(new HistoryHead(DayName(day.Key), PlayClock.Words(day.Aggregate(TimeSpan.Zero, (sum, x) => sum + x.Duration)), inside: false));
            rows.AddRange(day.Select(x => Now(new(x.Id, x.GameId, x.Platform, x.Title, x.CoverUrl,
                Tf($"{(x.Platform == GamePlatform.Switch2 ? "Nintendo Switch 2" : "Nintendo Switch")}, {Hours(x.Started.LocalDateTime, x.Ended.LocalDateTime)}"), "", PlayClock.Words(x.Duration), 0))));
        }
        List.ItemsSource = _rows = new(rows);
        Empty.Text = rows.Count > 0 ? "" : Search.Text.Length > 0 ? Tr("No hay sesiones de ese juego.") : TabGames.IsChecked == true && StateBox.SelectedIndex > 0 ? Tr("Ningún juego marcado así. Abre la ficha de un juego para marcarlo.") : Tr("Cuando detengas o cambies de juego, la sesión aparecerá aquí.");
    }

    private static string Count(int sessions) => sessions == 1 ? Tr("1 sesión") : Tf($"{sessions} sesiones");
    private static string Hours(DateTime from, DateTime to) => Tf($"de {from:HH:mm} a {to:HH:mm}");
    private static string DayName(DateTime day) => day == DateTime.Today ? Tr("Hoy") : day == DateTime.Today.AddDays(-1) ? Tr("Ayer") : First(day.ToString("dddd d MMM yyyy", Culture));
    private static string First(string text) => text.Length == 0 ? text : char.ToUpper(text[0], Culture) + text[1..];

    /// <summary>Los días de un juego, con un título por mes si hay más de uno.</summary>
    private static List<object> Lines(string gameId)
    {
        var days = PlayDay.Of(App.Host.History.SessionsOf(gameId, int.MaxValue));
        var max = Math.Max(1, days.Max(d => (double?)d.Total.TotalSeconds) ?? 1);
        var months = days.GroupBy(d => new DateTime(d.Day.Year, d.Day.Month, 1)).ToList();
        var lines = new List<object>();
        foreach (var month in months)
        {
            if (months.Count > 1) lines.Add(new HistoryHead(First(month.Key.ToString("MMMM yyyy", Culture)), PlayClock.Words(month.Aggregate(TimeSpan.Zero, (sum, d) => sum + d.Total)), inside: true));
            lines.AddRange(month.Select(d => new HistoryDay(DayName(d.Day), Tf($"{Count(d.Sessions)}, {Hours(d.From, d.To)}"), PlayClock.Words(d.Total), d.Total.TotalSeconds / max, d == days[^1])));
        }
        return lines;
    }

    private static FrameworkElement? Chevron(DependencyObject at)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(at); i++)
            if (System.Windows.Media.VisualTreeHelper.GetChild(at, i) is var child && (child is FrameworkElement { Name: "Chevron" } f ? f : Chevron(child)) is { } found) return found;
        return null;
    }

    private void OnRow(object s, RoutedEventArgs e)
    {
        var row = (HistoryRow)((FrameworkElement)s).DataContext;
        if (!row.Opens) { OpenCard(s, e); return; }
        row.IsOpen = !row.IsOpen;
        if (Chevron((Button)s) is { } chevron) Motion.Turn(chevron, row.IsOpen ? 0 : 180, row.Angle);
        if (row.IsOpen)
        {
            _open.Add(row.GameId);
            row.Lines.Clear();
            row.Lines.AddRange(Lines(row.GameId));
            var at = _rows.IndexOf(row) + 1;
            for (var i = 0; i < row.Lines.Count; i++) _rows.Insert(at + i, row.Lines[i]);
            Motion.Cascade(List, 10, 0, 22, at, row.Lines.Count);
            return;
        }
        _open.Remove(row.GameId);
        var (rows, lines) = (_rows, row.Lines.ToList());
        void Remove() { foreach (var line in lines) rows.Remove(line); }
        if (!Motion.Enabled) { Remove(); return; }
        foreach (var line in lines) if (List.ItemContainerGenerator.ContainerFromItem(line) is FrameworkElement f) Motion.Leave(f);
        var wait = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        wait.Tick += (_, _) => { wait.Stop(); Remove(); };
        wait.Start();
    }

    private void DeleteAll(object s, RoutedEventArgs e)
    {
        var all = App.Host.History.Summary();
        if (!Ask.Confirm(this, Tr("¿Borrar todo el historial?"), Tf($"{Count(all.Sessions)}, {PlayClock.Words(all.Total)} en total.") + " " + Tr("Tus fichas (estado, estrellas y comentario) se conservan. No se puede deshacer; si quieres guardarlo antes, haz una copia en Configuración > Acerca de.")
            + (App.Host.Settings.Current.RemoteDevices.Count > 0 ? " " + Tr("También se borrará en tu móvil cuando se conecte.") : ""), Tr("Borrar todo"))) return;
        _open.Clear();
        App.Host.History.DeleteAll();
        Toast.Show(Window.GetWindow(this), Tr("Historial borrado"), Tr("Las próximas partidas empezarán a contar desde cero."));
    }

    private void AddStat(string label, string value)
    {
        var p = new StackPanel { Margin = new Thickness(0, 3, 10, 3) };
        p.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Note") });
        p.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("H2"), FontSize = 20, Margin = new Thickness(0, 2, 0, 0) });
        Stats.Children.Add(p);
    }

    /// <summary>Abre «Por juego» con los juegos marcados así.</summary>
    public void Choose(CardState state)
    {
        (TabGames.IsChecked, StateBox.SelectedIndex) = (true, (int)state);
        ShowStates();
    }

    private void ShowStates() => StateBox.Visibility = TabGames.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    private static string Badge(GameCard? c) => c is null ? "" : string.Join("  ", new[] { c.State == CardState.None ? "" : GameCard.Label(c.State), StarBar.Text(c.Rating), c.Note.ReplaceLineEndings(" ") }.Where(t => t.Length > 0));

    private void OnTab(object s, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        ShowStates();
        App.Host.Settings.Update(x => x.HistoryByGame = TabGames.IsChecked == true);
        Load();
        Motion.Cascade(List);
    }

    private void OnState(object s, SelectionChangedEventArgs e) { if (!IsLoaded) return; Load(); Motion.Cascade(List); }

    private void OpenCard(object s, RoutedEventArgs e)
    {
        var row = (HistoryRow)((FrameworkElement)s).DataContext;
        GameCardDialog.Open(this, row.GameId, row.Title, row.Platform, row.CoverUrl);
    }

    private void OnSearch(object s, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _typing.Stop();
        _typing.Start();
    }

    private void Delete(object s, RoutedEventArgs e)
    {
        var row = (HistoryRow)((FrameworkElement)s).DataContext;
        if (!Ask.Confirm(this, Tr("¿Eliminar esta sesión?"), Tf($"{row.Title}, {row.Duration}. No se puede deshacer."), Tr("Eliminar"))) return;
        App.Host.History.Delete(row.Id);
    }
}
