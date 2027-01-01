namespace Vora.Domain.Entities.Books;

public class BookSeries
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string MatchKey { get; set; }
    public string? Overview { get; set; }

    public virtual ICollection<Book> Books { get; set; } = new List<Book>();
    public virtual ICollection<BookSeriesName> OtherNames { get; set; } = new List<BookSeriesName>();
}
