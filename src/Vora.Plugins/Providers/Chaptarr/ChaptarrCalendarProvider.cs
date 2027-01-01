using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Chaptarr;

[NotOffered]
public sealed class ChaptarrCalendarProvider(IHttpClientFactory clients, IServiceScopeFactory scopeFactory, ILogger<ChaptarrCalendarProvider> logger, ILogger<ChaptarrRequestProvider> requestLogger)
    : ReadingCalendarProviderBase(new ChaptarrRequestProvider(clients, requestLogger), scopeFactory, logger)
{
    public override string Id => "chaptarr_calendar";
    public override string Description => "Upcoming e-books and audiobooks Chaptarr is waiting for.";
}
