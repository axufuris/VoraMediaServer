using Vora.Application.Books.ViewModels;

namespace Vora.Application.Books.UpNext;

public enum BookUpNextKind
{
    None,
    NextBook,
    NextSeries
}

public class BookUpNextVM
{
    public BookUpNextKind Kind { get; set; }
    public BookListItemVM? Book { get; set; }
    public Guid? SeriesId { get; set; }
    public string? SeriesName { get; set; }
    public bool HasMissingBooks { get; set; }
    public string? PageUrl { get; set; }
    public CatalogCreditVM? Credit { get; set; }
}
