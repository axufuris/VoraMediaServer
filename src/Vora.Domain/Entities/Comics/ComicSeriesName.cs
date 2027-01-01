namespace Vora.Domain.Entities.Comics;

public class ComicSeriesName
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ComicSeriesId { get; set; }
    public virtual ComicSeries ComicSeries { get; set; } = null!;
    public Guid LibraryId { get; set; }
    public required string Name { get; set; }
    public required string SeriesKey { get; set; }
}
