using Vora.Application.Settings.Schedules;
using Vora.Application.Users.ViewModels;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Users.AccessHours;

// Time blocks as the person looking at them reads them. In another zone a block can start on another day.
public static class ScheduleBlocks
{
    private const int DaysInWeek = 7;

    public static ProfileScheduleVM Show(DayOfWeek day, TimeSpan start, TimeSpan end, string? savedZone, ScheduleView view)
    {
        var zone = view.ZoneOf(savedZone);
        var block = new ProfileScheduleVM { DayOfWeek = (int)day, StartTime = ServerSchedules.Clock(start), EndTime = ServerSchedules.Clock(end), TimeZone = zone.Id };
        if (zone.Id == view.ShownIn.Id) return block;

        var today = view.Today(zone);
        var date = today.AddDays(((int)day - (int)today.DayOfWeek + DaysInWeek) % DaysInWeek);
        var opens = view.Show(start, savedZone, date);
        var closes = view.Show(WeeklyHours.EndAfter(start, end), savedZone, date);
        if (opens.Days == 0 && opens.Time == start && (closes.Time == end || WeeklyHours.IsEndOfDay(end) && closes.Time == TimeSpan.Zero)) return block;

        block.DayOfWeek = ((int)day + opens.Days + DaysInWeek) % DaysInWeek;
        block.StartTime = ServerSchedules.Clock(opens.Time);
        block.EndTime = ServerSchedules.Clock(closes.Time);
        return block;
    }

    public static void ShowTo(this UserVM account, ScheduleView view)
    {
        foreach (var profile in account.Profiles)
        {
            profile.AccessSchedules = profile.AccessSchedules
                .Select(block => ScheduleTimes.TryRead(block.StartTime, out var start) && ScheduleTimes.TryRead(block.EndTime, out var end)
                    ? Show((DayOfWeek)block.DayOfWeek, start, end, block.TimeZone, view)
                    : block)
                .ToList();
        }
    }

    // A block sent back as it was shown stays as it was saved; any other is in the sender's zone.
    public static List<ProfileAccessSchedule> Read(Guid profileId, IEnumerable<ProfileScheduleVM> sent, IEnumerable<ProfileAccessSchedule> saved, ScheduleView view)
    {
        var unmatched = saved.ToList();
        var blocks = new List<ProfileAccessSchedule>();
        foreach (var block in sent)
        {
            if (!ScheduleTimes.TryRead(block.StartTime, out var start) || !ScheduleTimes.TryRead(block.EndTime, out var end)) continue;
            var (from, until) = (ServerSchedules.Clock(start), ServerSchedules.Clock(end));
            var same = unmatched.Find(old => Show(old.DayOfWeek, old.StartTime, old.EndTime, old.TimeZone, view) is var shown
                && shown.DayOfWeek == block.DayOfWeek && shown.StartTime == from && shown.EndTime == until);
            if (same != null) unmatched.Remove(same);
            blocks.Add(new ProfileAccessSchedule
            {
                UserProfileId = profileId,
                DayOfWeek = same?.DayOfWeek ?? (DayOfWeek)block.DayOfWeek,
                StartTime = same?.StartTime ?? start,
                EndTime = same?.EndTime ?? end,
                TimeZone = same?.TimeZone ?? view.SavedAs
            });
        }
        return blocks;
    }
}
