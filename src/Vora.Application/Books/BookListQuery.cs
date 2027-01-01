using Vora.Domain.Enums;

namespace Vora.Application.Books;

public enum BookSort
{
    Title,
    Author,
    Series,
    Released,
    RecentlyAdded,
    RecentlyListened,
    Length
}

public enum ReadingStatus
{
    NotStarted,
    InProgress,
    Finished
}

public enum BookPersonRole
{
    Author,
    Narrator
}

public sealed record BookListQuery
{
    public const int LargestPage = 500;

    public Guid? LibraryId { get; init; }
    public BookFormat? Format { get; init; }
    public Guid? SeriesId { get; init; }
    public Guid? PersonId { get; init; }
    public string? Search { get; init; }
    public ReadingStatus? Status { get; init; }
    public bool FavoritesOnly { get; init; }
    public bool UnmatchedOnly { get; init; }
    public BookSort Sort { get; init; }
    public bool Descending { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = 100;
}
