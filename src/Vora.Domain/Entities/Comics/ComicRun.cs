namespace Vora.Domain.Entities.Comics;

public class ComicRun
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ComicSeriesId { get; set; }
    public virtual ComicSeries ComicSeries { get; set; } = null!;

    public int? VolumeNumber { get; set; }
    public int? StartYear { get; set; }
    public string? Publisher { get; set; }
    public string? ComicVineId { get; set; }

    public virtual ICollection<ComicIssue> Issues { get; set; } = new List<ComicIssue>();
}
