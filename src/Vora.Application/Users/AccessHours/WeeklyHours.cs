namespace Vora.Application.Users.AccessHours;

public sealed record HoursWindow(DayOfWeek Day, TimeSpan Start, TimeSpan End);

// The times of the week a profile may use Vora, in the server's own time. A window whose end is not after its
// start runs past midnight into the next day, and an end of 23:59, the last minute a time field offers, is the
// end of the day.
public sealed class WeeklyHours(IReadOnlyCollection<HoursWindow> windows)
{
    private const int DaysAhead = 8;
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan LastMinute = new(23, 59, 0);

    private readonly record struct Span(DateTime From, DateTime Until);

    public bool IsOpen(DateTime localNow) => SpansAround(localNow).Any(span => Holds(span, localNow));

    public DateTime? OpensAt(DateTime localNow)
    {
        var later = SpansAround(localNow).Where(span => span.From > localNow).ToList();
        return later.Count > 0 ? later[0].From : null;
    }

    public DateTime? ClosesAt(DateTime localNow)
    {
        var current = SpansAround(localNow).Where(span => Holds(span, localNow)).ToList();
        return current.Count > 0 && current[0].Until < localNow.Date.AddDays(DaysAhead) ? current[0].Until : null;
    }

    private static bool Holds(Span span, DateTime localNow) => span.From <= localNow && localNow < span.Until;

    private List<Span> SpansAround(DateTime localNow)
    {
        var spans = new List<Span>();
        for (var offset = -1; offset <= DaysAhead; offset++)
        {
            var date = localNow.Date.AddDays(offset);
            spans.AddRange(windows.Where(window => window.Day == date.DayOfWeek).Select(window => On(date, window)));
        }

        var joined = new List<Span>();
        foreach (var span in spans.OrderBy(span => span.From))
        {
            if (joined.Count > 0 && span.From <= joined[^1].Until)
            {
                if (span.Until > joined[^1].Until) joined[^1] = joined[^1] with { Until = span.Until };
                continue;
            }
            joined.Add(span);
        }
        return joined;
    }

    private static Span On(DateTime date, HoursWindow window)
    {
        var start = TimeOfDay(window.Start);
        var end = TimeOfDay(window.End);
        if (end >= LastMinute) end = Day;
        else if (end <= start) end += Day;
        return new Span(date + start, date + end);
    }

    private static TimeSpan TimeOfDay(TimeSpan value) => TimeSpan.FromTicks(Math.Abs(value.Ticks) % Day.Ticks);
}
