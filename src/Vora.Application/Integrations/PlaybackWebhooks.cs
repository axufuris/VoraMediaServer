using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Streaming;

namespace Vora.Application.Integrations;

public interface IPlaybackWebhooks
{
    Task StartedAsync(Guid sessionId);

    HeldPause? HoldPause(Guid sessionId);

    void DropPause(HeldPause pause);

    Task PauseChangedAsync(Guid sessionId, bool paused, HeldPause? held = null);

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

    public Task PauseChangedAsync(Guid sessionId, bool paused, HeldPause? held = null)
    {
        if (paused) return HoldPauseAsync(sessionId, held);
        return pauses.Release(sessionId) ? Task.CompletedTask : AnnounceAsync(OutgoingWebhookEvents.PlaybackResumed, [sessionId]);
    }

    public Task StoppedAsync(IReadOnlyCollection<Guid> sessionIds)
    {
        foreach (var sessionId in sessionIds) pauses.Release(sessionId);
        return AnnounceAsync(OutgoingWebhookEvents.PlaybackStopped, sessionIds);
    }

    public Task WatchedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.MediaWatched, [sessionId]);

    private bool WantsPauses() => publisher.Wants(OutgoingWebhookEvents.PlaybackPaused) || publisher.Wants(OutgoingWebhookEvents.PlaybackResumed);

    private async Task HoldPauseAsync(Guid sessionId, HeldPause? held)
    {
        if (!WantsPauses())
        {
            if (held != null) pauses.Forget(held);
            return;
        }

        var pause = held ?? pauses.Reserve(sessionId);
        var pausedAt = clock.GetUtcNow().UtcDateTime;
        var facts = publisher.Wants(OutgoingWebhookEvents.PlaybackPaused) ? await FactsAsync(OutgoingWebhookEvents.PlaybackPaused, [sessionId]) : [];
        void Announce() => _ = AnnounceHeldPauseAsync(sessionId, facts, pausedAt);
        if (!pauses.Arm(pause, Announce)) pauses.Arm(pauses.Reserve(sessionId), Announce);
    }

    private async Task AnnounceHeldPauseAsync(Guid sessionId, List<PlaybackFacts> facts, DateTime pausedAt)
    {
        if (facts is not [var first, ..]) return;
        try
        {
            await announcements.ForDeviceAsync(first.ClientDeviceId, async () =>
            {
                await using var scope = scopes.CreateAsyncScope();
                if (!await scope.ServiceProvider.GetRequiredService<IStreamRepository>().IsStillPausedAsync(sessionId)) return false;
                foreach (var fact in facts) publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, fact.Data, fact.MediaItemId, pausedAt);
                return true;
            });
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't send the {Event} webhook.", OutgoingWebhookEvents.PlaybackPaused);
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
