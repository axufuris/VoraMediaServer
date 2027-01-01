using Vora.Domain.Entities.Users;

namespace Vora.Domain.Entities.ReaderApps;

public class ReaderAppKey
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProfileId { get; set; }
    public virtual UserProfile? Profile { get; set; }

    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastUsedAt { get; set; }
    public string? LastUsedFrom { get; set; }
}
