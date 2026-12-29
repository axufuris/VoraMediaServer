using Vora.Application.Streaming;

namespace Vora.Application.Tests.Streaming;

public class PlaybackAnnouncementGateTests
{
    private sealed class SteppedClock : TimeProvider
    {
        private long _ticks = TimeSpan.TicksPerHour;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;

        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    private readonly SteppedClock _clock = new();
    private readonly PlaybackAnnouncementGate _gate;
    private int _sweeps;

    public PlaybackAnnouncementGateTests()
    {
        _gate = new PlaybackAnnouncementGate(_clock);
    }

    private Task<int> SweepAsync() => Task.FromResult(Interlocked.Increment(ref _sweeps));

    private Task ReadAsync() => _gate.ForEveryDeviceUnlessRanWithinAsync(StreamManager.ReadsSweepAtMostEvery, SweepAsync);

    [Fact]
    public async Task A_read_sweeps_again_only_once_the_last_sweep_is_older_than_the_window()
    {
        await ReadAsync();
        _clock.Advance(StreamManager.ReadsSweepAtMostEvery - TimeSpan.FromMilliseconds(1));
        await ReadAsync();
        _sweeps.Should().Be(1);

        _clock.Advance(TimeSpan.FromMilliseconds(1));
        await ReadAsync();
        _sweeps.Should().Be(2);
    }

    [Fact]
    public async Task A_sweep_that_always_runs_counts_so_a_read_right_after_it_skips_its_own()
    {
        await _gate.SweepEveryDeviceAsync(SweepAsync);
        await ReadAsync();
        _sweeps.Should().Be(1);

        _clock.Advance(StreamManager.ReadsSweepAtMostEvery);
        await _gate.SweepEveryDeviceAsync(SweepAsync);
        _sweeps.Should().Be(2);
    }

    [Fact]
    public async Task Work_that_takes_every_stripe_without_sweeping_leaves_the_next_read_to_sweep()
    {
        var cleared = await _gate.ForEveryDeviceAsync(() => Task.FromResult(1000));
        await ReadAsync();

        cleared.Should().Be(1000);
        _sweeps.Should().Be(1);
    }

    [Fact]
    public async Task Reads_that_come_while_a_sweep_waits_for_the_stripes_skip_it_instead_of_queueing_behind_it()
    {
        var device = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var playing = _gate.ForDeviceAsync(Guid.NewGuid(), () => device.Task);

        var first = ReadAsync();
        var second = ReadAsync();

        first.IsCompleted.Should().BeFalse();
        second.IsCompleted.Should().BeTrue();
        device.SetResult(true);
        await Task.WhenAll(playing, first);
        _sweeps.Should().Be(1);
    }
}
