namespace Vora.Domain.Entities.Books;

public class BookSeriesName
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid BookSeriesId { get; set; }
    public virtual BookSeries BookSeries { get; set; } = null!;
    public required string Name { get; set; }
    public required string MatchKey { get; set; }
}
