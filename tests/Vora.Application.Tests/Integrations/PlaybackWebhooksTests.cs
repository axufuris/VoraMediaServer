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
    private readonly PlaybackPauseHold _hold;
    private readonly PlaybackWebhooks _webhooks;

    public PlaybackWebhooksTests()
    {
        _hold = new PlaybackPauseHold(_clock);
        _webhooks = new PlaybackWebhooks(_streams, _publisher, _hold, _clock, NullLogger<PlaybackWebhooks>.Instance);
        _publisher.Wants(Arg.Any<string>()).Returns(true);
        _streams.GetPlaybackFactsAsync(Arg.Any<IReadOnlyCollection<Guid>>())
            .Returns(call => call.Arg<IReadOnlyCollection<Guid>>()
                .Select(id => new PlaybackFacts(_mediaId, new PlaybackEventData(id, "video", null, "Andy", "Andy", "Vora Web", "Edge", null, "DirectPlay", 600, 3600)))
                .ToList());
    }

    private void ReceivedEvent(string eventName, int times) =>
        _publisher.Received(times).Publish(eventName, Arg.Any<object>(), Arg.Any<Guid?>(), Arg.Any<DateTime?>());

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
    public async Task Nothing_is_held_while_no_webhook_wants_pauses()
    {
        _publisher.Wants(OutgoingWebhookEvents.PlaybackPaused).Returns(false);

        await _webhooks.PauseChangedAsync(_sessionId, true);
        await _webhooks.PauseChangedAsync(_sessionId, false);

        _hold.Release(_sessionId).Should().BeFalse();
        ReceivedEvent(OutgoingWebhookEvents.PlaybackResumed, 1);
        await _streams.Received(1).GetPlaybackFactsAsync(Arg.Any<IReadOnlyCollection<Guid>>());
    }
}
