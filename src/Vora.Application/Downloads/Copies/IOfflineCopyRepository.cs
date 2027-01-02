using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads.Copies;

public interface IOfflineCopyRepository
{
    Task<OfflineCopy?> FindAsync(Guid partId, OfflineQuality quality, string sourceVersion, CancellationToken cancellationToken = default);
    Task<OfflineCopy?> GetAsync(Guid copyId, CancellationToken cancellationToken = default);
    Task<OfflineCopy> AddAsync(OfflineCopy copy, CancellationToken cancellationToken = default);
    Task<Guid> RequestAsync(Guid copyId, Guid profileId, Guid? clientDeviceId, CancellationToken cancellationToken = default);
    Task TryAgainAsync(Guid copyId, CancellationToken cancellationToken = default);
    Task SentAsync(Guid copyId, Guid requestId, bool isWhole, DateTime at, CancellationToken cancellationToken = default);
    Task<List<OfflineCopy>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<MediaPart?> GetPartAsync(Guid partId, CancellationToken cancellationToken = default);
    Task<bool> FinishAsync(Guid copyId, long sizeBytes, DateTime at, CancellationToken cancellationToken = default);
    Task FailAsync(Guid copyId, string problem, DateTime at, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid copyId, CancellationToken cancellationToken = default);
}
