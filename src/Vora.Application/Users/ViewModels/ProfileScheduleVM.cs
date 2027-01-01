namespace Vora.Application.Users.ViewModels;

public class ProfileScheduleVM
{
    public int DayOfWeek { get; set; }
    public string StartTime { get; set; } = string.Empty;
    public string EndTime { get; set; } = string.Empty;

    // Where the block was set, which may not be the zone its times are shown in.
    public string? TimeZone { get; set; }
}