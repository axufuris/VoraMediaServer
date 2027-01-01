namespace Vora.Domain.Entities.Books;

public class BookWork
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Title { get; set; }
    public required string MatchKey { get; set; }

    public virtual ICollection<Book> Editions { get; set; } = new List<Book>();
}
