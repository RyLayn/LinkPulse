using System.ComponentModel;
using System.Windows;
using Switch2Presence.Core.Library;

namespace Switch2Presence.App.Views;

/// <summary>Una sesión o un juego de la lista del historial.</summary>
public sealed record HistoryRow(long Id, string GameId, GamePlatform Platform, string Title, string? CoverUrl, string Detail, string Badge, string Duration, double Share) : INotifyPropertyChanged
{
    // Cada fila es única aunque diga lo mismo: la lista la busca mientras cambia.
    public bool Equals(HistoryRow? other) => ReferenceEquals(this, other);
    public override int GetHashCode() => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(this);

    public string? AltUrl { get; init; }
    /// <summary>Un juego con sesiones: al pulsarlo se abren sus días.</summary>
    public bool Opens { get; init; }
    public event PropertyChangedEventHandler? PropertyChanged;

    private bool _open;
    public bool IsOpen
    {
        get => _open;
        set { _open = value; foreach (var p in new[] { nameof(IsOpen), nameof(Angle), nameof(Tip), nameof(Spoken) }) PropertyChanged?.Invoke(this, new(p)); }
    }
    /// <summary>Las filas de sus días que hay ahora en la lista.</summary>
    internal List<object> Lines { get; } = [];

    public double Angle => IsOpen ? 180 : 0;
    public string Tip => !Opens ? Tr("Abrir la ficha del juego") : IsOpen ? Tr("Ocultar los días") : Tr("Ver los días");
    /// <summary>Lo que lee un lector de pantalla.</summary>
    public string Spoken => string.Join(", ", new[] { Title, Detail, Badge, Duration, Opens ? Tip : "" }.Where(t => t.Length > 0));
    public Visibility BadgeVisibility => Seen(Badge.Length > 0);
    public Visibility OpensVisibility => Seen(Opens);
    public Visibility DeleteVisibility => Seen(Id != 0);
    public Visibility CardVisibility => Seen(Id == 0);
    private static Visibility Seen(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>Título de un grupo: un día en la lista de sesiones, o un mes entre los días de un juego.</summary>
public sealed class HistoryHead(string text, string time, bool inside)
{
    public string Text => text;
    public string Time => time;
    public Thickness Space => inside ? new(64, 10, 72, 4) : new(0, 14, 48, 8);
    public double Size => inside ? 13 : 15;
}

/// <summary>Un día de un juego.</summary>
public sealed class HistoryDay(string text, string detail, string duration, double share, bool last)
{
    public string Text => text;
    public string Detail => detail;
    public string Duration => duration;
    public double Share => share;
    /// <summary>Tras el último día, un respiro antes del juego siguiente.</summary>
    public Thickness Space => new(64, 0, 72, last ? 18 : 0);
}
