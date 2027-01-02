namespace Vora.Domain.Entities.Media;

public class VideoPerson
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = string.Empty;
    public string NameKey { get; set; } = string.Empty;
    public string? PhotoUrl { get; set; }
    public DateOnly? Birthday { get; set; }
    public string? Note { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    public ICollection<VideoPersonTag> Tags { get; set; } = new List<VideoPersonTag>();
}

public class VideoPersonTag
{
    public Guid PersonId { get; set; }
    public VideoPerson? Person { get; set; }
    public Guid MediaItemId { get; set; }
    public MediaItem? MediaItem { get; set; }
}
