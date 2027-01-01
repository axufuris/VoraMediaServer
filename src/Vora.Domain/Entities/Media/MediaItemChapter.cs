using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Media;

public class MediaItemChapter
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid MediaItemId { get; set; }
    public virtual MediaItem MediaItem { get; set; } = null!;

    public int Position { get; set; }
    public required string Title { get; set; }
    public double StartSeconds { get; set; }
    public double EndSeconds { get; set; }
    public ChapterSource Source { get; set; }
}
