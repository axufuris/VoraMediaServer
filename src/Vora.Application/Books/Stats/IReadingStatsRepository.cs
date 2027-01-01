using Vora.Application.Media;

namespace Vora.Application.Books.Stats;

public interface IReadingStatsRepository
{
    Task<List<FinishedRead>> GetFinishedAsync(Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<int> CountFinishedWithoutDateAsync(Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken = default);
}
