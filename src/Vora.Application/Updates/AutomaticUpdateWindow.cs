using System.Globalization;

namespace Vora.Application.Updates;

public sealed record AutomaticUpdateWindow(TimeSpan Start, TimeSpan End)
{
    public static readonly TimeSpan DefaultStart = TimeSpan.FromHours(3);
    public static readonly TimeSpan DefaultEnd = TimeSpan.FromHours(5);

    public TimeSpan Length => End > Start ? End - Start : End + TimeSpan.FromDays(1) - Start;

    public bool IsValid => Start >= TimeSpan.Zero && Start < TimeSpan.FromDays(1)
                           && End >= TimeSpan.Zero && End < TimeSpan.FromDays(1)
                           && Start != End;

    public DateTime? OpenedAt(DateTime localNow)
    {
        if (!IsValid) return null;
        var time = localNow.TimeOfDay;
        var today = localNow.Date;
        if (Start < End) return time >= Start && time < End ? today + Start : null;
        if (time >= Start) return today + Start;
        if (time < End) return today.AddDays(-1) + Start;
        return null;
    }

    public TimeSpan? Remaining(DateTime localNow) => OpenedAt(localNow) is { } opened ? opened + Length - localNow : null;

    public string Describe() => $"{Clock(Start)} to {Clock(End)}";

    public static string Clock(TimeSpan time) => time.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

    public static TimeSpan? ParseClock(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), "HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time.ToTimeSpan()
            : null;
}
