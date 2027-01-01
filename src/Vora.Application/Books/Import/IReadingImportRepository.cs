using Vora.Application.Media;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books.Import;

public interface IReadingImportRepository
{
    Task<List<ShelfBook>> GetShelfAsync(MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<UserReadingState>> GetStatesAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<List<ReadingHistoryEntry>> GetFinishedReadsAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    Task<List<UserMediaRating>> GetRatingsAsync(Guid profileId, IReadOnlyCollection<Guid> bookIds, CancellationToken cancellationToken = default);
    void Add(UserReadingState state);
    void Add(ReadingHistoryEntry entry);
    void Add(UserMediaRating rating);
    Task<bool> TrySaveAsync(CancellationToken cancellationToken = default);
    void Discard();
}
