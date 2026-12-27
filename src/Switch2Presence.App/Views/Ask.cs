using System.Windows;
using System.Windows.Controls;

namespace Switch2Presence.App.Views;

/// <summary>Avisos y preguntas con el aspecto de la aplicación, en lugar de los de Windows, que ignoran el tema.</summary>
public static class Ask
{
    /// <returns>True solo si se pulsa la acción: cerrar la ventana o Escape cuentan como cancelar.</returns>
    public static bool Confirm(DependencyObject from, string title, string text, string action) => Show(from, title, text, action, cancel: true);
    public static void Tell(DependencyObject from, string title, string text) => Show(from, title, text, Tr("Entendido"), cancel: false);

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
            Owner = Window.GetWindow(from), WindowStartupLocation = WindowStartupLocation.CenterOwner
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
