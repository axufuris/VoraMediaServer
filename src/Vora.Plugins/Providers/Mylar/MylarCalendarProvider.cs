using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.Mylar;

public sealed class MylarCalendarProvider(IHttpClientFactory clients, IServiceScopeFactory scopeFactory, ILogger<MylarCalendarProvider> logger, ILogger<MylarRequestProvider> requestLogger)
    : ReadingCalendarProviderBase(new MylarRequestProvider(clients, requestLogger), scopeFactory, logger)
{
    public override string Id => "mylar_calendar";
    public override string Description => "Release dates of the comic issues Mylar3 is looking for.";
}
