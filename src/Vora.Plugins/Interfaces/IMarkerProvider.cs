using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IMarkerProvider : IVoraPlugin
{
    bool IsPaused => false;

    Task<MarkerLookupResult> FindMarkersAsync(MarkerLookupQuery query, CancellationToken cancellationToken = default);

    Task<MarkerSharing> GetSharingAsync(CancellationToken cancellationToken = default);

    Task<MarkerShareStatus> ShareMarkerAsync(MarkerShareRequest request, CancellationToken cancellationToken = default);
}
