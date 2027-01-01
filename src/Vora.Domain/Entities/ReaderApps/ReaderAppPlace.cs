using Vora.Domain.Entities.Users;

namespace Vora.Domain.Entities.ReaderApps;

public class ReaderAppPlace
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProfileId { get; set; }
    public virtual UserProfile Profile { get; set; } = null!;

    public string Document { get; set; } = string.Empty;
    public string Progress { get; set; } = string.Empty;
    public double Percentage { get; set; }
    public string Device { get; set; } = string.Empty;
    public string? DeviceId { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
