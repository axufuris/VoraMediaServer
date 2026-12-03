using System.Diagnostics;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Vora.Application.Iptv;

public sealed class HlsLiveFeed
{
    public const int SegmentsBehindLive = 3;

    private const int MaxPlaylistBytes = 4 * 1024 * 1024;
    private const int MaxSegmentBytes = 64 * 1024 * 1024;
    private const int MaxSubtitleBytes = 1024 * 1024;
    private const int MaxKeyBytes = 1024;
    private const int KeyLength = 16;
    private const int MaxCachedKeys = 32;
    private const int MaxCachedInitializations = 8;
    private const int AudioListingRetries = 3;
    private const int SubtitleListingRetries = 1;
    private const int CopyBufferBytes = 81_920;
    private const int SegmentProbeBytes = 1024;

    private static readonly TimeSpan PlaylistTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(LiveInput.HlsReadTimeoutMicroseconds / 1000);
    private static readonly TimeSpan PlaylistRetryDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan GiveUpAfter = TimeSpan.FromSeconds(30);

    private readonly IHttpClientFactory _clients;
    private readonly IptvRequestPolicy _policy;
    private readonly ILiveSegmentRemuxer _remuxer;
    private readonly ILogger _logger;
    private readonly Dictionary<string, byte[]> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, byte[]> _initializations = new(StringComparer.Ordinal);

    public HlsLiveFeed(IHttpClientFactory clients, IptvRequestPolicy policy, ILiveSegmentRemuxer remuxer, ILogger logger)
    {
        _clients = clients;
        _policy = policy;
        _remuxer = remuxer;
        _logger = logger;
    }

    public async Task CopyToAsync(string playlistUrl, string? audioPlaylistUrl, Stream destination, CancellationToken cancellationToken, string? subtitlePlaylistUrl = null, ILiveCaptionSink? captions = null)
    {
        var joiner = new TransportStreamJoiner();
        long? next = null;
        long? failingSince = null;
        HlsMediaPlaylist? audio = null;
        HlsMediaPlaylist? subtitles = null;

        while (!cancellationToken.IsCancellationRequested)
        {
            var reloaded = Stopwatch.GetTimestamp();
            var playlist = await ReadPlaylistAsync(playlistUrl, cancellationToken);
            if (playlist is null)
            {
                long since = failingSince ??= reloaded;
                if (Stopwatch.GetElapsedTime(since) > GiveUpAfter)
                {
                    _logger.LogWarning("The channel's HLS playlist could not be read for {Seconds} s; the live stream ends here.", (int)GiveUpAfter.TotalSeconds);
                    return;
                }
                await Task.Delay(PlaylistRetryDelay, cancellationToken);
                continue;
            }
            failingSince = null;

            var wait = playlist.TargetDuration / 2;
            if (playlist.Segments.Count > 0)
            {
                var first = NextToRead(playlist, next, joiner);
                foreach (var segment in playlist.Segments.Where(segment => segment.Sequence >= first))
                {
                    HlsSegment? audioSegment = null;
                    if (audioPlaylistUrl is not null)
                    {
                        audio = await AudioListingAsync(audioPlaylistUrl, audio, segment.Sequence, cancellationToken);
                        audioSegment = audio?.Segments.FirstOrDefault(listed => listed.Sequence == segment.Sequence);
                    }
                    IReadOnlyList<LiveCaptionCue>? cues = null;
                    if (subtitlePlaylistUrl is not null && captions is not null)
                    {
                        subtitles = await ListingAsync(subtitlePlaylistUrl, subtitles, segment.Sequence, SubtitleListingRetries, cancellationToken);
                        cues = await CuesAsync(subtitles?.Segments.FirstOrDefault(listed => listed.Sequence == segment.Sequence), cancellationToken);
                    }
                    await CopySegmentAsync(segment, audioSegment, audioPlaylistUrl is not null, joiner, destination, cancellationToken, cues, captions);
                    next = segment.Sequence + 1;
                    wait = segment.Duration;
                }
                next ??= first;
            }

            if (playlist.Ended) return;

            var remaining = TimeSpan.FromSeconds(wait) - Stopwatch.GetElapsedTime(reloaded);
            if (remaining > TimeSpan.Zero) await Task.Delay(remaining, cancellationToken);
        }
    }

    public async Task<bool> SegmentAnswersAsync(HlsSegment segment, CancellationToken cancellationToken)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        quiet.CancelAfter(ReadTimeout);
        try
        {
            using var request = _policy.Get(segment.Address.AbsoluteUri);
            request.Headers.Range = new RangeHeaderValue(0, SegmentProbeBytes - 1);
            using var response = await _clients.CreateClient(IptvManager.HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            if (!response.IsSuccessStatusCode) return false;

            await using var body = await response.Content.ReadAsStreamAsync(quiet.Token);
            return await body.ReadAsync(new byte[SegmentProbeBytes], quiet.Token) > 0;
        }
        catch (Exception ex) when ((ex is HttpRequestException or IOException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    public async Task<byte[]?> ReadSegmentAsync(HlsSegment segment, CancellationToken cancellationToken)
    {
        if (await DownloadAsync(segment.Address, MaxSegmentBytes, ReadTimeout, cancellationToken) is not { } download) return null;
        if (segment.Key is not { } key) return download.Data;
        if (await KeyAsync(key.Address, cancellationToken) is not { } secret) return null;

        try
        {
            using var aes = Aes.Create();
            aes.Key = secret;
            return aes.DecryptCbc(download.Data, key.InitializationVector ?? SequenceVector(segment.Sequence), PaddingMode.PKCS7);
        }
        catch (CryptographicException)
        {
            _logger.LogDebug("Live HLS segment {Sequence} could not be decrypted.", segment.Sequence);
            return null;
        }
    }

    public async Task<byte[]?> ReadTransportStreamAsync(HlsSegment video, HlsSegment? audio, bool remux, CancellationToken cancellationToken)
    {
        if (await ReadSegmentAsync(video, cancellationToken) is not { } videoData) return null;
        if (!remux) return videoData;

        var videoPart = new LiveSegmentPart(videoData, await InitializationAsync(video, cancellationToken));
        LiveSegmentPart? audioPart = null;
        if (audio is not null && await ReadSegmentAsync(audio, cancellationToken) is { } audioData)
        {
            audioPart = new LiveSegmentPart(audioData, await InitializationAsync(audio, cancellationToken));
        }
        return await _remuxer.ToTransportStreamAsync(videoPart, audioPart, cancellationToken);
    }

    public sealed record PlaylistText(string Text, Uri Address);

    public async Task<PlaylistText?> ReadPlaylistTextAsync(string playlistUrl, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(playlistUrl, UriKind.Absolute, out var address)) return null;
        if (await DownloadAsync(address, MaxPlaylistBytes, PlaylistTimeout, cancellationToken) is not { } download) return null;
        return new PlaylistText(Encoding.UTF8.GetString(download.Data), download.Address);
    }

    public async Task<HlsMediaPlaylist?> ReadPlaylistAsync(string playlistUrl, CancellationToken cancellationToken) =>
        await ReadPlaylistTextAsync(playlistUrl, cancellationToken) is { } playlist && !HlsMasterPlaylist.IsMaster(playlist.Text)
            ? HlsMediaPlaylist.Parse(playlist.Text, playlist.Address)
            : null;

    private long NextToRead(HlsMediaPlaylist playlist, long? next, TransportStreamJoiner joiner)
    {
        var segments = playlist.Segments;
        var liveEdge = segments[playlist.LiveStartIndex(SegmentsBehindLive)].Sequence;
        if (next is not { } expected) return liveEdge;

        var oldest = segments[0].Sequence;
        if (expected < oldest)
        {
            _logger.LogInformation("Live HLS fell {Count} segment(s) behind the channel's playlist; it carries on from the oldest one still listed.", oldest - expected);
            joiner.MarkGap();
            return oldest;
        }
        if (expected > segments[^1].Sequence + 1 + segments.Count)
        {
            _logger.LogInformation("The channel restarted its segment numbering; the live stream carries on from the live edge.");
            joiner.MarkGap();
            return liveEdge;
        }
        return expected;
    }

    private async Task<HlsMediaPlaylist?> AudioListingAsync(string audioPlaylistUrl, HlsMediaPlaylist? known, long sequence, CancellationToken cancellationToken)
    {
        var listing = await ListingAsync(audioPlaylistUrl, known, sequence, AudioListingRetries, cancellationToken);
        if (!Settled(listing, sequence))
        {
            _logger.LogInformation("The audio of live HLS segment {Sequence} is not listed; that segment plays without sound.", sequence);
        }
        return listing;
    }

    private async Task<HlsMediaPlaylist?> ListingAsync(string playlistUrl, HlsMediaPlaylist? known, long sequence, int retries, CancellationToken cancellationToken)
    {
        var listing = known;
        for (var attempt = 0; attempt <= retries; attempt++)
        {
            if (Settled(listing, sequence)) return listing;
            if (attempt > 0) await Task.Delay(PlaylistRetryDelay, cancellationToken);
            listing = await ReadPlaylistAsync(playlistUrl, cancellationToken) ?? listing;
        }
        return listing;
    }

    private static bool Settled(HlsMediaPlaylist? listing, long sequence) =>
        listing is not null && (listing.Segments.Any(segment => segment.Sequence == sequence) || listing.Segments.Count == 0 || listing.Segments[^1].Sequence > sequence);

    private async Task<IReadOnlyList<LiveCaptionCue>?> CuesAsync(HlsSegment? segment, CancellationToken cancellationToken)
    {
        if (segment is null) return null;
        var data = segment.Key is null
            ? (await DownloadAsync(segment.Address, MaxSubtitleBytes, ReadTimeout, cancellationToken))?.Data
            : await ReadSegmentAsync(segment, cancellationToken);
        if (data is null) return null;

        var cues = WebVttCues.ParseOnStreamClock(Encoding.UTF8.GetString(data));
        if (cues is null) _logger.LogDebug("Live HLS subtitle segment {Sequence} is not WebVTT; it is left out.", segment.Sequence);
        return cues;
    }

    private async Task<byte[]?> InitializationAsync(HlsSegment segment, CancellationToken cancellationToken)
    {
        if (segment.Initialization is not { } address) return null;
        if (_initializations.TryGetValue(address.AbsoluteUri, out var known)) return known;
        if (await DownloadAsync(address, MaxSegmentBytes, ReadTimeout, cancellationToken) is not { } download) return null;

        if (_initializations.Count >= MaxCachedInitializations) _initializations.Clear();
        _initializations[address.AbsoluteUri] = download.Data;
        return download.Data;
    }

    private async Task CopySegmentAsync(HlsSegment segment, HlsSegment? audioSegment, bool separateAudio, TransportStreamJoiner joiner, Stream destination, CancellationToken cancellationToken, IReadOnlyList<LiveCaptionCue>? cues = null, ILiveCaptionSink? captions = null)
    {
        var remux = separateAudio || segment.Initialization is not null;
        var data = await ReadTransportStreamAsync(segment, audioSegment, remux, cancellationToken);
        var discontinuity = segment.Discontinuity || audioSegment?.Discontinuity == true;
        if (data is null || !joiner.TryJoin(data, discontinuity, out var joined))
        {
            joiner.MarkGap();
            _logger.LogInformation("Live HLS segment {Sequence} could not be read; the stream carries on from the next one without a gap.", segment.Sequence);
            return;
        }
        if (joiner.Realigned)
        {
            _logger.LogDebug("Live HLS segment {Sequence} starts a new timeline and is placed straight after the previous one.", segment.Sequence);
        }

        if (captions is not null)
        {
            if (joiner.VideoStart is { } videoStart) captions.Started(videoStart);
            if (cues is { Count: > 0 }) captions.Add(OnJoinedClock(cues, joiner));
        }

        await destination.WriteAsync(joined.AsMemory(), cancellationToken);
        await destination.FlushAsync(cancellationToken);
    }

    private static List<LiveCaptionCue> OnJoinedClock(IReadOnlyList<LiveCaptionCue> cues, TransportStreamJoiner joiner)
    {
        var joined = new List<LiveCaptionCue>(cues.Count);
        foreach (var cue in cues)
        {
            if (joiner.OnJoinedClock(cue.Start) is not { } start) continue;
            joined.Add(cue with { Start = start, End = start + (cue.End - cue.Start) });
        }
        return joined;
    }

    private async Task<byte[]?> KeyAsync(Uri address, CancellationToken cancellationToken)
    {
        if (_keys.TryGetValue(address.AbsoluteUri, out var known)) return known;
        if (await DownloadAsync(address, MaxKeyBytes, ReadTimeout, cancellationToken) is not { Data.Length: KeyLength } download) return null;

        if (_keys.Count >= MaxCachedKeys) _keys.Clear();
        _keys[address.AbsoluteUri] = download.Data;
        return download.Data;
    }

    private static byte[] SequenceVector(long sequence)
    {
        var vector = new byte[16];
        for (var index = 0; index < 8; index++) vector[15 - index] = (byte)(sequence >> (8 * index));
        return vector;
    }

    private sealed record Download(byte[] Data, Uri Address);

    private async Task<Download?> DownloadAsync(Uri address, int limit, TimeSpan quietLimit, CancellationToken cancellationToken)
    {
        using var quiet = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        quiet.CancelAfter(quietLimit);
        try
        {
            using var request = _policy.Get(address.AbsoluteUri);
            using var response = await _clients.CreateClient(IptvManager.HttpClientName).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, quiet.Token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("Live HLS request answered {Status}.", (int)response.StatusCode);
                return null;
            }

            await using var body = await response.Content.ReadAsStreamAsync(quiet.Token);
            using var memory = new MemoryStream();
            var buffer = new byte[CopyBufferBytes];
            while (true)
            {
                quiet.CancelAfter(quietLimit);
                var read = await body.ReadAsync(buffer, quiet.Token);
                if (read == 0) break;
                if (memory.Length + read > limit) return null;
                memory.Write(buffer, 0, read);
            }
            return new Download(memory.ToArray(), response.RequestMessage?.RequestUri ?? address);
        }
        catch (Exception ex) when ((ex is HttpRequestException or IOException or OperationCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Live HLS request failed ({Error}).", ex.GetType().Name);
            return null;
        }
    }
}
