using Microsoft.Extensions.Logging;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;

namespace Vora.Application.Metadata;

public interface ISeasonRatingsRefresher
{
    Task RefreshAllAsync();
    Task<int> RefreshLibraryAsync(Guid libraryId);
}

public sealed class SeasonRatingsRefresher(
    ILibraryRepository libraries,
    IMediaRepository media,
    IMetadataFetchService fetchService,
    ITaskQueueManager taskQueue,
    ILogger<SeasonRatingsRefresher> logger) : ISeasonRatingsRefresher
{
    public async Task RefreshAllAsync()
    {
        foreach (var library in await libraries.GetAllLibrariesAsync())
        {
            if (await RefreshAsync(library) > 0) taskQueue.QueueGenerateLibraryPosterOverlays(library.Id, library.Name);
        }
    }

    public async Task<int> RefreshLibraryAsync(Guid libraryId) =>
        await libraries.GetProjectedByIdAsync(libraryId, library => library) is { } found ? await RefreshAsync(found) : 0;

    private async Task<int> RefreshAsync(MediaLibrary library)
    {
        var changed = new List<StoredSeasonRatings>();
        foreach (var season in await media.GetStoredSeasonRatingsAsync(library.Id))
        {
            var (rating1, name1, rating2, name2) = fetchService.GetStoredSeasonRatings(library, season);
            var wanted = season with
            {
                Rating1 = season.Rating1Locked ? season.Rating1 : rating1,
                Name1 = season.Rating1Locked ? season.Name1 : name1,
                Rating2 = season.Rating2Locked ? season.Rating2 : rating2,
                Name2 = season.Rating2Locked ? season.Name2 : name2
            };
            if (wanted != season) changed.Add(wanted);
        }

        if (changed.Count == 0) return 0;

        await media.SetSeasonRatingsAsync(changed);
        logger.LogInformation(
            "Set the ratings of {Count} season(s) in {Library} from their own scores: a season keeps its score only in a slot whose source comes with the library's metadata, and draws its show's in the others.",
            changed.Count, library.Name);
        return changed.Count;
    }
}
