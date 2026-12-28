using Vora.Application.Media.Dtos;
using Vora.Application.Tasks;

namespace Vora.Application.Media;

public interface IPartResolutionManager
{
    Task<ResolutionsFilledIn> FillInMissingAsync(IReadOnlyCollection<Guid>? partIds = null);
}

public class PartResolutionManager(IMediaRepository repository, ITaskQueueManager taskQueue) : IPartResolutionManager
{
    public async Task<ResolutionsFilledIn> FillInMissingAsync(IReadOnlyCollection<Guid>? partIds = null)
    {
        var filledIn = await repository.FillInMissingResolutionsAsync(partIds);
        foreach (var libraryId in filledIn.LibrariesToRedraw) taskQueue.QueueGenerateLibraryPosterOverlays(libraryId);
        return filledIn;
    }
}
