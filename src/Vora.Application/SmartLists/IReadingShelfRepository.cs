using Vora.Application.Media;
using Vora.Domain.Enums;

namespace Vora.Application.SmartLists;

public enum ReadingShelfKind
{
    Book,
    Audiobook,
    ComicSeries,
    ComicIssue
}

public enum ReadingShelfScope
{
    Everything,
    Favorites,
    FromFavorites
}

public sealed record ReadingShelfPick(Guid Id, ReadingShelfKind Kind);

public sealed record ReadingShelfQuery
{
    public const int LargestRow = 100;

    public IReadOnlyCollection<ReadingShelfKind> Kinds { get; init; } = [];
    public ReadingShelfScope Scope { get; init; }
    public IReadOnlyCollection<Guid> LibraryIds { get; init; } = [];
    public IReadOnlyCollection<Guid> ExcludedLibraryIds { get; init; } = [];
    public int? Decade { get; init; }
    public DateTime? AddedSince { get; init; }
    public bool UnreadOnly { get; init; }
    public SmartListSortBy Sort { get; init; }
    public int Limit { get; init; } = 20;
}

public interface IReadingShelfRepository
{
    Task<List<ReadingShelfPick>> PickAsync(ReadingShelfQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ReadingShelfPick>> NextBooksAsync(ReadingShelfQuery query, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
}
