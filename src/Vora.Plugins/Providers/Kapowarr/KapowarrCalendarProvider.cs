using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Kapowarr;

[NotOffered]
public sealed class KapowarrCalendarProvider(IHttpClientFactory clients, IServiceScopeFactory scopeFactory, ILogger<KapowarrCalendarProvider> logger, ILogger<KapowarrRequestProvider> requestLogger)
    : ReadingCalendarProviderBase(new KapowarrRequestProvider(clients, requestLogger), scopeFactory, logger)
{
    public override string Id => "kapowarr_calendar";
    public override string Description => "Issue dates of the comic series Kapowarr keeps up with.";
}
