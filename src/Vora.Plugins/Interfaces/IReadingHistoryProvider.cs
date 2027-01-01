using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IReadingHistoryProvider : IVoraPlugin
{
    string WhereToFindTheKey { get; }
    Task<bool> IsConfiguredAsync();
    Task<RequestAnswer<ReadingHistory>> ReadHistoryAsync(string key, CancellationToken cancellationToken = default);
}
