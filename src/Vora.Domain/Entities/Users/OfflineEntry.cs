namespace Vora.Domain.Entities.Users;

public class OfflineEntry
{
    public Guid ProfileId { get; set; }
    public virtual UserProfile Profile { get; set; } = null!;

    public Guid Key { get; set; }
    public DateTime ReceivedAt { get; set; } = DateTime.UtcNow;
}
