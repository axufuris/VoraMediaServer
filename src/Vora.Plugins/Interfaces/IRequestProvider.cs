using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public class ProviderOptionDto
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string[]? MediaTypes { get; set; }
}

public interface IRequestProvider : IVoraPlugin
{
    string[] SupportedMediaTypes { get; }

    // The port the app listens on unless its owner changed it, filled in when an admin picks it. 0 for none.
    int DefaultPort => 0;

    Task<IEnumerable<ProviderOptionDto>> GetQualityProfilesAsync(string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default);
    Task<IEnumerable<ProviderOptionDto>> GetRootFoldersAsync(string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default);

    Task<bool> SubmitRequestAsync(
        string tmdbId,
        string title,
        string host,
        int port,
        bool useSsl,
        string urlBase,
        string apiKey,
        string providerSettingsJson,
        CancellationToken cancellationToken = default);

    Task<bool> HasTitleAsync(
        string tmdbId,
        string host,
        int port,
        bool useSsl,
        string urlBase,
        string apiKey,
        CancellationToken cancellationToken = default) => Task.FromResult(false);

    Task<IReadOnlyList<SeasonHoldingDto>?> GetSeasonHoldingsAsync(
        string tmdbId,
        string host,
        int port,
        bool useSsl,
        string urlBase,
        string apiKey,
        CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<SeasonHoldingDto>?>(null);
}
