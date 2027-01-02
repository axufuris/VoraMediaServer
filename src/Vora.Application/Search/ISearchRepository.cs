using Vora.Application.Media;
using Vora.Application.Search.ViewModels;
using Vora.Application.VideoPeople.ViewModels;

namespace Vora.Application.Search;

public interface ISearchRepository
{
    Task<IEnumerable<MediaSearchResultVM>> SearchMediaAsync(
        string mediaType,
        string query,
        int limit,
        bool hasAllAccess,
        List<Guid> allowedLibs,
        List<string> allowedMovieRatings,
        List<string> allowedTvRatings,
        bool blockUnrated);

    Task<IEnumerable<ActorSearchResultVM>> SearchActorsAsync(string query, int limit);
    Task<List<BookPersonSearchResultVM>> SearchBookPeopleAsync(string query, int limit, ReadingSearchViewer viewer, CancellationToken cancellationToken = default);
    Task<List<VideoPersonVM>> SearchVideoPeopleAsync(string query, int limit, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<IEnumerable<CollectionSearchResultVM>> SearchCollectionsAsync(string query, int limit, MediaAccessFilter access, DateOnly today);
}
