using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IMarkerProvider : IVoraPlugin
{
    bool IsPaused => false;

    Task<MarkerLookupResult> FindMarkersAsync(MarkerLookupQuery query, CancellationToken cancellationToken = default);
}
