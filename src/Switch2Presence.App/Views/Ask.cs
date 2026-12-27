using System.Windows;
using System.Windows.Controls;

namespace Switch2Presence.App.Views;

/// <summary>Avisos y preguntas con el aspecto de la aplicación, en lugar de los de Windows, que ignoran el tema.</summary>
public static class Ask
{
    /// <summary>La ventana de la que sale la pregunta, si sigue abierta: pudo cerrarse a la bandeja mientras tanto.</summary>
    private static Window? Over(DependencyObject from) => Window.GetWindow(from) is { } w && PresentationSource.FromVisual(w) is not null ? w : null;

    /// <returns>True solo si se pulsa la acción: cerrar la ventana o Escape cuentan como cancelar.</returns>
    public static bool Confirm(DependencyObject from, string title, string text, string action) => Show(from, title, text, action, cancel: true);
    public static void Tell(DependencyObject from, string title, string text) => Show(from, title, text, Tr("Entendido"), cancel: false);

    /// <summary>Elegir entre varias acciones, cada una explicada.</summary>
    /// <returns>La elegida, o -1 si se cancela.</returns>
    public static int Choose(DependencyObject from, string title, params (string Name, string Text)[] options)
    {
        TextBlock Line(string value, string style) => new() { Text = value, Style = (Style)Application.Current.FindResource(style), TextWrapping = TextWrapping.Wrap };
        var chosen = -1;
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        panel.Children.Add(Line(title, "H2"));
        var window = new Window
        {
            Title = "LinkPulse", Content = panel, Width = 460, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Owner = Over(from), WindowStartupLocation = Over(from) is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        for (var i = 0; i < options.Length; i++)
        {
            var (n, text) = (i, new StackPanel());
            text.Children.Add(Line(options[i].Name, "Body"));
            ((TextBlock)text.Children[0]).FontWeight = FontWeights.SemiBold;
            var note = Line(options[i].Text, "Note");
            note.Margin = new Thickness(0, 4, 0, 0);
            text.Children.Add(note);
            var b = new Button { Content = text, Style = (Style)Application.Current.FindResource("Btn"), Padding = new Thickness(16, 12, 16, 14), Margin = new Thickness(0, i == 0 ? 16 : 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            System.Windows.Automation.AutomationProperties.SetName(b, options[i].Name + ". " + options[i].Text);
            b.Click += (_, _) => { chosen = n; window.DialogResult = true; };
            panel.Children.Add(b);
        }
        var no = new Button { Content = Tr("Cancelar"), Style = (Style)Application.Current.FindResource("BtnGhost"), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        panel.Children.Add(no);
        window.SetResourceReference(Window.BackgroundProperty, "Bg");
        window.SetResourceReference(Window.ForegroundProperty, "Text");
        window.FitToScreen();
        window.Loaded += (_, _) => { panel.Children.OfType<Button>().First().Focus(); Motion.Enter(panel, 8); };
        return window.ShowDialog() == true ? chosen : -1;
    }

    private static bool Show(DependencyObject from, string title, string text, string action, bool cancel)
    {
        TextBlock Line(string value, string style) => new() { Text = value, Style = (Style)Application.Current.FindResource(style), TextWrapping = TextWrapping.Wrap };
        var body = Line(text, "Body");
        body.Margin = new Thickness(0, 10, 0, 22);
        body.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        var ok = new Button { Content = action, Style = (Style)Application.Current.FindResource("BtnPrimary"), IsDefault = !cancel, IsCancel = !cancel };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var no = new Button { Content = Tr("Cancelar"), Style = (Style)Application.Current.FindResource("Btn"), IsCancel = true, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        if (cancel) buttons.Children.Add(no);
        buttons.Children.Add(ok);
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 24) };
        panel.Children.Add(Line(title, "H2"));
        panel.Children.Add(body);
        panel.Children.Add(buttons);
        var window = new Window
        {
            Title = "LinkPulse", Content = panel, Width = 440, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Owner = Over(from), WindowStartupLocation = Over(from) is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Window.BackgroundProperty, "Bg");
        window.SetResourceReference(Window.ForegroundProperty, "Text");
        window.FitToScreen();
        ok.Click += (_, _) => window.DialogResult = true;
        // Intro no debe borrar nada por accidente: el foco empieza en Cancelar.
        window.Loaded += (_, _) => { (cancel ? no : ok).Focus(); Motion.Enter(panel, 8); };
        return window.ShowDialog() == true;
    }
}
