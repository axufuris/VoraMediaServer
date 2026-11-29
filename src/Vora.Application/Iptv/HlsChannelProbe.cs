namespace Vora.Application.Iptv;

public enum ChannelHealth
{
    Healthy,
    Unreachable,
    NoSegments,
    SegmentUnreachable,
    Stalled
}

public sealed class HlsChannelProbe
{
    public const int AdvanceChecks = 2;

    private static readonly TimeSpan ShortestWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(12);

    private readonly HlsLiveFeed _feed;
    private readonly Func<TimeSpan, CancellationToken, Task> _waitAsync;

    public HlsChannelProbe(HlsLiveFeed feed, Func<TimeSpan, CancellationToken, Task>? waitAsync = null)
    {
        _feed = feed;
        _waitAsync = waitAsync ?? Task.Delay;
    }

    public async Task<ChannelHealth> ProbeAsync(string url, CancellationToken cancellationToken)
    {
        if (await _feed.ReadPlaylistTextAsync(url, cancellationToken) is not { } given || !given.Text.Contains("#EXTM3U", StringComparison.Ordinal))
        {
            return ChannelHealth.Unreachable;
        }

        var addresses = new List<string>();
        var playlists = new List<HlsMediaPlaylist>();
        if (HlsMasterPlaylist.IsMaster(given.Text))
        {
            if (HlsMasterPlaylist.Choose(given.Text, given.Address) is not { } choice) return ChannelHealth.NoSegments;
            addresses.Add(choice.Video.AbsoluteUri);
            if (choice.Audio is { } audio) addresses.Add(audio.AbsoluteUri);
            foreach (var address in addresses)
            {
                if (await _feed.ReadPlaylistAsync(address, cancellationToken) is not { } playlist) return ChannelHealth.Unreachable;
                playlists.Add(playlist);
            }
        }
        else
        {
            addresses.Add(given.Address.AbsoluteUri);
            playlists.Add(HlsMediaPlaylist.Parse(given.Text, given.Address));
        }

        if (playlists.Any(playlist => playlist.Segments.Count == 0)) return ChannelHealth.NoSegments;
        if (!await _feed.SegmentAnswersAsync(playlists[0].Segments[^1], cancellationToken)) return ChannelHealth.SegmentUnreachable;

        var waiting = Enumerable.Range(0, playlists.Count).Where(index => !playlists[index].Ended).ToList();
        for (var check = 0; check < AdvanceChecks && waiting.Count > 0; check++)
        {
            await _waitAsync(Wait(waiting.Select(index => playlists[index])), cancellationToken);
            foreach (var index in waiting.ToList())
            {
                if (await _feed.ReadPlaylistAsync(addresses[index], cancellationToken) is { Segments.Count: > 0 } again && Advanced(playlists[index], again))
                {
                    waiting.Remove(index);
                }
            }
        }
        return waiting.Count == 0 ? ChannelHealth.Healthy : ChannelHealth.Stalled;
    }

    private static TimeSpan Wait(IEnumerable<HlsMediaPlaylist> playlists)
    {
        var target = TimeSpan.FromSeconds(playlists.Max(playlist => playlist.TargetDuration));
        return target < ShortestWait ? ShortestWait : target > LongestWait ? LongestWait : target;
    }

    private static bool Advanced(HlsMediaPlaylist before, HlsMediaPlaylist after) =>
        after.Segments[^1].Sequence > before.Segments[^1].Sequence || after.Segments[^1].Address != before.Segments[^1].Address;
}
