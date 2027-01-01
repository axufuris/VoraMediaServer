namespace Vora.Domain.Entities.Library;

public class UnreadableLibraryFile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid LibraryId { get; set; }
    public virtual MediaLibrary Library { get; set; } = null!;

    public required string FilePath { get; set; }
    public long SizeBytes { get; set; }
    public DateTime ModifiedAt { get; set; }
    public required string Reason { get; set; }
    public DateTime FoundAt { get; set; } = DateTime.UtcNow;
}
