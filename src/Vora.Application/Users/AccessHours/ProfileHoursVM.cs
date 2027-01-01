namespace Vora.Application.Users.AccessHours;

public class ProfileHoursVM
{
    public bool IsLimited { get; set; }
    public bool IsOpen { get; set; } = true;
    public DateTime? OpensAt { get; set; }
    public DateTime? ClosesAt { get; set; }
    public string? Message { get; set; }
    public string TimeZone { get; set; } = string.Empty;

    public static ProfileHoursVM From(HoursStatus? status, string timeZone) => status is null
        ? new ProfileHoursVM { TimeZone = timeZone }
        : new ProfileHoursVM { IsLimited = true, IsOpen = status.IsOpen, OpensAt = status.OpensAt, ClosesAt = status.ClosesAt, Message = status.Message, TimeZone = timeZone };
}
