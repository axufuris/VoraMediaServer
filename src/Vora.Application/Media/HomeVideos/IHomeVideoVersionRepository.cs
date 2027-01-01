using Vora.Plugins.Providers.Local;

namespace Vora.Application.Media.HomeVideos;

public sealed record HomeVideo(Guid Id, string Title, DateTime AddedAt, bool IsKeptApart, bool IsPlaying, IReadOnlyList<HomeVideoFile> Files);

public sealed record HomeVideoLibrary(IReadOnlyList<string> Folders, IReadOnlyList<HomeVideo> Videos);

public sealed record HomeVideoToAdd(Guid FileId, string Title, DateOnly? Date);

public interface IHomeVideoVersionRepository
{
    Task<HomeVideoLibrary?> GetLibraryAsync(Guid libraryId);
    Task<Guid?> GetHomeVideoLibraryOfAsync(Guid mediaItemId);
    Task<List<(Guid Id, HomeVideoFile File)>> GetFilesAsync(Guid mediaItemId);
    Task MergeAsync(Guid keeperId, Guid duplicateId, string title);
    Task<List<Guid>> SplitAsync(Guid mediaItemId, IReadOnlyList<HomeVideoToAdd> videos);
    Task AllowMergingAsync(IReadOnlyCollection<Guid> mediaItemIds);
}
