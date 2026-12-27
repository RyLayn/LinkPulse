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

    public sealed record Row(long Id, string GameId, GamePlatform Platform, string Title, string? CoverUrl, string Detail, string Badge, string Duration, double Share, Visibility BarVisibility, Visibility DeleteVisibility)
    {
        public string? AltUrl { get; init; }
        /// <summary>Lo que lee un lector de pantalla.</summary>
        public string Spoken => string.Join(", ", new[] { Title, Detail, Duration }.Where(t => t.Length > 0));
        public Visibility BadgeVisibility => Badge.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private readonly DispatcherTimer _typing = new() { Interval = TimeSpan.FromMilliseconds(150) };

    public HistoryPage()
    {
        InitializeComponent();
        Localize.Apply(this);
        StateBox.Items.Add(new ComboBoxItem { Content = Tr("Todos") });
        foreach (var s in Enum.GetValues<CardState>().Skip(1)) StateBox.Items.Add(new ComboBoxItem { Content = GameCard.Label(s) });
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

    public void Tick() { }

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
        Adapt();

        List<Row> rows;
        if (TabGames.IsChecked == true)
        {
            var words = TextKey.Normalize(Search.Text).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var top = h.TopGames(2000);
            var cards = h.Cards().ToDictionary(c => c.GameId);
            var wanted = (CardState)Math.Max(0, StateBox.SelectedIndex);
            bool Fits(string id, string title) => (words.Length == 0 || TextKey.Normalize(title) is var key && words.All(key.Contains)) && (wanted == CardState.None || cards.GetValueOrDefault(id)?.State == wanted);
            var max = Math.Max(1, top.Count > 0 ? top[0].Total.TotalSeconds : 1);
            rows = [.. top.Where(g => Fits(g.GameId, g.Title)).Select(g => new Row(0, g.GameId, g.Platform, g.Title, g.CoverUrl,
                Tf($"{(g.Sessions == 1 ? Tr("1 sesión") : Tf($"{g.Sessions} sesiones"))}, última el {g.LastPlayed.LocalDateTime.ToString("d MMM yyyy", Culture)}"), Badge(cards.GetValueOrDefault(g.GameId)),
                PlayClock.Words(g.Total), g.Total.TotalSeconds / max, Visibility.Visible, Visibility.Collapsed)),
                // Con ficha pero sin partidas: los pendientes, sobre todo.
                .. cards.Values.ExceptBy(top.Select(g => g.GameId), c => c.GameId).Where(c => Fits(c.GameId, c.Title)).OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).Select(c => new Row(0, c.GameId, c.Platform, c.Title, c.CoverUrl, Tr("Sin partidas todavía"), Badge(c), "", 0, Visibility.Collapsed, Visibility.Collapsed))];
        }
        else rows = [.. h.Sessions(Search.Text, 20_000).Select(x => new Row(x.Id, x.GameId, x.Platform, x.Title, x.CoverUrl,
                Tf($"{(x.Platform == GamePlatform.Switch2 ? "Nintendo Switch 2" : "Nintendo Switch")}, {x.Started.LocalDateTime.ToString("ddd d MMM yyyy", Culture)}, de {x.Started.LocalDateTime:HH:mm} a {x.Ended.LocalDateTime:HH:mm}"), "",
                PlayClock.Words(x.Duration), 0, Visibility.Collapsed, Visibility.Visible))];
        // La portada de ahora: es la que se conserva guardada, y la de entonces puede no existir ya.
        List.ItemsSource = rows.ConvertAll(r => App.Host.Library.Find(r.GameId) is { } g ? r with { CoverUrl = g.CoverUrl, AltUrl = g.AltCoverUrl } : r);
        Empty.Text = rows.Count > 0 ? "" : Search.Text.Length > 0 ? Tr("No hay sesiones de ese juego.") : TabGames.IsChecked == true && StateBox.SelectedIndex > 0 ? Tr("Ningún juego marcado así. Abre la ficha de un juego para marcarlo.") : Tr("Cuando detengas o cambies de juego, la sesión aparecerá aquí.");
    }

    private void AddStat(string label, string value)
    {
        var p = new StackPanel { Margin = new Thickness(0, 3, 10, 3) };
        p.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Note") });
        p.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("H2"), FontSize = 20, Margin = new Thickness(0, 2, 0, 0) });
        Stats.Children.Add(p);
    }

    /// <summary>Abre «Tiempo por juego» con los juegos marcados así.</summary>
    public void Choose(CardState state)
    {
        (TabGames.IsChecked, StateBox.SelectedIndex) = (true, (int)state);
        StateBox.Visibility = Visibility.Visible;
    }

    private static string Badge(GameCard? c) => c is null ? "" : string.Join("  ", new[] { c.State == CardState.None ? "" : GameCard.Label(c.State), StarBar.Text(c.Rating), c.Note.ReplaceLineEndings(" ") }.Where(t => t.Length > 0));

    private void OnTab(object s, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        StateBox.Visibility = TabGames.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        Load();
        Motion.Cascade(List);
    }

    private void OnState(object s, SelectionChangedEventArgs e) { if (!IsLoaded) return; Load(); Motion.Cascade(List); }

    private void OpenCard(object s, RoutedEventArgs e)
    {
        var row = (Row)((FrameworkElement)s).DataContext;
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
        var row = (Row)((FrameworkElement)s).DataContext;
        if (!Ask.Confirm(this, Tr("¿Eliminar esta sesión?"), Tf($"{row.Title}, {row.Duration}. No se puede deshacer."), Tr("Eliminar"))) return;
        App.Host.History.Delete(row.Id);
    }
}
