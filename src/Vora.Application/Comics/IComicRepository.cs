using Vora.Application.Books;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Search.ViewModels;
using Vora.Domain.Enums;

namespace Vora.Application.Comics;

public enum ComicSeriesSort
{
    Title,
    StartYear,
    RecentlyAdded,
    RecentlyRead
}

public sealed record ComicSeriesQuery
{
    public const int LargestPage = 200;

    public Guid? LibraryId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TopicId { get; init; }
    public string? Publisher { get; init; }
    public string? Search { get; init; }
    public ReadingStatus? Status { get; init; }
    public bool FavoritesOnly { get; init; }
    public bool UnmatchedOnly { get; init; }
    public ComicSeriesSort Sort { get; init; }
    public bool Descending { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = 100;
}

public sealed record ComicIssueQuery
{
    public Guid? SeriesId { get; init; }
    public Guid? RunId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TopicId { get; init; }
    public bool? Collected { get; init; }
    public Guid? LibraryId { get; init; }
    public bool FavoritesOnly { get; init; }
    public int Skip { get; init; }
    public int Take { get; init; } = 100;
}

public sealed record ComicFacts(Guid Id, Guid SeriesId, int PageCount, ComicDirection Direction);

public sealed record ComicFile(Guid Id, string Path);

public interface IComicRepository
{
    Task<ComicSeriesPageVM> ListSeriesAsync(ComicSeriesQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ComicSearchResultVM>> SearchAsync(string text, Guid? profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default);
    Task<List<ComicSeriesListItemVM>> GetSeriesItemsAsync(IReadOnlyCollection<Guid> seriesIds, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ComicIssueListItemVM>> GetIssueItemsAsync(IReadOnlyCollection<Guid> issueIds, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicSeriesDetailsVM?> GetSeriesAsync(Guid seriesId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicIssuePageVM> ListIssuesAsync(ComicIssueQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicIssueDetailsVM?> GetIssueAsync(Guid issueId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicPictureCreditsVM> GetPictureCreditsAsync(Guid? libraryId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ComicTopicVM>> ListTopicsAsync(ComicTopicKind kind, Guid? libraryId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ComicPersonVM>> ListPeopleAsync(Guid? libraryId, Guid? profileId, MediaAccessFilter access, Guid? favoritesOf = null, CancellationToken cancellationToken = default);
    Task<List<ComicPublisherVM>> ListPublishersAsync(Guid? libraryId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ContinueReadingComicVM>> GetContinueReadingAsync(Guid profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default);
    Task<ComicHistoryPageVM> GetHistoryAsync(Guid profileId, MediaAccessFilter access, int skip, int take, CancellationToken cancellationToken = default);
    Task<ComicFacts?> GetFactsAsync(Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<Guid?> GetLastReadIssueAsync(Guid profileId, Guid seriesId, CancellationToken cancellationToken = default);
    Task<List<Guid>?> GetIssueIdsAsync(Guid seriesId, Guid? throughIssueId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<ComicFile>> GetFilesAsync(Guid issueId, CancellationToken cancellationToken = default);
}
