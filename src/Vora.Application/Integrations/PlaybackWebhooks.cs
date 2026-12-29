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

public class PlaybackWebhooks(IStreamRepository streams, IOutgoingWebhookPublisher publisher, ILogger<PlaybackWebhooks> logger) : IPlaybackWebhooks
{
    public Task StartedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.PlaybackStarted, [sessionId]);

    public Task PauseChangedAsync(Guid sessionId, bool paused) =>
        AnnounceAsync(paused ? OutgoingWebhookEvents.PlaybackPaused : OutgoingWebhookEvents.PlaybackResumed, [sessionId]);

    public Task StoppedAsync(IReadOnlyCollection<Guid> sessionIds) => AnnounceAsync(OutgoingWebhookEvents.PlaybackStopped, sessionIds);

    public Task WatchedAsync(Guid sessionId) => AnnounceAsync(OutgoingWebhookEvents.MediaWatched, [sessionId]);

    private async Task AnnounceAsync(string eventName, IReadOnlyCollection<Guid> sessionIds)
    {
        if (sessionIds.Count == 0 || !publisher.Wants(eventName)) return;

        try
        {
            foreach (var facts in await streams.GetPlaybackFactsAsync(sessionIds))
            {
                publisher.Publish(eventName, facts.Data, facts.MediaItemId);
            }
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Couldn't prepare the {Event} webhook.", eventName);
        }
    }
}
