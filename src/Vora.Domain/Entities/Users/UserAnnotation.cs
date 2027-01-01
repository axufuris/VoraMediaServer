using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Users;

public class UserAnnotation
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProfileId { get; set; }
    public virtual UserProfile Profile { get; set; } = null!;

    public Guid MediaItemId { get; set; }
    public virtual MediaItem MediaItem { get; set; } = null!;

    public AnnotationKind Kind { get; set; }
    public double? PositionSeconds { get; set; }
    public string? Locator { get; set; }
    public int? PageIndex { get; set; }
    public string? QuotedText { get; set; }
    public string? Note { get; set; }
    public string? Color { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
