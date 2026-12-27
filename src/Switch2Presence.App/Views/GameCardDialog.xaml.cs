using System.Windows;
using System.Windows.Controls;
using Switch2Presence.Core.Infrastructure;
using Switch2Presence.Core.Library;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

/// <summary>Ficha de un juego: lo jugado y lo que el usuario apunta de él. Sirve también para juegos que ya no están en la biblioteca.</summary>
public partial class GameCardDialog : Window
{
    private readonly GameCard _card;
    private readonly Game? _game;

    private GameCardDialog(string id, string title, GamePlatform platform, string? cover)
    {
        InitializeComponent();
        Localize.Apply(this);
        this.FitToScreen();
        var history = App.Host.History;
        _game = App.Host.Library.Find(id);
        var known = history.Card(id);
        _card = new(id, _game?.Title ?? title, _game?.Platform ?? platform, _game?.CoverUrl ?? cover, known?.State ?? CardState.None, known?.Rating ?? 0, known?.Note ?? "");

        (Cover.Url, Cover.AltUrl, Cover.Title) = (_card.CoverUrl, _game?.AltCoverUrl, _card.Title);
        GameTitle.Text = _card.Title;
        Platform.Text = _game?.Caption ?? (_card.Platform == GamePlatform.Switch2 ? "Nintendo Switch 2" : "Nintendo Switch");
        var stats = history.StatsFor(id);
        string Day(DateTimeOffset? d) => d?.LocalDateTime.ToString("d MMM yyyy", Lang.Culture) ?? "—";
        AddStat(Tr("Tiempo total"), stats.Sessions == 0 ? "—" : PlayClock.Words(stats.Total));
        AddStat(Tr("Sesiones"), stats.Sessions.ToString("N0", Lang.Culture));
        AddStat(Tr("Primera vez"), Day(stats.First));
        AddStat(Tr("Última vez"), Day(stats.Last));

        foreach (var state in Enum.GetValues<CardState>())
        {
            var chip = new RadioButton { Content = GameCard.Label(state), Tag = state, Style = (Style)FindResource("Chip"), GroupName = "ficha", IsChecked = state == _card.State };
            chip.Checked += (_, _) => Motion.Settle(chip);
            States.Children.Add(chip);
        }
        Stars.Value = _card.Rating;
        NoteBox.Text = _card.Note;

        foreach (var s in history.SessionsOf(id, 4)) Last.Children.Add(Line(s));
        LastPanel.Visibility = Last.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        PlayButton.Visibility = _game is null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) =>
        {
            Motion.Pop(Cover);
            Motion.Enter(Mine, 14, 70);
            Motion.Enter(LastPanel, 14, 140);
            States.Children.OfType<RadioButton>().First(c => c.IsChecked == true).Focus();
        };
    }

    public static void Open(DependencyObject from, Game g) => Open(from, g.Id, g.Title, g.Platform, g.CoverUrl);
    public static void Open(DependencyObject from, string id, string title, GamePlatform platform, string? cover)
    {
        var owner = Window.GetWindow(from);
        var dialog = new GameCardDialog(id, title, platform, cover) { Owner = owner };
        if (dialog.ShowDialog() != true || !dialog._play || dialog._game is null) return;
        App.Host.Activity.Play(dialog._game);
        (owner as MainWindow)?.OpenHome();
    }

    private bool _play;

    private void AddStat(string label, string value)
    {
        var p = new StackPanel { Margin = new Thickness(0, 0, 12, 8) };
        p.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("Note") });
        p.Children.Add(new TextBlock { Text = value, Style = (Style)FindResource("H2") });
        Stats.Children.Add(p);
    }

    private DockPanel Line(SessionRecord s)
    {
        var line = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
        var time = new TextBlock { Text = PlayClock.Words(s.Duration), Style = (Style)FindResource("Body"), Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(time, Dock.Right);
        line.Children.Add(time);
        line.Children.Add(new TextBlock { Text = Tf($"{s.Started.LocalDateTime.ToString("ddd d MMM yyyy", Lang.Culture)}, de {s.Started.LocalDateTime:HH:mm} a {s.Ended.LocalDateTime:HH:mm}"), Style = (Style)FindResource("Note") });
        return line;
    }

    private void Keep()
    {
        var now = _card with { State = (CardState)States.Children.OfType<RadioButton>().First(c => c.IsChecked == true).Tag, Rating = Stars.Value, Note = NoteBox.Text.Trim().ReplaceLineEndings("\n") };
        if (!now.SaysSame(_card with { Note = _card.Note.Trim().ReplaceLineEndings("\n") })) App.Host.History.SaveCard(now); // Sin tocar nada, no se pisa lo que haya llegado del móvil.
    }
    private void Save(object s, RoutedEventArgs e) { Keep(); DialogResult = true; }
    /// <summary>Lo escrito también se guarda: publicar no debe perderlo.</summary>
    private void Play(object s, RoutedEventArgs e) { Keep(); _play = true; DialogResult = true; }
}
