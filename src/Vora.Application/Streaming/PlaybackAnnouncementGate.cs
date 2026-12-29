namespace Vora.Application.Streaming;

public interface IPlaybackAnnouncementGate
{
    Task<T> ForDeviceAsync<T>(Guid clientDeviceId, Func<Task<T>> writeAndAnnounce);

    Task<T> ForDeviceAndTitleAsync<T>(Guid clientDeviceId, Guid? profileId, Guid mediaItemId, Func<Task<T>> writeAndAnnounce);

    Task<T> ForEveryDeviceAsync<T>(Func<Task<T>> writeAndAnnounce);

    Task<T> SweepEveryDeviceAsync<T>(Func<Task<T>> sweep);

    Task ForEveryDeviceUnlessRanWithinAsync<T>(TimeSpan within, Func<Task<T>> writeAndAnnounce);
}

public sealed class PlaybackAnnouncementGate(TimeProvider clock) : IPlaybackAnnouncementGate, IDisposable
{
    public const int Stripes = 64;

    private readonly SemaphoreSlim[] _stripes = Enumerable.Range(0, Stripes).Select(_ => new SemaphoreSlim(1, 1)).ToArray();
    private readonly Lock _lastRunGate = new();
    private long? _lastRun;

    public static int StripeOf(Guid clientDeviceId) => Stripe(clientDeviceId.GetHashCode());

    public static int StripeOf(Guid? profileId, Guid mediaItemId) => Stripe(HashCode.Combine(profileId, mediaItemId));

    public Task<T> ForDeviceAsync<T>(Guid clientDeviceId, Func<Task<T>> writeAndAnnounce) =>
        RunAsync([StripeOf(clientDeviceId)], writeAndAnnounce);

    public Task<T> ForDeviceAndTitleAsync<T>(Guid clientDeviceId, Guid? profileId, Guid mediaItemId, Func<Task<T>> writeAndAnnounce) =>
        RunAsync([StripeOf(clientDeviceId), StripeOf(profileId, mediaItemId)], writeAndAnnounce);

    public Task<T> ForEveryDeviceAsync<T>(Func<Task<T>> writeAndAnnounce) =>
        RunAsync(Enumerable.Range(0, Stripes), writeAndAnnounce);

    public Task<T> SweepEveryDeviceAsync<T>(Func<Task<T>> sweep)
    {
        lock (_lastRunGate) _lastRun = clock.GetTimestamp();
        return RunAsync(Enumerable.Range(0, Stripes), sweep);
    }

    public Task ForEveryDeviceUnlessRanWithinAsync<T>(TimeSpan within, Func<Task<T>> writeAndAnnounce)
    {
        var now = clock.GetTimestamp();
        lock (_lastRunGate)
        {
            if (_lastRun is { } last && clock.GetElapsedTime(last, now) < within) return Task.CompletedTask;
            _lastRun = now;
        }
        return RunAsync(Enumerable.Range(0, Stripes), writeAndAnnounce);
    }

    private async Task<T> RunAsync<T>(IEnumerable<int> stripes, Func<Task<T>> writeAndAnnounce)
    {
        var taken = new Stack<SemaphoreSlim>();
        try
        {
            foreach (var stripe in stripes.Distinct().Order())
            {
                await _stripes[stripe].WaitAsync();
                taken.Push(_stripes[stripe]);
            }
            return await writeAndAnnounce();
        }
        finally
        {
            while (taken.TryPop(out var stripe)) stripe.Release();
        }
    }

    private static int Stripe(int hash) => (int)((uint)hash % Stripes);

    public void Dispose()
    {
        foreach (var stripe in _stripes) stripe.Dispose();
    }
}
