using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Books;

public class ReadAlongAsset
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid EbookId { get; set; }
    public virtual Book Ebook { get; set; } = null!;
    public Guid AudiobookId { get; set; }
    public virtual Book Audiobook { get; set; } = null!;

    public ReadAlongStatus Status { get; set; }
    public double Coverage { get; set; }
    public string? Model { get; set; }
    public int MapVersion { get; set; }
    public string? BookFingerprint { get; set; }
    public string? AudioFingerprint { get; set; }
    public long BookBytes { get; set; }
    public long AudioBytes { get; set; }
    public bool IsBesideBook { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
