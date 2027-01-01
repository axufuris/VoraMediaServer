namespace Vora.Domain.Entities.Users;

public class ProfileAccessSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DayOfWeek DayOfWeek { get; set; }
    public TimeSpan StartTime { get; set; }
    public TimeSpan EndTime { get; set; }

    // The IANA zone of whoever set it. Empty is the server's.
    public string TimeZone { get; set; } = string.Empty;

    public Guid UserProfileId { get; set; }
    public virtual UserProfile UserProfile { get; set; } = null!;
}
