using Vora.Domain.Entities.Media;

namespace Vora.Domain.Entities.Users;

public class UserReadingState
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ProfileId { get; set; }
    public virtual UserProfile Profile { get; set; } = null!;

    public Guid MediaItemId { get; set; }
    public virtual MediaItem MediaItem { get; set; } = null!;

    public double? PositionSeconds { get; set; }
    public string? Locator { get; set; }
    public int? PageIndex { get; set; }
    public double Progress { get; set; }

    public bool IsFinished { get; set; }
    public int TimesFinished { get; set; }
    public bool IsHiddenFromContinue { get; set; }
    public double? PlaybackSpeed { get; set; }
    public string? DeviceName { get; set; }

    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public DateTime? LastReadAt { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}
