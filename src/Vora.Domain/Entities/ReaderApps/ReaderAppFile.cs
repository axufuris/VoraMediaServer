using Vora.Domain.Entities.Media;

namespace Vora.Domain.Entities.ReaderApps;

public class ReaderAppFile
{
    public Guid MediaPartId { get; set; }
    public virtual MediaPart MediaPart { get; set; } = null!;

    public string Fingerprint { get; set; } = string.Empty;
    public string NameFingerprint { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
}
