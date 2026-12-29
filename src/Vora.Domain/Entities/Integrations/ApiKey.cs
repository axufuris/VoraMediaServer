using Vora.Domain.Entities.Users;

namespace Vora.Domain.Entities.Integrations;

public class ApiKey
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string Prefix { get; set; } = string.Empty;
    public string KeyHash { get; set; } = string.Empty;
    public List<string> Scopes { get; set; } = new();
    public List<string> AllowedNetworks { get; set; } = new();
    public bool IsEnabled { get; set; } = true;

    public Guid ProfileId { get; set; }
    public virtual UserProfile? Profile { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public string? LastUsedFrom { get; set; }
}
