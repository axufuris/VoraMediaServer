namespace Vora.Domain.Entities.Streaming;

public class OfflineCopyRequest
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid OfflineCopyId { get; set; }
    public virtual OfflineCopy OfflineCopy { get; set; } = null!;
    public Guid ProfileId { get; set; }
    public Guid? ClientDeviceId { get; set; }
    public DateTime RequestedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CollectedAt { get; set; }
}
