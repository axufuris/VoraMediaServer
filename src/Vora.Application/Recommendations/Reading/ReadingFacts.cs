using Vora.Application.SmartLists;

namespace Vora.Application.Recommendations.Reading;

public sealed record ReadingTitle(
    Guid Id,
    string Title,
    ReadingShelfKind Kind,
    Guid LibraryId,
    Guid GroupId,
    Guid? SeriesId,
    decimal? Rating,
    string? Byline,
    IReadOnlyList<string> Topics,
    IReadOnlyList<Guid> People);

public sealed record ReadingMark(Guid TitleId, bool IsStarted, DateTime? LastReadAt, decimal? Rating, DateTime? RatedAt, bool IsFavorite);

public sealed record ReadingFacts(
    IReadOnlyList<ReadingTitle> Titles,
    IReadOnlyList<ReadingMark> Marks,
    IReadOnlySet<Guid> FavoritePeople);

public interface IReadingTasteRepository
{
    Task<ReadingFacts> GetFactsAsync(Guid profileId, ReadingShelfKind kind, CancellationToken cancellationToken = default);
    Task<DateTime?> GetLastActivityAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<ReadingShelfKind?> GetLibraryKindAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task<List<Guid>> GetNearestAsync(Guid titleId, ReadingShelfKind kind, Guid? libraryId, int count, CancellationToken cancellationToken = default);
    Task<List<Guid>> GetNearestAsync(float[] vector, string embeddingModel, ReadingShelfKind kind, Guid? libraryId, int count, CancellationToken cancellationToken = default);
    Task<HashSet<Guid>> GetOpenableAsync(IReadOnlyCollection<Guid> titleIds, Media.MediaAccessFilter access, IReadOnlyCollection<Guid> libraryIds, IReadOnlyCollection<Guid> excludedLibraryIds, CancellationToken cancellationToken = default);
}
