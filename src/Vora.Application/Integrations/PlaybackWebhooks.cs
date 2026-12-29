using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Streaming;

namespace Vora.Application.Integrations;

public interface IPlaybackWebhooks
{
    Task StartedAsync(Guid sessionId);

    HeldPause? HoldPause(Guid sessionId);

    void DropPause(HeldPause pause);

    Task PauseChangedAsync(Guid sessionId, bool paused, HeldPause? held = null, DateTime? at = null);

    Task StoppedAsync(IReadOnlyCollection<Guid> sessionIds);

    Task WatchedAsync(Guid sessionId);
}

public sealed record PlaybackFacts(Guid MediaItemId, Guid ClientDeviceId, PlaybackEventData Data);

public class PlaybackWebhooks(
    IStreamRepository streams,
    IOutgoingWebhookPublisher publisher,
    IPlaybackPauseHold pauses,
    IPlaybackAnnouncementGate announcements,
    TimeProvider clock,
    IServiceScopeFactory scopes,
    ILogger<PlaybackWebhooks> logger) : IPlaybackWebhooks
{
    public Task StartedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.PlaybackStarted, [sessionId]);

    public HeldPause? HoldPause(Guid sessionId) => WantsPauses() ? pauses.Reserve(sessionId) : null;

    public void DropPause(HeldPause pause) => pauses.Forget(pause);

    public Task PauseChangedAsync(Guid sessionId, bool paused, HeldPause? held = null, DateTime? at = null)
    {
        if (paused) return HoldPauseAsync(sessionId, held, at ?? Now());
        return pauses.Release(sessionId) ? Task.CompletedTask : AnnounceResumeAsync(sessionId, at ?? Now());
    }

    public Task StoppedAsync(IReadOnlyCollection<Guid> sessionIds)
    {
        foreach (var sessionId in sessionIds) pauses.Cancel(sessionId);
        return AnnounceAsync(OutgoingWebhookEvents.PlaybackStopped, sessionIds);
    }

    public Task WatchedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.MediaWatched, [sessionId]);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private bool WantsPauses() => publisher.Wants(OutgoingWebhookEvents.PlaybackPaused) || publisher.Wants(OutgoingWebhookEvents.PlaybackResumed);

    private async Task HoldPauseAsync(Guid sessionId, HeldPause? held, DateTime pausedAt)
    {
        if (!WantsPauses())
        {
            if (held != null) pauses.Forget(held);
            return;
        }

        var pause = held ?? pauses.Reserve(sessionId);
        var facts = publisher.Wants(OutgoingWebhookEvents.PlaybackPaused) ? FactsAsync(OutgoingWebhookEvents.PlaybackPaused, [sessionId]) : Task.FromResult<List<PlaybackFacts>>([]);
        void Announce() => _ = AnnounceOnDeviceAsync(OutgoingWebhookEvents.PlaybackPaused, facts, pausedAt, repository => repository.IsStillPausedAsync(sessionId));
        if (!pauses.Arm(pause, Announce)) pauses.Arm(pauses.Reserve(sessionId), Announce);
        await facts;
    }

    private Task AnnounceResumeAsync(Guid sessionId, DateTime resumedAt) =>
        publisher.Wants(OutgoingWebhookEvents.PlaybackResumed)
            ? AnnounceOnDeviceAsync(OutgoingWebhookEvents.PlaybackResumed, FactsAsync(OutgoingWebhookEvents.PlaybackResumed, [sessionId]), resumedAt, repository => repository.IsStillOpenAsync(sessionId))
            : Task.CompletedTask;

    private async Task AnnounceOnDeviceAsync(string eventName, Task<List<PlaybackFacts>> pending, DateTime occurredAt, Func<IStreamRepository, Task<bool>> stillSo)
    {
        try
        {
            var facts = await pending;
            if (facts is not [var first, ..]) return;
            await announcements.ForDeviceAsync(first.ClientDeviceId, async () =>
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!await stillSo(scope.ServiceProvider.GetRequiredService<IStreamRepository>())) return false;
                foreach (var fact in facts) publisher.Publish(eventName, fact.Data, fact.MediaItemId, occurredAt);
                return true;
            });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't send the {Event} webhook.", eventName);
        }
    }

    private async Task AnnounceAsync(string eventName, IReadOnlyCollection<Guid> sessionIds)
    {
        if (sessionIds.Count == 0 || !publisher.Wants(eventName)) return;

        foreach (var facts in await FactsAsync(eventName, sessionIds))
        {
            publisher.Publish(eventName, facts.Data, facts.MediaItemId);
        }
    }

    private async Task<List<PlaybackFacts>> FactsAsync(string eventName, IReadOnlyCollection<Guid> sessionIds)
    {
        try
        {
            return await streams.GetPlaybackFactsAsync(sessionIds);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't prepare the {Event} webhook.", eventName);
            return [];
        }
    }
}
