using Microsoft.Extensions.Caching.Memory;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Catalog;

internal sealed class CatalogShelf(string pluginId, string serviceName, IMemoryCache cache)
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromHours(24);
    private const long BytesPerItem = 1024;

    private readonly SemaphoreSlim _loading = new(1, 1);

    public async Task<T?> GetAsync<T>(string key, Func<Task<CatalogAnswer<T>>> load, CancellationToken cancellationToken) where T : class
    {
        var name = $"{pluginId}:{key}";
        if (cache.TryGetValue(name, out T? kept)) return kept;

        await _loading.WaitAsync(cancellationToken);
        try
        {
            if (cache.TryGetValue(name, out kept)) return kept;

            var answer = await load();
            if (answer.Status == CatalogStatus.Unavailable) throw new HttpRequestException(Explain(answer.Problem));

            cache.Set(name, answer.Value, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = KeptFor,
                Size = BytesPerItem * (answer.Value is IReadOnlyCollection<DiscoveryItemDto> items ? Math.Max(1, items.Count) : 4)
            });
            return answer.Value;
        }
        finally
        {
            _loading.Release();
        }
    }

    private string Explain(CatalogProblem problem) => problem switch
    {
        CatalogProblem.SwitchedOff => $"{serviceName} is switched off on this server.",
        CatalogProblem.RateLimited or CatalogProblem.DailyLimit => $"{serviceName} is busy right now. Try again in a few minutes.",
        _ => $"{serviceName} can't be reached right now. Try again in a few minutes."
    };
}
