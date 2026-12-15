using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IMarkerSharing
{
    Task<bool> IsSharingAsync(CancellationToken cancellationToken = default);

    Task<MarkerShareStatus> ShareMarkerAsync(MarkerShareRequest request, CancellationToken cancellationToken = default);
}
