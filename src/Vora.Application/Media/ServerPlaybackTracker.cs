using System.Collections.Concurrent;
using Vora.Application.Integrations;

namespace Vora.Application.Media;

public class ServerPlaybackTracker(IOutgoingWebhookPublisher? webhooks = null) : IServerPlaybackTracker
{
    private static readonly TimeSpan SessionTtl = TimeSpan.FromSeconds(45);

    private readonly ConcurrentDictionary<Guid, ServerPlaybackSessionVM> _sessions = new();
    private readonly ConcurrentDictionary<Guid, Guid> _accounts = new();
    private readonly ConcurrentDictionary<Guid, Guid> _plays = new();

    public void Heartbeat(ServerPlaybackHeartbeat heartbeat)
    {
        var now = DateTime.UtcNow;
        _sessions.TryGetValue(heartbeat.ProfileId, out var before);
        var previousTrack = before?.TrackId;
        var previousPosition = before?.CurrentTimeSeconds;
        var previousDuration = before?.DurationSeconds;
        _accounts[heartbeat.ProfileId] = heartbeat.AccountId;
        _sessions.AddOrUpdate(
            heartbeat.ProfileId,
            _ => new ServerPlaybackSessionVM
            {
                ProfileId = heartbeat.ProfileId,
                ProfileName = heartbeat.ProfileName,
                ProfileImageUrl = heartbeat.ProfileImageUrl,
                TrackId = heartbeat.TrackId,
                TrackTitle = heartbeat.TrackTitle,
                Artist = heartbeat.Artist,
                AlbumTitle = heartbeat.AlbumTitle,
                AlbumArtworkUrl = heartbeat.AlbumArtworkUrl,
                DurationSeconds = heartbeat.DurationSeconds,
                CurrentTimeSeconds = heartbeat.CurrentTimeSeconds,
                StartedAt = now,
                LastHeartbeatAt = now
            },
            (_, existing) =>
            {
                if (existing.TrackId != heartbeat.TrackId)
                {
                    existing.StartedAt = now;
                }
                existing.ProfileName = heartbeat.ProfileName;
                existing.ProfileImageUrl = heartbeat.ProfileImageUrl;
                existing.TrackId = heartbeat.TrackId;
                existing.TrackTitle = heartbeat.TrackTitle;
                existing.Artist = heartbeat.Artist;
                existing.AlbumTitle = heartbeat.AlbumTitle;
                existing.AlbumArtworkUrl = heartbeat.AlbumArtworkUrl;
                existing.DurationSeconds = heartbeat.DurationSeconds;
                existing.CurrentTimeSeconds = heartbeat.CurrentTimeSeconds;
                existing.LastHeartbeatAt = now;
                return existing;
            });

        if (previousTrack == heartbeat.TrackId && _plays.ContainsKey(heartbeat.ProfileId)) return;

        var play = Guid.NewGuid();
        var stoppedPlay = _plays.TryGetValue(heartbeat.ProfileId, out var earlier) ? earlier : play;
        _plays[heartbeat.ProfileId] = play;
        if (previousTrack is { } stoppedTrack && stoppedTrack != heartbeat.TrackId)
        {
            Announce(OutgoingWebhookEvents.PlaybackStopped, stoppedPlay, heartbeat.ProfileId, heartbeat.ProfileName, stoppedTrack, previousPosition, previousDuration);
        }
        Announce(OutgoingWebhookEvents.PlaybackStarted, play, heartbeat.ProfileId, heartbeat.ProfileName, heartbeat.TrackId, heartbeat.CurrentTimeSeconds, heartbeat.DurationSeconds);
    }

    public void Stop(Guid profileId)
    {
        if (_sessions.TryRemove(profileId, out var stopped)) AnnounceStopped(stopped);
        _accounts.TryRemove(profileId, out _);
    }

    public void Sweep() => PruneExpired();

    private void AnnounceStopped(ServerPlaybackSessionVM session)
    {
        var play = _plays.TryRemove(session.ProfileId, out var id) ? id : Guid.NewGuid();
        Announce(OutgoingWebhookEvents.PlaybackStopped, play, session.ProfileId, session.ProfileName, session.TrackId, session.CurrentTimeSeconds, session.DurationSeconds);
    }

    private void Announce(string eventName, Guid playId, Guid profileId, string profileName, Guid trackId, double? position, double? duration)
    {
        if (webhooks == null || !webhooks.Wants(eventName)) return;
        webhooks.Publish(eventName, new PlaybackEventData(playId, "music", profileId, profileName, null, null, null, null, null, position ?? 0, duration ?? 0), trackId);
    }

    public List<ServerPlaybackSessionVM> GetActive(Guid? excludeProfileId, Guid? onlyAccountId = null)
    {
        PruneExpired();
        var query = _sessions.Values.AsEnumerable();
        if (excludeProfileId.HasValue)
        {
            query = query.Where(s => s.ProfileId != excludeProfileId.Value);
        }
        if (onlyAccountId is Guid accountId)
        {
            query = query.Where(s => _accounts.TryGetValue(s.ProfileId, out var owner) && owner == accountId);
        }
        return query
            .OrderByDescending(s => s.LastHeartbeatAt)
            .ToList();
    }

    private int PruneExpired()
    {
        var cutoff = DateTime.UtcNow - SessionTtl;
        var removed = 0;
        foreach (var kv in _sessions.ToArray())
        {
            if (kv.Value.LastHeartbeatAt < cutoff)
            {
                if (_sessions.TryRemove(kv.Key, out var expired))
                {
                    removed++;
                    AnnounceStopped(expired);
                }
                _accounts.TryRemove(kv.Key, out _);
            }
        }
        return removed;
    }
}
