using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Maintenance;

namespace Vora.Application.Tests.Maintenance;

public sealed class AppStorageUsageTests
{
    private readonly ManualClock _clock = new();
    private readonly CountingMeasurer _measurer = new();
    private readonly AppStorageUsage _usage;

    public AppStorageUsageTests()
    {
        var services = new ServiceCollection().AddScoped<IAppStorageMeasurer>(_ => _measurer).BuildServiceProvider();
        _usage = new AppStorageUsage(services.GetRequiredService<IServiceScopeFactory>(), _clock, NullLogger<AppStorageUsage>.Instance);
    }

    [Fact]
    public async Task A_measurement_is_kept_for_ten_minutes_and_measured_again_after()
    {
        var first = await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);
        _clock.Advance(TimeSpan.FromMinutes(9));
        var cached = await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);

        cached.Should().BeSameAs(first);
        first.MeasuredAt.Should().Be(ManualClock.Start.UtcDateTime);
        _measurer.Calls.Should().Be(1);

        _clock.Advance(TimeSpan.FromMinutes(2));
        var later = await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);

        later.Should().NotBeSameAs(first);
        later.MeasuredAt.Should().Be(ManualClock.Start.UtcDateTime.AddMinutes(11));
        _measurer.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Refresh_measures_again_at_once()
    {
        await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);
        await _usage.GetAsync(refresh: true, TestContext.Current.CancellationToken);

        _measurer.Calls.Should().Be(2);
    }

    [Fact]
    public async Task Callers_at_the_same_time_share_one_measurement()
    {
        _measurer.Hold = new TaskCompletionSource();

        var callers = Enumerable.Range(0, 5)
            .Select(i => _usage.GetAsync(refresh: i % 2 == 0, TestContext.Current.CancellationToken))
            .ToList();
        _usage.LatestAndRefreshIfStale().Should().BeNull();
        _measurer.Hold.SetResult();
        var results = await Task.WhenAll(callers);

        _measurer.Calls.Should().Be(1);
        results.Should().AllSatisfy(r => r.Should().BeSameAs(results[0]));
    }

    [Fact]
    public async Task The_dashboard_never_waits_and_gets_the_last_measurement_while_a_new_one_runs()
    {
        _usage.LatestAndRefreshIfStale().Should().BeNull();
        var first = await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);
        _measurer.Calls.Should().Be(1);

        _usage.LatestAndRefreshIfStale().Should().BeSameAs(first);
        _measurer.Calls.Should().Be(1);

        _clock.Advance(TimeSpan.FromMinutes(11));
        _measurer.Hold = new TaskCompletionSource();
        _usage.LatestAndRefreshIfStale().Should().BeSameAs(first);
        _usage.LatestAndRefreshIfStale().Should().BeSameAs(first);
        _measurer.Hold.SetResult();
        var second = await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);

        _measurer.Calls.Should().Be(2);
        second.Should().NotBeSameAs(first);
        _usage.LatestAndRefreshIfStale().Should().BeSameAs(second);
    }

    [Fact]
    public async Task A_failed_measurement_is_reported_and_the_next_call_tries_again()
    {
        _measurer.Fail = true;
        var failing = () => _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);

        await failing.Should().ThrowAsync<IOException>();

        _measurer.Fail = false;
        var usage = await _usage.GetAsync(cancellationToken: TestContext.Current.CancellationToken);
        usage.ApplicationBytes.Should().Be(2);
    }

    private sealed class CountingMeasurer : IAppStorageMeasurer
    {
        private int _calls;

        public int Calls => _calls;
        public TaskCompletionSource? Hold { get; set; }
        public bool Fail { get; set; }

        public async Task<AppStorageUsageVM> MeasureAsync(CancellationToken cancellationToken = default)
        {
            var call = Interlocked.Increment(ref _calls);
            if (Hold is { } hold) await hold.Task;
            if (Fail) throw new IOException("disk gone");
            return new AppStorageUsageVM { ApplicationBytes = call };
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        public static readonly DateTimeOffset Start = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);
        private DateTimeOffset _now = Start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
