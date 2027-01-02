using Vora.Domain.Entities.Media;

namespace Vora.Domain.Entities.Comics;

public class ComicTextRead
{
    public Guid MediaPartId { get; set; }
    public virtual MediaPart MediaPart { get; set; } = null!;

    public long FileBytes { get; set; }
    public string? Fingerprint { get; set; }
    public int Version { get; set; }
    public int PagesRead { get; set; }
    public int Pages { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
