using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.VideoPeople.ViewModels;
using Vora.Domain.Entities.Media;

namespace Vora.Application.VideoPeople;

public sealed record VideoFrameSource(string FilePath, TimeSpan? Duration);

public interface IVideoPeopleRepository
{
    Task<List<VideoPersonVM>> ListAsync(MediaAccessFilter access, Guid? libraryId, bool includeWithoutVideos, CancellationToken cancellationToken = default);
    Task<List<LibraryItemVM>> GetVideosAsync(Guid personId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<VideoPerson?> FindAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Guid?> FindIdByNameAsync(string name, CancellationToken cancellationToken = default);
    Task<bool> AddAsync(VideoPerson person, CancellationToken cancellationToken = default);
    Task<bool> SaveAsync(CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);
    Task MergeAsync(Guid keptId, Guid duplicateId, CancellationToken cancellationToken = default);
    Task<bool> ChangeTagsAsync(IReadOnlyCollection<Guid> mediaItemIds, IReadOnlyCollection<Guid> addPersonIds, IReadOnlyCollection<Guid> removePersonIds, CancellationToken cancellationToken = default);
    Task<VideoFrameSource?> GetFrameSourceAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
}
