using Vora.Plugins.Dtos;

namespace Vora.Plugins.Interfaces;

public interface IReadingRequestProvider : IRequestProvider
{
    Task<PluginConnectionTestResult> TestConnectionAsync(RequestServerConnection server, CancellationToken cancellationToken = default);
    Task<RequestAnswer<RequestServerChoices>> GetChoicesAsync(RequestServerConnection server, CancellationToken cancellationToken = default);
    Task<RequestAnswer<IReadOnlyList<RequestTitle>>> FindTitlesAsync(RequestServerConnection server, string search, CancellationToken cancellationToken = default);
    Task<RequestAnswer<IReadOnlyList<RequestIssue>>> GetIssuesAsync(RequestServerConnection server, string id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<RequestPartResult>> RequestAsync(RequestServerConnection server, ReadingRequest request, string settingsJson, CancellationToken cancellationToken = default);
    Task<RequestAnswer<IReadOnlyList<RequestPartState>>> GetStateAsync(RequestServerConnection server, ReadingRequest request, CancellationToken cancellationToken = default);
    Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetUpcomingAsync(RequestServerConnection server, DateOnly from, DateOnly to, CancellationToken cancellationToken = default);
    Task<RequestAnswer<IReadOnlyList<ServerBookFile>>> GetBookFilesAsync(RequestServerConnection server, CancellationToken cancellationToken = default)
        => Task.FromResult(RequestAnswer<IReadOnlyList<ServerBookFile>>.Of([]));
}
