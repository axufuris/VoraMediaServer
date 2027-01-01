using System.Collections.Concurrent;
using Vora.Plugins.Dtos;

namespace Vora.Plugins.Providers.Kapowarr;

internal sealed class KapowarrReleases(TimeProvider time)
{
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(1);
    public static readonly TimeSpan FreshWhenIncomplete = TimeSpan.FromMinutes(5);

    public DateOnly Today => DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

    private readonly ConcurrentDictionary<string, Shelf> _shelves = new(StringComparer.OrdinalIgnoreCase);

    public async Task<RequestAnswer<IReadOnlyList<UpcomingRelease>>> GetAsync(RequestServerConnection server, Func<Task<(RequestAnswer<IReadOnlyList<UpcomingRelease>> Answer, bool IsComplete)>> read, CancellationToken cancellationToken)
    {
        var shelf = _shelves.GetOrAdd(server.BaseUrl, _ => new Shelf());
        await shelf.Gate.WaitAsync(cancellationToken);
        try
        {
            if (shelf.Releases is { } kept && shelf.ApiKey == server.ApiKey && time.GetUtcNow() < shelf.Until) return RequestAnswer<IReadOnlyList<UpcomingRelease>>.Of(kept);
            var (answer, isComplete) = await read();
            if (answer.Value == null) return answer;
            shelf.Releases = answer.Value;
            shelf.ApiKey = server.ApiKey;
            shelf.Until = time.GetUtcNow() + (isComplete ? Fresh : FreshWhenIncomplete);
            return answer;
        }
        finally
        {
            shelf.Gate.Release();
        }
    }

    private sealed class Shelf
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public IReadOnlyList<UpcomingRelease>? Releases { get; set; }
        public string? ApiKey { get; set; }
        public DateTimeOffset Until { get; set; }
    }
}
