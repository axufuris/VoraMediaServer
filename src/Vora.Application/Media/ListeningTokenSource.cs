using Vora.Application.Users;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.ListenBrainz;

namespace Vora.Application.Media;

public class ListeningTokenSource(IUserRepository users) : IListeningTokenSource
{
    public Task<string?> GetLinkedTokenAsync(string providerId, CancellationToken cancellationToken)
    {
        if (providerId != ListenBrainzListeningDataProvider.PluginId) return Task.FromResult<string?>(null);
        return users.GetAnyListenBrainzTokenAsync(cancellationToken);
    }
}
