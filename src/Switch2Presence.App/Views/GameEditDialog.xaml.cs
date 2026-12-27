using System.Windows;
using Switch2Presence.Core.Library;

namespace Switch2Presence.App.Views;

public partial class GameEditDialog : Window
{
    private readonly Game? _game;
    private readonly CancellationTokenSource _closed = new();

    public GameEditDialog(Game? game, string suggestedName = "")
    {
        InitializeComponent();
        Localize.Apply(this);
        this.FitToScreen();
        Closed += (_, _) => _closed.Cancel();
        _game = game;
        Title = game is null ? Tr("Añadir juego") : Tr("Editar juego");
        NameBox.Text = game?.Title ?? suggestedName;
        PlatformBox.SelectedIndex = game?.Platform == GamePlatform.Switch ? 1 : 0;
        CoverBox.Text = game?.CoverUrl ?? "";
        DescriptionBox.Text = game?.Description ?? "";
        Preview.Url = game?.CoverUrl;
        Loaded += (_, _) => { NameBox.Focus(); NameBox.CaretIndex = NameBox.Text.Length; Motion.Enter((FrameworkElement)Content, 8); };
    }

    private async void Check(object s, RoutedEventArgs e) => await CheckCoverAsync();

    private async Task<bool> CheckCoverAsync()
    {
        var url = CoverBox.Text.Trim();
        if (url.Length == 0) { Preview.Url = null; Note(Tr("Sin portada, Discord mostrará solo el nombre."), "Warn"); return true; }
        Note(Tr("Comprobando la imagen…"), "Muted");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var result = await App.Host.Covers.CheckOnlineAsync(url, timeout.Token);
        if (_closed.IsCancellationRequested) return false; // Se canceló durante la espera: no se guarda nada.
        Preview.Url = result.Ok ? url : null;
        Note(result.Ok ? Tr("La imagen está disponible.") : Tr("No se puede usar esta imagen: ") + result.Problem, result.Ok ? "Good" : "Bad");
        return result.Ok;
    }

    private async void Save(object s, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text)) { Note(Tr("Escribe el nombre del juego."), "Bad"); NameBox.Focus(); return; }
        SaveButton.IsEnabled = false;
        try
        {
            var cover = CoverBox.Text.Trim();
            // Una portada sin cambios no se vuelve a comprobar: así se puede editar el nombre sin conexión.
            if (cover != (_game?.CoverUrl ?? "") && !await CheckCoverAsync()) return;
            var platform = PlatformBox.SelectedIndex == 1 ? GamePlatform.Switch : GamePlatform.Switch2;
            if (_game is null) App.Host.Library.AddCustom(NameBox.Text, platform, cover, DescriptionBox.Text);
            else App.Host.Library.Edit(_game, NameBox.Text, platform, cover, DescriptionBox.Text);
            DialogResult = true;
        }
        finally { SaveButton.IsEnabled = true; }
    }

    private void Note(string text, string brush) { CoverNote.Text = text; CoverNote.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, brush); }
}
