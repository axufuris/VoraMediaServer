using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Comics;

public class ComicIssue : MediaItem
{
    public Guid ComicSeriesId { get; set; }
    public virtual ComicSeries ComicSeries { get; set; } = null!;

    public Guid ComicRunId { get; set; }
    public virtual ComicRun ComicRun { get; set; } = null!;

    public ComicIssueKind Kind { get; set; }
    public required string IssueKey { get; set; }
    public string? Number { get; set; }
    public string? NumberEnd { get; set; }
    public int? VolumeNumber { get; set; }
    public int? VolumeNumberEnd { get; set; }
    public decimal SortNumber { get; set; }
    public int ReadingOrder { get; set; }
    public bool IsCollected { get; set; }
    public string? StoryTitle { get; set; }
    public string? Publisher { get; set; }
    public string? Writers { get; set; }
    public int? PageCount { get; set; }
    public ComicDirection? Direction { get; set; }
    public string? ComicVineId { get; set; }

    public virtual ICollection<ComicIssueTopic> Topics { get; set; } = new List<ComicIssueTopic>();
}
