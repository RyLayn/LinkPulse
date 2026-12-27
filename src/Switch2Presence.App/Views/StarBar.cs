using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Switch2Presence.App.Views;

/// <summary>Puntuación de una a cinco estrellas. Pulsar la que ya está puesta la quita.</summary>
public sealed class StarBar : StackPanel
{
    private int _value;

    public StarBar()
    {
        Orientation = Orientation.Horizontal;
        for (var i = 1; i <= 5; i++)
        {
            var n = i;
            var star = new Button { Style = (Style)Application.Current.FindResource("BtnGhost"), FontFamily = new FontFamily("Segoe Fluent Icons,Segoe MDL2 Assets"), FontSize = 24, Padding = new Thickness(5) };
            star.Click += (_, _) => Set(_value == n ? 0 : n);
            star.MouseEnter += (_, _) => Paint(n);
            Children.Add(star);
        }
        MouseLeave += (_, _) => Paint(_value);
        Paint(0);
    }

    public int Value { get => _value; set { _value = Math.Clamp(value, 0, 5); Paint(_value); } }

    private void Set(int value)
    {
        Value = value;
        for (var i = 0; i < value; i++) Motion.Enter((FrameworkElement)Children[i], 8, i * 45);
    }

    private void Paint(int lit)
    {
        for (var i = 0; i < 5; i++)
        {
            var star = (Button)Children[i];
            star.Content = i < lit ? "\uE735" : "\uE734";
            star.SetResourceReference(ForegroundOf, i < lit ? "Warn" : "Muted");
            AutomationProperties.SetName(star, Tf($"{i + 1} de 5"));
            AutomationProperties.SetItemStatus(star, i < _value ? Tr("Puesta") : "");
        }
    }

    private static readonly DependencyProperty ForegroundOf = Control.ForegroundProperty;
    public static string Text(int rating) => rating == 0 ? "" : new string('★', rating) + new string('☆', 5 - rating);
}
