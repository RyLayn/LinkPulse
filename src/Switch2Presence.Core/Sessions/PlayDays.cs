namespace Switch2Presence.Core.Sessions;

/// <summary>Lo jugado en un día: cuánto, en cuántas sesiones y entre qué horas.</summary>
public sealed record PlayDay(DateTime Day, TimeSpan Total, int Sessions, DateTime From, DateTime To)
{
    /// <summary>Agrupa las sesiones por días, del más reciente al más antiguo. La que pasa de medianoche se reparte, y la suma es exacta.</summary>
    public static IReadOnlyList<PlayDay> Of(IEnumerable<SessionRecord> sessions)
    {
        var days = new Dictionary<DateTime, PlayDay>();
        foreach (var s in sessions)
        {
            var (start, seconds) = (s.Started.ToUnixTimeSeconds(), (long)s.Duration.TotalSeconds);
            var end = Math.Max(s.Ended.ToUnixTimeSeconds(), start + seconds);
            var (at, given) = (start, 0L);
            do
            {
                var from = DateTimeOffset.FromUnixTimeSeconds(at).LocalDateTime;
                var cut = Math.Min(end, new DateTimeOffset(from.Date.AddDays(1)).ToUnixTimeSeconds());
                var upTo = cut >= end ? seconds : (long)Math.Round(seconds * ((double)(cut - start) / (end - start)));
                var part = new PlayDay(from.Date, TimeSpan.FromSeconds(upTo - given), 1, from, DateTimeOffset.FromUnixTimeSeconds(cut).LocalDateTime);
                days[part.Day] = days.TryGetValue(part.Day, out var d)
                    ? d with { Total = d.Total + part.Total, Sessions = d.Sessions + 1, From = d.From < part.From ? d.From : part.From, To = d.To > part.To ? d.To : part.To }
                    : part;
                (at, given) = (cut, upTo);
            } while (at < end);
        }
        return [.. days.Values.OrderByDescending(d => d.Day)];
    }
}
