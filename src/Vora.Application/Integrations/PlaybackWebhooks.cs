using Microsoft.Extensions.Logging;
using Vora.Application.Streaming;

namespace Vora.Application.Integrations;

public interface IPlaybackWebhooks
{
    Task StartedAsync(Guid sessionId);

    Task PauseChangedAsync(Guid sessionId, bool paused);

    Task StoppedAsync(IReadOnlyCollection<Guid> sessionIds);

    Task WatchedAsync(Guid sessionId);
}

public sealed record PlaybackFacts(Guid MediaItemId, PlaybackEventData Data);

public class PlaybackWebhooks(
    IStreamRepository streams,
    IOutgoingWebhookPublisher publisher,
    IPlaybackPauseHold pauses,
    TimeProvider clock,
    ILogger<PlaybackWebhooks> logger) : IPlaybackWebhooks
{
    public Task StartedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.PlaybackStarted, [sessionId]);

    public Task PauseChangedAsync(Guid sessionId, bool paused)
    {
        if (paused) return HoldPauseAsync(sessionId);
        return pauses.Release(sessionId) ? Task.CompletedTask : AnnounceAsync(OutgoingWebhookEvents.PlaybackResumed, [sessionId]);
    }

    public Task StoppedAsync(IReadOnlyCollection<Guid> sessionIds)
    {
        foreach (var sessionId in sessionIds) pauses.Release(sessionId);
        return AnnounceAsync(OutgoingWebhookEvents.PlaybackStopped, sessionIds);
    }

    public Task WatchedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.MediaWatched, [sessionId]);

    private async Task HoldPauseAsync(Guid sessionId)
    {
        if (!publisher.Wants(OutgoingWebhookEvents.PlaybackPaused)) return;

        var pausedAt = clock.GetUtcNow().UtcDateTime;
        foreach (var facts in await FactsAsync(OutgoingWebhookEvents.PlaybackPaused, [sessionId]))
        {
            pauses.Hold(sessionId, () => publisher.Publish(OutgoingWebhookEvents.PlaybackPaused, facts.Data, facts.MediaItemId, pausedAt));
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
