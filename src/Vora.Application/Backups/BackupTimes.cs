using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;

namespace Vora.Application.Backups;

// When a backup runs, as someone in `Zone` reads it.
public sealed record BackupTimes(int Hour, int Minute, DayOfWeek DayOfWeek, int DayOfMonth, TimeZoneInfo Zone)
{
    private const int LastDayOfMonth = 28;
    private const int DaysInWeek = 7;

    public static BackupTimes Of(BackupSettings settings, ScheduleView view) =>
        new(settings.Hour, settings.Minute, settings.DayOfWeek, settings.DayOfMonth, view.ZoneOf(settings.TimeZone));

    public static BackupTimes Show(BackupSettings settings, ScheduleView view, TimeZoneInfo zone)
    {
        var saved = Of(settings, view);
        var shown = ScheduleView.Show(new TimeSpan(Math.Clamp(saved.Hour, 0, 23), Math.Clamp(saved.Minute, 0, 59), 0), saved.Zone, zone, view.Today(saved.Zone));
        var dayOfMonth = saved.DayOfMonth;
        if (settings.Cadence == BackupCadence.Monthly)
        {
            // The day before the 1st has no number of its own, so such a schedule is shown where it was set.
            dayOfMonth += shown.Days;
            if (dayOfMonth is < 1 or > LastDayOfMonth) return saved;
        }

        return new BackupTimes(shown.Time.Hours, shown.Time.Minutes, (DayOfWeek)(((int)saved.DayOfWeek + shown.Days + DaysInWeek) % DaysInWeek), dayOfMonth, zone);
    }

    // Times sent back as they were shown stay as they were saved. Another cadence uses another of the days, so it
    // takes all of them as sent.
    public static void Apply(BackupSettings updated, BackupSettings existing, string? sentIn, ScheduleView view)
    {
        var zone = string.IsNullOrWhiteSpace(sentIn) ? null : ScheduleClock.Find(sentIn);
        var sent = new BackupTimes(updated.Hour, updated.Minute, updated.DayOfWeek, updated.DayOfMonth, zone ?? view.ShownIn);
        if (updated.Cadence == existing.Cadence && sent == Show(existing, view, sent.Zone) with { Zone = sent.Zone })
        {
            (updated.Hour, updated.Minute, updated.DayOfWeek, updated.DayOfMonth, updated.TimeZone) =
                (existing.Hour, existing.Minute, existing.DayOfWeek, existing.DayOfMonth, existing.TimeZone);
            return;
        }

        updated.TimeZone = zone?.Id ?? view.SavedAs;
    }
}
