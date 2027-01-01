using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Plugins.Providers.RequestServers;

public abstract class ReadingCalendarProviderBase : ICalendarProvider
{
    private readonly IReadingRequestProvider _requests;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger _logger;

    protected ReadingCalendarProviderBase(IReadingRequestProvider requests, IServiceScopeFactory scopeFactory, ILogger logger)
    {
        _requests = requests;
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public abstract string Id { get; }
    public abstract string Description { get; }
    public string Name => $"{_requests.Name} Calendar";
    public string ProviderName => _requests.Name;
    public string Version => "1.0.0";
    public string Type => "Calendar";
    public bool IsSystemPlugin => true;
    public string DeveloperName => "Andy Xufuris";
    public string ExternalConfigurationHint => "Reads from the servers with \"Use for Release Calendar\" ticked under Requests → Request Servers.";
    public IEnumerable<LibraryKind> SupportedLibraryKinds => _requests.SupportedLibraryKinds;

    public IEnumerable<PluginSettingDefinitionDto> GetSettingDefinitions() => [];

    public async Task<IEnumerable<CalendarEventDto>> GetEventsAsync(DateTime startDate, DateTime endDate, CancellationToken cancellationToken = default)
    {
        using var scope = _scopeFactory.CreateScope();
        var servers = await scope.ServiceProvider.GetRequiredService<IRequestServerLookup>().GetCalendarServersAsync(_requests.Id, cancellationToken);
        var events = new List<CalendarEventDto>();
        foreach (var server in servers.Where(server => !string.IsNullOrWhiteSpace(server.BaseUrl) && !string.IsNullOrWhiteSpace(server.ApiKey)))
        {
            var answer = await _requests.GetUpcomingAsync(new RequestServerConnection(server.BaseUrl.TrimEnd('/'), server.ApiKey), DateOnly.FromDateTime(startDate), DateOnly.FromDateTime(endDate), cancellationToken);
            if (answer.Value == null)
            {
                _logger.LogWarning("The release calendar couldn't read {Server}: {Reason}", server.Name, answer.Message);
                continue;
            }
            events.AddRange(answer.Value.Select(Event));
        }
        return events.GroupBy(item => item.Id, StringComparer.Ordinal).Select(same => same.FirstOrDefault(item => item.IsInLibrary) ?? same.First()).ToList();
    }

    private CalendarEventDto Event(UpcomingRelease release) => new()
    {
        Id = $"{Id}_{release.Id}",
        ExternalId = release.TitleId,
        ExternalProviderId = _requests.Id,
        Title = release.Title,
        SubTitle = release.SubTitle,
        MediaType = release.Format?.ToString() ?? _requests.SupportedMediaTypes[0],
        ReleaseDate = release.Date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
        ReleaseType = release.Format switch
        {
            BookFormat.EBook => "E-book",
            BookFormat.Audiobook => "Audiobook",
            _ => "Issue",
        },
        PosterUrl = release.CoverUrl,
        SeriesNames = release.SeriesNames,
        IsInLibrary = release.IsOnServer,
    };
}
