using System.Globalization;
using Vora.Application.Users.ViewModels;

namespace Vora.Application.Users.AccessHours;

public static class ScheduleTimes
{
    private const string EndOfDay = "24:00";

    public static bool TryRead(string? text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        if (text?.Trim() == EndOfDay) return true;
        if (!TimeOnly.TryParse(text, CultureInfo.InvariantCulture, out var read)) return false;
        time = read.ToTimeSpan();
        return true;
    }

    public static string? ProblemWith(IEnumerable<ProfileScheduleVM>? schedules)
    {
        foreach (var schedule in schedules ?? [])
        {
            if (!Enum.IsDefined((DayOfWeek)schedule.DayOfWeek)) return "Pick a day of the week for every time block.";
            if (!TryRead(schedule.StartTime, out _)) return $"\"{schedule.StartTime}\" isn't a time. Write it like 08:00.";
            if (!TryRead(schedule.EndTime, out _)) return $"\"{schedule.EndTime}\" isn't a time. Write it like 20:00.";
        }
        return null;
    }
}
