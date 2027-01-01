namespace Vora.Application.Settings.Schedules;

// The time zone of whoever is asking, as their app sent it. Null when it sent none, or nobody is asking.
public interface IViewerTimeZone
{
    TimeZoneInfo? Zone { get; }
}

public interface IScheduleViewer
{
    Task<ScheduleView> GetAsync();
}

// A repeating schedule is saved as the clock time its owner typed and their time zone, never as a UTC time of day:
// 08:00 in Chicago is 14:00 UTC in winter and 13:00 in summer. Each run's moment is worked out from the two. A
// schedule without a zone of its own follows the server's.
public sealed record ScheduleView(TimeZoneInfo Server, TimeZoneInfo? Viewer, DateTime UtcNow)
{
    public static ScheduleView Of(string? serverTimeZone, TimeZoneInfo? viewer, DateTime utcNow) =>
        new(ScheduleClock.Resolve(serverTimeZone), viewer, utcNow);

    public TimeZoneInfo ShownIn => Viewer ?? Server;

    public string SavedAs => Viewer?.Id ?? string.Empty;

    public TimeZoneInfo ZoneOf(string? saved) =>
        !string.IsNullOrWhiteSpace(saved) && ScheduleClock.Find(saved) is { } zone ? zone : Server;

    public ShownTime Show(TimeSpan time, string? savedZone) => Show(time, savedZone, Today(ZoneOf(savedZone)));

    public ShownTime Show(TimeSpan time, string? savedZone, DateOnly date) => Show(time, ZoneOf(savedZone), ShownIn, date);

    public DateOnly Today(TimeZoneInfo zone) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(UtcNow, zone));

    public static ShownTime Show(TimeSpan time, TimeZoneInfo from, TimeZoneInfo to, DateOnly date)
    {
        if (from.Id == to.Id) return new ShownTime(0, time);
        var moment = ScheduleClock.ToUtc(date.ToDateTime(TimeOnly.MinValue) + time, from);
        var shown = TimeZoneInfo.ConvertTimeFromUtc(moment, to);
        return new ShownTime(DateOnly.FromDateTime(shown).DayNumber - date.DayNumber, shown.TimeOfDay);
    }
}

// Days is how far the date moves on the way: 23:00 in Chicago is 00:00 the next day in New York.
public readonly record struct ShownTime(int Days, TimeSpan Time);

public sealed class ScheduleViewer(ISystemSettingsRepository settings, IViewerTimeZone viewer, TimeProvider time) : IScheduleViewer
{
    public async Task<ScheduleView> GetAsync() =>
        ScheduleView.Of((await settings.GetSettingsAsync()).ScheduleTimeZone, viewer.Zone, time.GetUtcNow().UtcDateTime);
}
