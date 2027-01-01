using Vora.Application.Settings;

namespace Vora.Application.Users.AccessHours;

public sealed record OpenTime(DateTime From, DateTime Until);

public sealed record HoursWindow(DayOfWeek Day, TimeSpan Start, TimeSpan End, TimeZoneInfo Zone);

// The times of the week a profile may use Vora, each in the time zone of whoever set it; what comes out is UTC. A
// window whose end is not after its start runs past midnight into the next day, and an end of 23:59, the last
// minute a time field offers, is the end of the day.
public sealed class WeeklyHours(IReadOnlyCollection<HoursWindow> windows)
{
    private const int DaysAhead = 8;
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);
    private static readonly TimeSpan LastMinute = new(23, 59, 0);

    private readonly record struct Span(DateTime From, DateTime Until, TimeZoneInfo Zone);

    public bool IsOpen(DateTime utcNow) => SpansAround(utcNow).Any(span => Holds(span, utcNow));

    public DateTime? OpensAt(DateTime utcNow) => NextOpening(utcNow)?.From;

    // The zone the next opening was set in.
    public TimeZoneInfo? ZoneOfNextOpening(DateTime utcNow) => NextOpening(utcNow)?.Zone;

    public DateTime? ClosesAt(DateTime utcNow)
    {
        var current = SpansAround(utcNow).Where(span => Holds(span, utcNow)).ToList();
        return current.Count > 0 && current[0].Until - utcNow < Week ? current[0].Until : null;
    }

    public IReadOnlyList<OpenTime> OpenTimes(DateTime utcNow, int days)
    {
        var end = utcNow.AddDays(days);
        return SpansAround(utcNow, days)
            .Where(span => span.Until > utcNow && span.From < end)
            .Select(span => new OpenTime(span.From, span.Until < end ? span.Until : end))
            .ToList();
    }

    public static bool IsEndOfDay(TimeSpan end) => TimeOfDay(end) >= LastMinute;

    public static TimeSpan EndAfter(TimeSpan start, TimeSpan end)
    {
        if (IsEndOfDay(end)) return Day;
        var ends = TimeOfDay(end);
        return ends <= TimeOfDay(start) ? ends + Day : ends;
    }

    private static bool Holds(Span span, DateTime utcNow) => span.From <= utcNow && utcNow < span.Until;

    private Span? NextOpening(DateTime utcNow)
    {
        var later = SpansAround(utcNow).Where(span => span.From > utcNow).ToList();
        return later.Count > 0 ? later[0] : null;
    }

    private List<Span> SpansAround(DateTime utcNow, int daysAhead = DaysAhead)
    {
        var spans = new List<Span>();
        foreach (var window in windows)
        {
            var today = TimeZoneInfo.ConvertTimeFromUtc(utcNow, window.Zone).Date;
            for (var offset = -1; offset <= daysAhead; offset++)
            {
                var date = today.AddDays(offset);
                if (date.DayOfWeek == window.Day) spans.Add(On(date, window));
            }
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

    private static Span On(DateTime date, HoursWindow window) => new(
        ScheduleClock.ToUtc(date + TimeOfDay(window.Start), window.Zone),
        ScheduleClock.ToUtc(date + EndAfter(window.Start, window.End), window.Zone),
        window.Zone);

    private static TimeSpan TimeOfDay(TimeSpan value) => TimeSpan.FromTicks(Math.Abs(value.Ticks) % Day.Ticks);
}
