using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Switch2Presence.App.Controls;
using Switch2Presence.Core.Appearance;
using Switch2Presence.Core.Personal;

namespace Switch2Presence.App.Views;

/// <summary>Piezas comunes de los diálogos de personalización.</summary>
internal static class Form
{
    public static Style Look(string key) => (Style)Application.Current.FindResource(key);

    public static TextBlock Text(string value, string style = "Note", Thickness margin = default) => new() { Text = value, Style = Look(style), TextWrapping = TextWrapping.Wrap, Margin = margin };

    public static Button Button(string text, string style, Action run)
    {
        var b = new Button { Content = text, Style = Look(style) };
        b.Click += (_, _) => run();
        return b;
    }

    /// <summary>Botón pequeño con solo un icono de Windows.</summary>
    public static Button Mini(string glyph, string name, Action run)
    {
        var b = Button(glyph, "BtnGhost", run);
        (b.FontFamily, b.FontSize, b.Padding, b.ToolTip, b.VerticalAlignment) = (new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), 14, new Thickness(8, 7, 8, 7), name, VerticalAlignment.Center);
        AutomationProperties.SetName(b, name);
        return b;
    }

    public static TextBox Box(Panel panel, string label, string value, int max)
    {
        var box = new TextBox { Text = value, MaxLength = max, FontSize = 14, Padding = new Thickness(10, 7, 10, 7) };
        AutomationProperties.SetName(box, label);
        panel.Children.Add(Text(label, "Body", new Thickness(0, 14, 0, 6)));
        panel.Children.Add(box);
        return box;
    }

    public static CheckBox Check(string text, bool on) => new() { Content = Text(text, "Body"), IsChecked = on, Margin = new Thickness(0, 6, 0, 0) };

    /// <summary>Fila de opciones de las que se elige una.</summary>
    public static WrapPanel Choices<T>(IEnumerable<(string Name, T Value, UIElement Look)> options, T current, Action<T> set, string style = "Chip")
    {
        var (panel, group) = (new WrapPanel(), Guid.NewGuid().ToString("N"));
        foreach (var (name, value, look) in options)
        {
            var c = new RadioButton { Content = look, Style = Look(style), GroupName = group, IsChecked = Equals(value, current), ToolTip = look is TextBlock ? null : name };
            AutomationProperties.SetName(c, name);
            if (style == "Chip") c.SetResourceReference(Control.BackgroundProperty, "Raised");
            c.Checked += (_, _) => { Motion.Settle(c); set(value); };
            panel.Children.Add(c);
        }
        return panel;
    }

    public static WrapPanel Icons(string current, Action<string> set) => Choices(Glyph.All.Keys.Select(k => (Label(k), k, (UIElement)Follow(k))), Glyph.All.ContainsKey(current) ? current : Glyph.Fallback, set);

    /// <summary>Un dibujo del color del texto del botón que lo lleva.</summary>
    public static System.Windows.Shapes.Path Follow(string icon, double size = 18)
    {
        var p = Icon.Make(icon, size);
        p.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding(nameof(Control.Foreground)) { RelativeSource = new(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Control), 1) });
        return p;
    }

    private static string Label(string icon) => icon switch
    {
        "mando" => Tr("Mando"), "corazon" => Tr("Corazón"), "estrella" => Tr("Estrella"), "marcador" => Tr("Marcador"), "amigos" => Tr("Amigos"), "casa" => Tr("Casa"), "viaje" => Tr("Viaje"), "luna" => Tr("Luna"),
        "taza" => Tr("Taza"), "rayo" => Tr("Rayo"), "fuego" => Tr("Fuego"), "trofeo" => Tr("Trofeo"), "musica" => Tr("Música"), "bandera" => Tr("Bandera"), _ => Tr("Ojo")
    };

    /// <summary>Icono y nombre juntos, para un botón.</summary>
    public static StackPanel Named(string icon, string name, Brush? tint = null)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        var drawing = tint is null ? Follow(icon, 15) : Icon.Make(icon, 15, tint);
        drawing.Margin = new Thickness(0, 0, 7, 0);
        p.Children.Add(drawing);
        p.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, MaxWidth = 260, TextTrimming = TextTrimming.CharacterEllipsis });
        return p;
    }

    public static Window Window(DependencyObject from, string title, StackPanel panel, double width)
    {
        panel.Margin = new Thickness(24, 20, 24, 24);
        panel.Children.Insert(0, Text(title, "H2"));
        var owner = System.Windows.Window.GetWindow(from) is { } w && PresentationSource.FromVisual(w) is not null ? w : null;
        var window = new Window
        {
            Title = title, Content = panel, Width = width, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            Owner = owner, WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        window.SetResourceReference(Control.BackgroundProperty, "Bg");
        window.SetResourceReference(Control.ForegroundProperty, "Text");
        window.FitToScreen();
        window.Loaded += (_, _) => Motion.Enter(panel, 8);
        return window;
    }

    /// <summary>Cancelar y guardar a la derecha; a la izquierda, lo que borre.</summary>
    public static (DockPanel Row, Button Save) Actions(Window window, string save, Button? left = null)
    {
        var row = new DockPanel { Margin = new Thickness(0, 24, 0, 0), LastChildFill = false };
        if (left is not null) { DockPanel.SetDock(left, Dock.Left); row.Children.Add(left); }
        var ok = Button(save, "BtnPrimary", () => window.DialogResult = true);
        ok.IsDefault = true;
        DockPanel.SetDock(ok, Dock.Right);
        row.Children.Add(ok);
        var no = new Button { Content = Tr("Cancelar"), Style = Look("BtnGhost"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        DockPanel.SetDock(no, Dock.Right);
        row.Children.Add(no);
        return (row, ok);
    }
}
