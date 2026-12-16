using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Maintenance;

public interface IAppStorageUsage
{
    Task<AppStorageUsageVM> GetAsync(bool refresh = false, CancellationToken cancellationToken = default);
    AppStorageUsageVM? LatestAndRefreshIfStale();
}

public sealed class AppStorageUsage : IAppStorageUsage
{
    public static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);

    private readonly IServiceScopeFactory _scopes;
    private readonly TimeProvider _time;
    private readonly ILogger<AppStorageUsage> _logger;
    private readonly object _gate = new();
    private AppStorageUsageVM? _latest;
    private Task<AppStorageUsageVM>? _measuring;

    public AppStorageUsage(IServiceScopeFactory scopes, TimeProvider time, ILogger<AppStorageUsage> logger)
    {
        _scopes = scopes;
        _time = time;
        _logger = logger;
    }

    public async Task<AppStorageUsageVM> GetAsync(bool refresh = false, CancellationToken cancellationToken = default)
    {
        Task<AppStorageUsageVM> measuring;
        lock (_gate)
        {
            if (!refresh && _latest is { } latest && IsFresh(latest)) return latest;
            measuring = _measuring ??= StartMeasuring();
        }
        return await measuring.WaitAsync(cancellationToken);
    }

    public AppStorageUsageVM? LatestAndRefreshIfStale()
    {
        lock (_gate)
        {
            if ((_latest is null || !IsFresh(_latest)) && _measuring is null)
            {
                _measuring = StartMeasuring();
                _ = _measuring.ContinueWith(t => t.Exception, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }
            return _latest;
        }
    }

    private bool IsFresh(AppStorageUsageVM usage) => _time.GetUtcNow().UtcDateTime - usage.MeasuredAt < FreshFor;

    private Task<AppStorageUsageVM> StartMeasuring() => Task.Run(MeasureAsync);

    private async Task<AppStorageUsageVM> MeasureAsync()
    {
        try
        {
            await using var scope = _scopes.CreateAsyncScope();
            var usage = await scope.ServiceProvider.GetRequiredService<IAppStorageMeasurer>().MeasureAsync(CancellationToken.None);
            usage.MeasuredAt = _time.GetUtcNow().UtcDateTime;
            lock (_gate)
            {
                _latest = usage;
                _measuring = null;
            }
            return usage;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not measure the storage Vora uses.");
            lock (_gate)
            {
                _measuring = null;
            }
            throw;
        }
    }
}
