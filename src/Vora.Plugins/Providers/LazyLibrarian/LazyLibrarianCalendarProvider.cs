using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.RequestServers;

namespace Vora.Plugins.Providers.LazyLibrarian;

public sealed class LazyLibrarianCalendarProvider(IHttpClientFactory clients, IServiceScopeFactory scopeFactory, ILogger<LazyLibrarianCalendarProvider> logger, ILogger<LazyLibrarianRequestProvider> requestLogger)
    : ReadingCalendarProviderBase(new LazyLibrarianRequestProvider(clients, requestLogger), scopeFactory, logger)
{
    public override string Id => "lazylibrarian_calendar";
    public override string Description => "Release dates of the books LazyLibrarian is looking for.";
}
