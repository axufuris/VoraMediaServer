using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Domain.Entities.Comics;

public class ComicSeries : MediaItem
{
    public required string SeriesKey { get; set; }
    public int? StartYear { get; set; }
    public string? Publisher { get; set; }
    public ComicDirection? Direction { get; set; }
    public string? ComicVineId { get; set; }

    public virtual ICollection<ComicRun> Runs { get; set; } = new List<ComicRun>();
    public virtual ICollection<ComicIssue> Issues { get; set; } = new List<ComicIssue>();
    public virtual ICollection<ComicSeriesName> OtherNames { get; set; } = new List<ComicSeriesName>();
}
