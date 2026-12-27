using System.Windows;
using System.Windows.Controls;

namespace Switch2Presence.App.Controls;

/// <summary>Fila de tarjetas que se reutiliza al desplazarse: cambia de juegos sin volver a crear sus controles, que es lo que más tarda.</summary>
public sealed class CardRow : StackPanel
{
    public static readonly DependencyProperty ItemsProperty = DependencyProperty.Register(nameof(Items), typeof(Array), typeof(CardRow), new PropertyMetadata(null, (d, _) => ((CardRow)d).Fill()));
    public Array? Items { get => (Array?)GetValue(ItemsProperty); set => SetValue(ItemsProperty, value); }
    public DataTemplate? Card { get; set; }

    public CardRow() => Orientation = Orientation.Horizontal;

    private void Fill()
    {
        var count = Items?.Length ?? 0;
        while (Children.Count < count) Children.Add(new ContentPresenter { ContentTemplate = Card });
        if (Children.Count > count) Children.RemoveRange(count, Children.Count - count);
        for (var i = 0; i < count; i++)
        {
            var (card, item) = ((ContentPresenter)Children[i], Items!.GetValue(i));
            if (ReferenceEquals(card.Content, item)) card.Content = null; // El mismo juego pudo cambiar por dentro: favorito, portada…
            card.Content = item;
        }
    }
}
