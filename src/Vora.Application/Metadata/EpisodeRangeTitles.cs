using Microsoft.Extensions.Logging;
using Vora.Application.Media;
using Vora.Application.Tasks;

namespace Vora.Application.Metadata;

public interface IEpisodeRangeTitles
{
    Task QueueMergeAsync();
}

public sealed class EpisodeRangeTitles(IMediaRepository media, ITaskQueueManager tasks, ILogger<EpisodeRangeTitles> logger) : IEpisodeRangeTitles
{
    public static readonly DateTime MergedSince = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);

    public async Task QueueMergeAsync()
    {
        var libraryIds = await media.ForgetMetadataOfEpisodeRangesRefreshedBeforeAsync(MergedSince);
        foreach (var libraryId in libraryIds) tasks.QueueRefreshLibraryMetadata(libraryId);

        if (libraryIds.Count > 0)
        {
            logger.LogInformation("Refreshing files that hold more than one episode in {Count} libraries so they carry every episode's title.", libraryIds.Count);
        }
    }
}
