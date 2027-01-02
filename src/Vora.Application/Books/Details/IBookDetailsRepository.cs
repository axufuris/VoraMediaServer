using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Books.Details;

public static class BookDetail
{
    public const string Title = "Title";
    public const string Subtitle = "Subtitle";
    public const string Overview = "Overview";
    public const string Authors = "Authors";
    public const string Narrators = "Narrators";
    public const string Series = "Series";
    public const string Publisher = "Publisher";
    public const string Language = "Language";
    public const string ReleaseDate = "ReleaseDate";
    public const string Cover = "Cover";
    public const string Genres = "Genres";
    public const string Rating = "Rating";
    public const string Chapters = "Chapters";
    public const string Picture = "Picture";
    public const string Biography = "Biography";
}

public sealed record BookToLookUp
{
    public required Guid Id { get; init; }
    public required Guid LibraryId { get; init; }
    public required BookFormat Format { get; init; }
    public required string Title { get; init; }
    public string? Author { get; init; }
    public string? Narrator { get; init; }
    public string? Isbn { get; init; }
    public string? Asin { get; init; }
    public int? Year { get; init; }
    public double? LengthSeconds { get; init; }
    public bool HasCover { get; init; }
    public bool IsTitleLocked { get; init; }
    public int Chapters { get; init; }
    public IReadOnlyList<KnownCatalogLink> Links { get; init; } = [];
    public IReadOnlyList<BookAuthorToLookUp> Authors { get; init; } = [];
}

public sealed record KnownCatalogLink(string ProviderId, string? ExternalId, string? Region, IReadOnlyList<string> Supplied, DateTime CheckedAt);

public sealed record BookAuthorToLookUp(Guid Id, string Name, bool IsComplete, IReadOnlyList<string> ProvidersAsked);

public sealed record FoundBook(BookMetadata Book, string? CoverUrl, string? Language, BookChapterList? Chapters, string ProviderName);

public sealed record FoundAuthor(BookAuthorMetadata Author, string? PictureUrl);

public interface IBookDetailsRepository
{
    Task<List<Guid>> GetDueAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime askAgainBefore, DateTime? refreshedBefore, CancellationToken cancellationToken = default);
    Task<List<Guid>> GetToAskAgainAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime matchedBefore, CancellationToken cancellationToken = default);
    Task<BookToLookUp?> GetAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task SaveFoundAsync(Guid bookId, string providerId, FoundBook found, bool isChosen, CancellationToken cancellationToken = default);
    Task SaveNotFoundAsync(Guid bookId, string providerId, CancellationToken cancellationToken = default);
    Task SaveAuthorAsync(Guid actorId, string providerId, FoundAuthor? found, CancellationToken cancellationToken = default);
}
