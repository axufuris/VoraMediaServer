using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Streaming;

public class OfflineCopy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid MediaItemId { get; set; }
    public Guid MediaPartId { get; set; }
    public OfflineQuality Quality { get; set; }
    public string SourceVersion { get; set; } = string.Empty;
    public OfflineCopyStatus Status { get; set; }
    public long EstimatedBytes { get; set; }
    public long? SizeBytes { get; set; }
    public string? Problem { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? FinishedAt { get; set; }

    public virtual ICollection<OfflineCopyRequest> Requests { get; set; } = new List<OfflineCopyRequest>();
}
