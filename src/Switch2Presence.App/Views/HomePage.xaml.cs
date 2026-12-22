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
    private string? _recentKey;
    private string? _shownId;

    public HomePage()
    {
        InitializeComponent();
        SizeChanged += (_, _) => Adapt();
    }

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
        BannerButton.Visibility = Show(h.Settings.Current.DiscordApplicationId.Length > 0); // Solo ayuda a quien puso su propia aplicación.
        StateLabel.Text = game is null ? "Ningún juego seleccionado" : a.Status switch { ActivityStatus.Playing => "Jugando ahora", ActivityStatus.Paused => "En pausa", _ => "Actividad detenida" };
        GameTitle.Text = game?.Title ?? "Elige un juego de la biblioteca";
        if (_shownId is not null && _shownId != game?.Id) { Motion.Pop(Cover); Motion.Enter(GameTitle, 10); }
        _shownId = game?.Id ?? "";
        (Cover.Url, Cover.AltUrl, Cover.Title) = (a.PublishedCover ?? game?.CoverUrl, game?.AltCoverUrl, game?.Title ?? "Elige un juego");
        Clock.Visibility = Show(!stopped);
        StopButton.Visibility = PauseButton.Visibility = Show(!stopped);
        PauseButton.Content = playing ? "Pausar" : "Reanudar";
        RepublishButton.Visibility = Show(stopped && game is not null);
        ChooseButton.Content = game is null ? "Abrir biblioteca" : "Elegir otro juego";
        LoadDescription(game);

        StatusGrid.Children.Clear();
        StatusGrid.Children.Add(StatusView("Discord", StatusText.Discord(h.Discord)));
        StatusGrid.Children.Add(StatusView("Modo", StatusText.Mode(h.Capture)));
        StatusGrid.Children.Add(StatusView("Señal HDMI", StatusText.Signal(h.Capture)));

        RefreshPreview();

        var recent = h.Library.Query(null, LibraryFilter.Recent, LibrarySort.TitleAscending).Take(8).ToList();
        var key = string.Join('|', recent.Select(g => g.Id + g.CoverUrl));
        if (key == _recentKey) return;
        _recentKey = key;
        Recent.ItemsSource = recent;
        RecentHeader.Visibility = Show(recent.Count > 0);
    }

    public void Tick()
    {
        var a = App.Host.Activity;
        Clock.Text = PlayClock.Format(a.Elapsed);
        PreviewTime.Text = a.Status == ActivityStatus.Playing ? Clock.Text : "";
    }

    private void RefreshPreview()
    {
        var h = App.Host;
        var game = h.Activity.Game;
        var asName = h.Discord.LastResult?.GameAsName ?? h.Settings.Current.TitleMode == TitleMode.Automatic;
        (PreviewCover.Url, PreviewCover.AltUrl, PreviewCover.Title) = (h.Activity.PublishedCover, null, "");
        PreviewTitle.Text = game is null ? "Sin juego" : asName ? game.Title : h.Discord.LastResult?.ReturnedName ?? "Nintendo Switch";
        PreviewLine1.Text = asName ? h.Settings.Current.PlatformText : game?.Title;
        PreviewLine2.Text = asName ? "" : h.Settings.Current.PlatformText;
        PreviewLine2.Visibility = Show(!asName);
        PreviewNote.Text = h.Activity.Status != ActivityStatus.Playing ? "Ahora mismo no se muestra nada en tu perfil."
            : h.Discord.Published is null ? "Pendiente: se publicará cuando Discord esté conectado."
            : h.Discord.LastResult is { CoverRegistered: true } ? "Publicado. Discord ha registrado la portada."
            : h.Activity.PublishedCover is null ? "Publicado sin portada. Edita el juego para añadir una URL de imagen."
            : "Publicado. Discord no ha confirmado la portada; compruébala en tu perfil.";
    }

    private async void LoadDescription(Game? game)
    {
        Description.Text = game?.Description ?? "";
        Description.Visibility = Show(game?.Description is not null);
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
        var title = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 2) };
        title.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = s.Color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 8, 0) });
        title.Children.Add(new TextBlock { Text = s.Title, Style = (Style)FindResource("Body"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis });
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
    private void OpenLibrary(object s, RoutedEventArgs e) => Main.OpenLibrary();
    private void OpenSettings(object s, RoutedEventArgs e) => Main.OpenSettings();
    private void PlayRecent(object s, RoutedEventArgs e) => App.Host.Activity.Play((Game)((FrameworkElement)s).DataContext);
}
