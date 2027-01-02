using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.RequestServers;

public abstract class ReadingRequestProviderBase(ILogger logger) : IReadingRequestProvider
{
    public const string HttpClientName = RequestServerHttp.ClientName;

    public abstract string Id { get; }
    public abstract string Name { get; }
    public abstract string Description { get; }
    public abstract string DocumentationUrl { get; }
    public abstract IEnumerable<LibraryKind> SupportedLibraryKinds { get; }
    public abstract string[] SupportedMediaTypes { get; }
    public abstract int DefaultPort { get; }
    public string Version => "1.0.0";
    public bool IsSystemPlugin => true;
    public string Type => "Request";
    public string DeveloperName => "Andy Xufuris";
    public string ExternalConfigurationHint => $"Add your {Name} connection under Requests → Request Servers. This plugin only enables the integration.";

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

    public abstract Task<PluginConnectionTestResult> TestConnectionAsync(RequestServerConnection server, CancellationToken cancellationToken = default);
    public abstract Task<RequestAnswer<RequestServerChoices>> GetChoicesAsync(RequestServerConnection server, CancellationToken cancellationToken = default);
    public abstract Task<RequestAnswer<IReadOnlyList<RequestTitle>>> FindTitlesAsync(RequestServerConnection server, string search, CancellationToken cancellationToken = default);
    public virtual Task<RequestAnswer<IReadOnlyList<RequestIssue>>> GetIssuesAsync(RequestServerConnection server, string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(RequestAnswer<IReadOnlyList<RequestIssue>>.Failed(RequestProblem.NotFound, $"{Name} has no issues."));

    public abstract Task<IReadOnlyList<RequestPartResult>> RequestAsync(RequestServerConnection server, ReadingRequest request, string settingsJson, CancellationToken cancellationToken = default);
    public abstract Task<RequestAnswer<IReadOnlyList<RequestPartState>>> GetStateAsync(RequestServerConnection server, ReadingRequest request, CancellationToken cancellationToken = default);
    public abstract Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetUpcomingAsync(RequestServerConnection server, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    public virtual Task<RequestAnswer<IReadOnlyList<ServerBookFile>>> GetBookFilesAsync(RequestServerConnection server, CancellationToken cancellationToken = default) =>
        Task.FromResult(RequestAnswer<IReadOnlyList<ServerBookFile>>.Of([]));

    public async Task<IEnumerable<ProviderOptionDto>> GetQualityProfilesAsync(string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default) =>
        Options(Required(await GetChoicesAsync(RequestServerConnection.To(host, port, useSsl, urlBase, apiKey), cancellationToken)).QualityProfiles);

    public async Task<IEnumerable<ProviderOptionDto>> GetRootFoldersAsync(string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default) =>
        Options(Required(await GetChoicesAsync(RequestServerConnection.To(host, port, useSsl, urlBase, apiKey), cancellationToken)).RootFolders);

    public async Task<bool> SubmitRequestAsync(string tmdbId, string title, string host, int port, bool useSsl, string urlBase, string apiKey, string providerSettingsJson, CancellationToken cancellationToken = default)
    {
        var parts = await RequestAsync(RequestServerConnection.To(host, port, useSsl, urlBase, apiKey), new ReadingRequest { Id = tmdbId }, providerSettingsJson, cancellationToken);
        foreach (var part in parts.Where(part => !part.IsAccepted))
            logger.LogWarning("{Server} didn't take the request for \"{Title}\": {Reason}", Name, title, part.Message);
        return parts.Any(part => part.IsAccepted);
    }

    public async Task<bool> HasTitleAsync(string tmdbId, string host, int port, bool useSsl, string urlBase, string apiKey, CancellationToken cancellationToken = default)
    {
        var parts = Required(await GetStateAsync(RequestServerConnection.To(host, port, useSsl, urlBase, apiKey), new ReadingRequest { Id = tmdbId }, cancellationToken));
        return parts.Any(part => part.Stage != RequestStage.NotRequested);
    }

    private static T Required<T>(RequestAnswer<T> answer) where T : class => answer.Value ?? throw new InvalidOperationException(answer.Message);

    private static IEnumerable<ProviderOptionDto> Options(IEnumerable<RequestServerChoice> choices) =>
        choices.Select(choice => new ProviderOptionDto { Id = choice.Id, Name = choice.Name, MediaTypes = choice.Formats.Count == 0 ? null : choice.Formats.Select(format => format.ToString()).ToArray() });
}
