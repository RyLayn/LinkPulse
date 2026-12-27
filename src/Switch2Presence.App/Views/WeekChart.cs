using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Switch2Presence.Core.Sessions;

namespace Switch2Presence.App.Views;

/// <summary>Tiempo jugado en cada uno de los últimos siete días. Una barra por día, con su valor encima.</summary>
public sealed class WeekChart : Grid
{
    private static CultureInfo Culture => Core.Infrastructure.Lang.Culture;
    private double _barArea = 64;
    /// <summary>Altura de la barra más alta.</summary>
    public double BarArea
    {
        get => _barArea;
        set { if (value == _barArea) return; _barArea = value; if (_shown is { } days) { _shown = null; Show(days, _today, animate: !IsLoaded); } }
    }
    private IReadOnlyList<TimeSpan>? _shown;
    private DateTime _today;

    public void Show(IReadOnlyList<TimeSpan> days, DateTime today, bool animate = true)
    {
        if (_shown is not null && _today == today && _shown.SequenceEqual(days)) return;
        var first = _shown is null && animate;
        (_shown, _today) = (days, today);
        Children.Clear();
        ColumnDefinitions.Clear();
        var max = Math.Max(1, days.Max(d => d.TotalSeconds));
        for (var i = 0; i < days.Count; i++)
        {
            ColumnDefinitions.Add(new ColumnDefinition());
            var (day, value, isToday) = (today.AddDays(i - days.Count + 1), days[i], i == days.Count - 1);
            var bar = new Border { Height = value > TimeSpan.Zero ? Math.Max(4, BarArea * value.TotalSeconds / max) : 2, MaxWidth = 26, Margin = new Thickness(4, 3, 4, 0), CornerRadius = value > TimeSpan.Zero ? new CornerRadius(4, 4, 0, 0) : new CornerRadius(1), VerticalAlignment = VerticalAlignment.Bottom };
            bar.SetResourceReference(Border.BackgroundProperty, value > TimeSpan.Zero ? "Accent" : "Hover");
            var column = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Background = System.Windows.Media.Brushes.Transparent };
            column.Children.Add(Label(value > TimeSpan.Zero ? PlayClock.Short(value) : "", "Text", 11));
            column.Children.Add(bar);
            var name = Label(isToday ? Tr("Hoy") : day.ToString("ddd", Culture).TrimEnd('.'), isToday ? "Text" : "Muted", 12);
            name.Margin = new Thickness(0, 5, 0, 0);
            if (isToday) name.FontWeight = FontWeights.SemiBold;
            column.Children.Add(name);
            column.ToolTip = $"{day.ToString(Tr("dddd d 'de' MMMM"), Culture)}: {(value > TimeSpan.Zero ? PlayClock.Words(value) : Tr("sin partidas"))}";
            SetColumn(column, i);
            Children.Add(column);
            if (first) Motion.Grow(bar, 30 * i);
        }
        System.Windows.Automation.AutomationProperties.SetName(this, Tr("Últimos 7 días. ") + string.Join(", ", days.Select((d, i) => $"{today.AddDays(i - days.Count + 1).ToString("dddd", Culture)} {PlayClock.Words(d)}")));
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this);

    private static TextBlock Label(string text, string brush, double size)
    {
        var t = new TextBlock { Text = text, FontSize = size, HorizontalAlignment = HorizontalAlignment.Center };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }
}
