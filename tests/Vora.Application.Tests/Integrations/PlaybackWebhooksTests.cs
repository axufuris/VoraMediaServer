using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;
using Vora.Application.Streaming;

namespace Vora.Application.Tests.Integrations;

public class PlaybackWebhooksTests
{
    private sealed class ManualTimers : TimeProvider
    {
        private readonly List<ManualTimer> _timers = [];

        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 20, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new ManualTimer(callback, state, dueTime);
            _timers.Add(timer);
            return timer;
        }

        public void Advance(TimeSpan by)
        {
            Now += by;
            foreach (var timer in _timers.ToList()) timer.FireIfDue(by);
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state, TimeSpan dueTime) : ITimer
    {
        private TimeSpan? _left = dueTime == Timeout.InfiniteTimeSpan ? null : dueTime;

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            _left = dueTime == Timeout.InfiniteTimeSpan ? null : dueTime;
            return true;
        }

        public void FireIfDue(TimeSpan passed)
        {
            if (_left is not { } left) return;
            if (left > passed)
            {
                _left = left - passed;
                return;
            }
            _left = null;
            callback(state);
        }

        public void Dispose() => _left = null;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private readonly ManualTimers _clock = new();
    private readonly IStreamRepository _streams = Substitute.For<IStreamRepository>();
    private readonly IOutgoingWebhookPublisher _publisher = Substitute.For<IOutgoingWebhookPublisher>();
    private readonly Guid _sessionId = Guid.NewGuid();
    private readonly Guid _mediaId = Guid.NewGuid();
    private readonly Guid _deviceId = Guid.NewGuid();
    private readonly PlaybackAnnouncementGate _announcements = new(TimeProvider.System);
    private readonly PlaybackPauseHold _hold;
    private readonly PlaybackWebhooks _webhooks;

    public PlaybackWebhooksTests()
    {
        _hold = new PlaybackPauseHold(_clock);
        var scopes = new ServiceCollection().AddSingleton(_streams).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        _webhooks = new PlaybackWebhooks(_streams, _publisher, _hold, _announcements, _clock, scopes, NullLogger<PlaybackWebhooks>.Instance);
        _publisher.Wants(Arg.Any<string>()).Returns(true);
        _streams.IsStillPausedAsync(Arg.Any<Guid>()).Returns(true);
        _streams.IsStillOpenAsync(Arg.Any<Guid>()).Returns(true);
        _streams.GetPlaybackFactsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>()
                .Select(id => new PlaybackFacts(_mediaId, _deviceId, new PlaybackEventData(id, "video", null, "Andy", "Andy", "Vora Web", "Edge", null, "DirectPlay", 600, 3600)))
                .ToList());
    }

    private void ReceivedEvent(string eventName, int times) =>
        _publisher.Received(times).Publish(eventName, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());

    private async Task AnnouncedPauseAsync(Guid? sessionId = null)
    {
        await _webhooks.PauseChangedAsync(sessionId ?? _sessionId, true);
        _clock.Advance(PlaybackPauseHold.HoldFor);
    }

    [Fact]
    public async Task A_pause_is_announced_once_it_has_lasted_the_hold_with_the_time_it_began()
    {
        var pausedAt = _clock.Now.UtcDateTime;

        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(PlaybackPauseHold.HoldFor - TimeSpan.FromMilliseconds(1));
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        _clock.Advance(TimeSpan.FromMilliseconds(1));

        _publisher.Received(1).Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Is<PlaybackEventData>(d => d.SessionId == _sessionId), _mediaId, pausedAt);
    }

    [Fact]
    public async Task A_pause_right_before_a_stop_is_never_announced()
    {
        await _webhooks.PauseChangedAsync(_sessionId, true);
        await _webhooks.StoppedAsync([_sessionId]);
        _clock.Advance(TimeSpan.FromMinutes(1));

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackStopped, 1);
    }

    [Fact]
    public async Task A_pause_shorter_than_the_hold_is_dropped_with_the_resume_that_ended_it()
    {
        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _webhooks.PauseChangedAsync(_sessionId, false);
        _clock.Advance(TimeSpan.FromMinutes(1));

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_resume_after_an_announced_pause_is_announced()
    {
        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(PlaybackPauseHold.HoldFor);
        await _webhooks.PauseChangedAsync(_sessionId, false);
        await _webhooks.StoppedAsync([_sessionId]);

        Received.InOrder(() =>
        {
            _publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
            _publisher.Publish(OutgoingWebhookEvents.PlaybackResumed, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
            _publisher.Publish(OutgoingWebhookEvents.PlaybackStopped, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
        });
    }

    [Fact]
    public async Task A_pause_on_a_session_replaced_by_the_next_one_is_dropped_and_others_are_kept()
    {
        var other = Guid.NewGuid();
        await _webhooks.PauseChangedAsync(_sessionId, true);
        await _webhooks.PauseChangedAsync(other, true);
        await _webhooks.StoppedAsync([_sessionId]);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        _publisher.Received(1).Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Is<PlaybackEventData>(d => d.SessionId == other), _mediaId, Arg.Any<DateTime?>());
        _publisher.DidNotReceive().Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Is<PlaybackEventData>(d => d.SessionId == _sessionId), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
    }

    [Fact]
    public async Task Nothing_is_held_while_no_webhook_wants_pauses_or_resumes()
    {
        _publisher.Wants(OutgoingWebhookEvents.PlaybackPaused).Returns(false);
        _publisher.Wants(OutgoingWebhookEvents.PlaybackResumed).Returns(false);

        await _webhooks.PauseChangedAsync(_sessionId, true);

        _hold.Release(_sessionId).Should().BeFalse();
        await _streams.DidNotReceive().GetPlaybackFactsAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }

    [Fact]
    public async Task A_webhook_that_wants_resumes_but_not_pauses_hears_no_resume_for_a_pause_that_was_dropped()
    {
        _publisher.Wants(OutgoingWebhookEvents.PlaybackPaused).Returns(false);

        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await _webhooks.PauseChangedAsync(_sessionId, false);

        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(PlaybackPauseHold.HoldFor);
        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 1);
    }

    [Fact]
    public async Task A_resume_while_the_pause_is_still_being_prepared_drops_both()
    {
        var facts = new TaskCompletionSource<List<PlaybackFacts>>();
        _streams.GetPlaybackFactsAsync(Arg.Any<IReadOnlyCollection<Guid>>()).Returns(facts.Task);

        var pausing = _webhooks.PauseChangedAsync(_sessionId, true);
        await _webhooks.PauseChangedAsync(_sessionId, false);
        _streams.IsStillPausedAsync(_sessionId).Returns(false);
        facts.SetResult([new PlaybackFacts(_mediaId, _deviceId, new PlaybackEventData(_sessionId, "video", null, "Andy", "Andy", "Vora Web", "Edge", null, "DirectPlay", 600, 3600))]);
        await pausing;
        _clock.Advance(TimeSpan.FromMinutes(1));

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_stop_while_the_pause_is_still_being_prepared_drops_the_pause()
    {
        var facts = new TaskCompletionSource<List<PlaybackFacts>>();
        _streams.GetPlaybackFactsAsync(Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1)).Returns(facts.Task, Task.FromResult(new List<PlaybackFacts>()));

        var pausing = _webhooks.PauseChangedAsync(_sessionId, true);
        await _webhooks.StoppedAsync([_sessionId]);
        _streams.IsStillPausedAsync(_sessionId).Returns(false);
        facts.SetResult([new PlaybackFacts(_mediaId, _deviceId, new PlaybackEventData(_sessionId, "video", null, "Andy", "Andy", "Vora Web", "Edge", null, "DirectPlay", 600, 3600))]);
        await pausing;
        _clock.Advance(TimeSpan.FromMinutes(1));

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
    }

    [Fact]
    public async Task A_pause_whose_stream_has_ended_or_played_on_when_the_hold_ends_is_not_announced()
    {
        _streams.IsStillPausedAsync(_sessionId).Returns(false);

        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        await _streams.Received(1).IsStillPausedAsync(_sessionId);
    }

    [Fact]
    public async Task A_pause_held_before_its_ping_was_written_is_dropped_by_a_stop_that_comes_before_it_is_announced()
    {
        var held = _webhooks.HoldPause(_sessionId);
        await _webhooks.StoppedAsync([_sessionId]);
        _streams.IsStillPausedAsync(_sessionId).Returns(false);
        await _webhooks.PauseChangedAsync(_sessionId, true, held);
        _clock.Advance(TimeSpan.FromMinutes(1));

        held.Should().NotBeNull();
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackStopped, 1);
    }

    [Fact]
    public async Task A_pause_held_for_a_ping_that_changed_nothing_is_forgotten_so_the_next_resume_is_announced()
    {
        await AnnouncedPauseAsync();
        var held = _webhooks.HoldPause(_sessionId);
        _webhooks.DropPause(held ?? throw new InvalidOperationException("Nothing was held."));
        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 1);
        _hold.Release(_sessionId).Should().BeFalse();
    }

    [Fact]
    public async Task Nothing_is_held_ahead_of_a_ping_while_no_webhook_wants_pauses_or_resumes()
    {
        var held = _webhooks.HoldPause(_sessionId);
        _publisher.Wants(OutgoingWebhookEvents.PlaybackPaused).Returns(false);
        _publisher.Wants(OutgoingWebhookEvents.PlaybackResumed).Returns(false);
        var unwanted = _webhooks.HoldPause(Guid.NewGuid());
        await _webhooks.PauseChangedAsync(_sessionId, true, held);

        unwanted.Should().BeNull();
        _hold.Release(_sessionId).Should().BeFalse();
    }

    [Fact]
    public void A_later_hold_on_a_session_joins_the_earlier_one_and_keeps_its_timer()
    {
        var announced = new List<string>();
        var first = _hold.Reserve(_sessionId);
        _hold.Arm(first, () => announced.Add("first"));
        var second = _hold.Reserve(_sessionId);
        _hold.Arm(second, () => announced.Add("second"));
        _hold.Forget(second);

        _clock.Advance(PlaybackPauseHold.HoldFor);

        announced.Should().Equal("first");
        _hold.Release(_sessionId).Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_pausing_pings_at_once_announce_the_pause_whichever_of_them_wrote_it(bool firstWroteIt)
    {
        var first = _webhooks.HoldPause(_sessionId);
        var second = _webhooks.HoldPause(_sessionId);
        var (wrote, changedNothing) = firstWroteIt ? (first, second) : (second, first);

        await _webhooks.PauseChangedAsync(_sessionId, true, wrote);
        _webhooks.DropPause(changedNothing ?? throw new InvalidOperationException("Nothing was held."));
        _clock.Advance(PlaybackPauseHold.HoldFor);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 1);
    }

    [Fact]
    public async Task A_pause_written_after_a_resume_let_go_of_the_hold_it_joined_is_still_announced()
    {
        var first = _webhooks.HoldPause(_sessionId);
        var second = _webhooks.HoldPause(_sessionId);
        await _webhooks.PauseChangedAsync(_sessionId, true, first);
        await _webhooks.PauseChangedAsync(_sessionId, false);
        await _webhooks.PauseChangedAsync(_sessionId, true, second);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        second.Should().BeSameAs(first);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 1);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
        await _streams.Received(1).IsStillPausedAsync(_sessionId);
    }

    [Fact]
    public async Task A_pause_held_across_a_resume_sends_neither_if_the_stream_no_longer_is_paused()
    {
        var held = _webhooks.HoldPause(_sessionId);
        await _webhooks.PauseChangedAsync(_sessionId, false);
        await _webhooks.PauseChangedAsync(_sessionId, true, held);
        _clock.Advance(PlaybackPauseHold.HoldFor - TimeSpan.FromMilliseconds(1));
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        _streams.IsStillPausedAsync(_sessionId).Returns(false);
        _clock.Advance(TimeSpan.FromMilliseconds(1));

        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        await _streams.Received(1).IsStillPausedAsync(_sessionId);
        _hold.Release(_sessionId).Should().BeFalse();
    }

    [Fact]
    public async Task A_resume_that_lands_while_the_held_pause_waits_for_the_device_s_gate_sends_neither()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _webhooks.PauseChangedAsync(_sessionId, true);
        var sweeping = _announcements.ForEveryDeviceAsync(() => gate.Task);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        _streams.IsStillPausedAsync(_sessionId).Returns(false);
        var resuming = _webhooks.PauseChangedAsync(_sessionId, false);
        resuming.IsCompleted.Should().BeFalse();
        await _streams.DidNotReceive().IsStillPausedAsync(Arg.Any<Guid>());
        gate.SetResult(true);
        await Task.WhenAll(sweeping, resuming);
        await WaitForAsync(() => _streams.ReceivedCalls().Any(call => call.GetMethodInfo().Name == nameof(IStreamRepository.IsStillPausedAsync)));
        await _announcements.ForDeviceAsync(_deviceId, () => Task.FromResult(true));

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_resume_whose_pause_was_announced_while_it_waited_for_the_device_s_gate_is_sent_after_it()
    {
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausedAt = _clock.Now.UtcDateTime;
        await _webhooks.PauseChangedAsync(_sessionId, true);
        var stopping = _announcements.ForDeviceAsync(_deviceId, () => gate.Task);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        var resuming = _webhooks.PauseChangedAsync(_sessionId, false, at: pausedAt.AddSeconds(-1));
        gate.SetResult(false);
        await Task.WhenAll(stopping, resuming);
        await WaitForAsync(() => _publisher.ReceivedCalls().Count(call => call.GetMethodInfo().Name == nameof(IOutgoingWebhookPublisher.Publish)) == 2);

        Received.InOrder(() =>
        {
            _publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Any<object>(), _mediaId, pausedAt);
            _publisher.Publish(OutgoingWebhookEvents.PlaybackResumed, Arg.Any<object>(), _mediaId, pausedAt);
        });
    }

    [Fact]
    public async Task A_resume_with_no_announced_pause_before_it_is_not_sent()
    {
        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_stop_forgets_the_announced_pause_so_no_resume_follows_it()
    {
        await AnnouncedPauseAsync();
        await _webhooks.StoppedAsync([_sessionId]);
        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 1);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_resume_uses_up_its_pause_so_a_second_resume_is_not_sent()
    {
        await AnnouncedPauseAsync();
        await _webhooks.PauseChangedAsync(_sessionId, false);
        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 1);
    }

    [Fact]
    public async Task A_webhook_that_wants_pauses_but_not_resumes_still_uses_up_the_pause_on_a_resume()
    {
        _publisher.Wants(OutgoingWebhookEvents.PlaybackResumed).Returns(false);
        await AnnouncedPauseAsync();
        await _webhooks.PauseChangedAsync(_sessionId, false);

        _hold.TakeAnnounced(_sessionId).Should().BeNull();
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 1);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task An_announced_pause_kept_longer_than_a_day_is_forgotten_when_the_next_pause_is_announced()
    {
        var other = Guid.NewGuid();
        await AnnouncedPauseAsync();
        _clock.Advance(PlaybackPauseHold.AnnouncedPausesKeptFor);
        await AnnouncedPauseAsync(other);

        _hold.TakeAnnounced(_sessionId).Should().BeNull();
        _hold.TakeAnnounced(other).Should().NotBeNull();
    }

    [Fact]
    public async Task An_announced_pause_kept_longer_than_a_day_is_forgotten_with_no_pause_after_it()
    {
        await AnnouncedPauseAsync();
        _clock.Advance(PlaybackPauseHold.AnnouncedPausesKeptFor + TimeSpan.FromSeconds(1));

        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_pause_and_resume_written_before_their_session_came_back_are_sent_no_earlier_than_its_start()
    {
        var pausedAt = _clock.Now.UtcDateTime;
        var revivedAt = pausedAt.AddSeconds(1);

        await _webhooks.PauseChangedAsync(_sessionId, true, at: pausedAt);
        await _webhooks.StartedAsync(_sessionId, revivedAt);
        _clock.Advance(PlaybackPauseHold.HoldFor);
        await _webhooks.PauseChangedAsync(_sessionId, false, at: pausedAt.AddMilliseconds(500));

        Received.InOrder(() =>
        {
            _publisher.Publish(OutgoingWebhookEvents.PlaybackStarted, Arg.Any<object>(), _mediaId, revivedAt);
            _publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Any<object>(), _mediaId, revivedAt);
            _publisher.Publish(OutgoingWebhookEvents.PlaybackResumed, Arg.Any<object>(), _mediaId, revivedAt);
        });
    }

    [Fact]
    public async Task A_stop_forgets_when_its_session_came_back()
    {
        var revivedAt = _clock.Now.UtcDateTime.AddMinutes(1);
        await _webhooks.StartedAsync(_sessionId, revivedAt);
        await _webhooks.StoppedAsync([_sessionId]);

        _hold.NotBeforeRevival(_sessionId, _clock.Now.UtcDateTime).Should().Be(_clock.Now.UtcDateTime);
    }

    [Fact]
    public async Task When_a_session_came_back_is_forgotten_after_a_day()
    {
        var revivedAt = _clock.Now.UtcDateTime;
        await _webhooks.StartedAsync(_sessionId, revivedAt);
        _clock.Advance(PlaybackPauseHold.AnnouncedPausesKeptFor + TimeSpan.FromSeconds(1));

        _hold.NotBeforeRevival(_sessionId, revivedAt.AddSeconds(-1)).Should().Be(revivedAt.AddSeconds(-1));
    }

    [Fact]
    public async Task A_held_pause_is_announced_only_once_the_device_s_gate_is_free()
    {
        var stop = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _webhooks.PauseChangedAsync(_sessionId, true);
        var stopping = _announcements.ForDeviceAsync(_deviceId, () => stop.Task);

        _clock.Advance(PlaybackPauseHold.HoldFor);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 0);
        await _streams.DidNotReceive().IsStillPausedAsync(Arg.Any<Guid>());
        stop.SetResult(true);
        await stopping;

        await WaitForAsync(() => _publisher.ReceivedCalls().Any(call => call.GetMethodInfo().Name == nameof(IOutgoingWebhookPublisher.Publish)));
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 1);
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var giveUpAt = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > giveUpAt) throw new TimeoutException("What the test waited for never happened.");
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [Fact]
    public async Task Two_pausing_pings_that_both_changed_nothing_let_go_so_the_next_resume_is_announced()
    {
        await AnnouncedPauseAsync();
        var first = _webhooks.HoldPause(_sessionId) ?? throw new InvalidOperationException("Nothing was held.");
        var second = _webhooks.HoldPause(_sessionId) ?? throw new InvalidOperationException("Nothing was held.");

        _webhooks.DropPause(second);
        _webhooks.DropPause(first);
        await _webhooks.PauseChangedAsync(_sessionId, false);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 1);
    }

    [Fact]
    public async Task A_ping_letting_go_of_a_hold_a_stop_already_ended_leaves_the_next_hold_alone()
    {
        var stale = _webhooks.HoldPause(_sessionId) ?? throw new InvalidOperationException("Nothing was held.");
        await _webhooks.StoppedAsync([_sessionId]);
        var next = _webhooks.HoldPause(_sessionId);

        _webhooks.DropPause(stale);
        await _webhooks.PauseChangedAsync(_sessionId, true, next);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        next.Should().NotBeSameAs(stale);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 1);
    }

    [Fact]
    public async Task A_resume_while_the_next_pausing_ping_is_still_being_written_is_announced_between_the_two_pauses()
    {
        await _webhooks.PauseChangedAsync(_sessionId, true);
        _clock.Advance(PlaybackPauseHold.HoldFor);
        var next = _webhooks.HoldPause(_sessionId);
        await _webhooks.PauseChangedAsync(_sessionId, false);
        await _webhooks.PauseChangedAsync(_sessionId, true, next);
        _clock.Advance(PlaybackPauseHold.HoldFor);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackPaused, 2);
        Received.InOrder(() =>
        {
            _publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
            _publisher.Publish(OutgoingWebhookEvents.PlaybackResumed, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
            _publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());
        });
    }

    private Task<bool> StopOnTheDeviceAsync(Task stop, bool ends) => _announcements.ForDeviceAsync(_deviceId, async () =>
    {
        await stop;
        if (!ends) return false;
        _streams.IsStillOpenAsync(_sessionId).Returns(false);
        await _webhooks.StoppedAsync([_sessionId]);
        return true;
    });

    [Fact]
    public async Task A_resume_waits_for_a_stop_on_the_device_and_is_dropped_when_that_stop_ended_the_stream()
    {
        await AnnouncedPauseAsync();
        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = StopOnTheDeviceAsync(stop.Task, ends: true);

        var resuming = _webhooks.PauseChangedAsync(_sessionId, false, at: _clock.Now.UtcDateTime);

        resuming.IsCompleted.Should().BeFalse();
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
        stop.SetResult();
        await Task.WhenAll(stopping, resuming);

        ReceivedEvent(OutgoingWebhookEvents.PlaybackStopped, 1);
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 0);
    }

    [Fact]
    public async Task A_resume_is_announced_with_the_time_of_its_ping_once_the_device_s_gate_is_free()
    {
        await AnnouncedPauseAsync();
        var resumedAt = _clock.Now.UtcDateTime.AddSeconds(-1);
        var stop = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var stopping = StopOnTheDeviceAsync(stop.Task, ends: false);

        var resuming = _webhooks.PauseChangedAsync(_sessionId, false, at: resumedAt);

        resuming.IsCompleted.Should().BeFalse();
        stop.SetResult();
        await Task.WhenAll(stopping, resuming);

        _publisher.Received(1).Publish(OutgoingWebhookEvents.PlaybackResumed, Arg.Is<PlaybackEventData>(d => d.SessionId == _sessionId), _mediaId, resumedAt);
    }
}
