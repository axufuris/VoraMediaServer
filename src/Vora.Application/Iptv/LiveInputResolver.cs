using Microsoft.Extensions.Logging;

namespace Vora.Application.Iptv;

public interface ILiveInputResolver
{
    Task<LiveInput> ResolveAsync(IptvUpstream upstream, CancellationToken cancellationToken = default);

    Task FeedAsync(LiveInput input, IptvRequestPolicy policy, Stream destination, ILiveCaptionSink? captions = null, CancellationToken cancellationToken = default);
}

public sealed class LiveInputResolver : ILiveInputResolver
{
    private static readonly TimeSpan ResolveTimeout = TimeSpan.FromSeconds(10);

    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILiveSegmentRemuxer _remuxer;
    private readonly ILogger<LiveInputResolver> _logger;

    public LiveInputResolver(IHttpClientFactory httpClientFactory, ILiveSegmentRemuxer remuxer, ILogger<LiveInputResolver> logger)
    {
        _httpClientFactory = httpClientFactory;
        _remuxer = remuxer;
        _logger = logger;
    }

    public async Task<LiveInput> ResolveAsync(IptvUpstream upstream, CancellationToken cancellationToken = default)
    {
        var hls = IsHlsAddress(upstream.Url);
        var fallback = new LiveInput(upstream.Url, Hls: hls);
        if (!hls) return fallback;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ResolveTimeout);
        try
        {
            var feed = Feed(upstream.Policy);
            if (await feed.ReadPlaylistTextAsync(upstream.Url, timeout.Token) is not { } given) return fallback;

            var media = given.Address;
            LiveSubtitles? subtitles = null;
            HlsMediaPlaylist? playlist;
            if (HlsMasterPlaylist.IsMaster(given.Text))
            {
                if (HlsMasterPlaylist.Choose(given.Text, given.Address) is not { } choice) return fallback;
                media = choice.Video;
                subtitles = choice.Subtitles;
                if (choice.Audio is { } audio) fallback = new LiveInput(choice.Video.AbsoluteUri, audio.AbsoluteUri, Hls: true);
                playlist = await feed.ReadPlaylistAsync(media.AbsoluteUri, timeout.Token);
            }
            else
            {
                playlist = HlsMediaPlaylist.Parse(given.Text, given.Address);
            }

            if (playlist is not { Joinable: true }) return Unjoined(fallback);

            var start = playlist.Segments[playlist.LiveStartIndex(HlsLiveFeed.SegmentsBehindLive)];
            if (start.Initialization is null)
            {
                var contents = await feed.ReadSegmentAsync(start, timeout.Token) is { } segment ? TransportStreamJoiner.Probe(segment) : null;
                if (contents is not null && (contents.HasAudio || fallback.AudioUrl is null)) return Joined(new LiveInput(media.AbsoluteUri, Hls: true, Joined: true, Subtitles: subtitles));
            }

            HlsSegment? audioStart = null;
            if (fallback.AudioUrl is { } audioUrl)
            {
                var audioPlaylist = await feed.ReadPlaylistAsync(audioUrl, timeout.Token);
                audioStart = audioPlaylist is { Joinable: true } ? audioPlaylist.Segments.FirstOrDefault(segment => segment.Sequence == start.Sequence) : null;
                if (audioStart is null) return Unjoined(fallback);
            }

            var remuxed = await feed.ReadTransportStreamAsync(start, audioStart, remux: true, timeout.Token) is { } stream ? TransportStreamJoiner.Probe(stream) : null;
            if (remuxed is not { HasVideo: true, HasAudio: true, Aligned: true }) return Unjoined(fallback);
            return Joined(new LiveInput(media.AbsoluteUri, fallback.AudioUrl, Hls: true, Joined: true, subtitles));
        }
        catch (Exception ex) when ((ex is HttpRequestException or OperationCanceledException or UriFormatException or InvalidOperationException or IOException) && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("Could not read the channel's HLS playlist ({Error}); FFmpeg reads it as given.", ex.GetType().Name);
            return Unjoined(fallback);
        }
    }

    public Task FeedAsync(LiveInput input, IptvRequestPolicy policy, Stream destination, ILiveCaptionSink? captions = null, CancellationToken cancellationToken = default) =>
        Feed(policy).CopyToAsync(input.Url, input.AudioUrl, destination, cancellationToken, captions is null ? null : input.Subtitles?.Url, captions);

    internal static bool IsHlsAddress(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        return uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);
    }

    private HlsLiveFeed Feed(IptvRequestPolicy policy) =>
        new(_httpClientFactory, policy, _remuxer, _logger);

    private LiveInput Joined(LiveInput input)
    {
        if (input.Subtitles is { } subtitles)
        {
            _logger.LogInformation("The channel's HLS stream carries {Name} subtitles in a WebVTT playlist of their own; they are kept as a subtitle track.", subtitles.Name);
        }
        _logger.LogInformation(input.AudioUrl is null
            ? "The channel's HLS segments are joined into one stream for FFmpeg, with timestamps that carry on across ad breaks and lost segments."
            : "The channel's HLS video and audio segments are paired and joined into one stream for FFmpeg, so the sound stays with the picture across breaks.");
        return input;
    }

    private LiveInput Unjoined(LiveInput fallback)
    {
        if (fallback.AudioUrl is not null)
        {
            _logger.LogInformation("The channel's HLS stream carries its audio in a playlist of its own; FFmpeg reads the video and the audio as two inputs.");
        }
        return fallback;
    }
}
