using Vora.Domain.Entities.Users;

namespace Vora.Domain.Entities.Iptv;

public class ProgramReminder
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProfileId { get; set; }
    public virtual UserProfile? Profile { get; set; }

    public Guid ChannelId { get; set; }
    public virtual IptvChannel? Channel { get; set; }

    public string ProgramId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? NotifiedAt { get; set; }
}
