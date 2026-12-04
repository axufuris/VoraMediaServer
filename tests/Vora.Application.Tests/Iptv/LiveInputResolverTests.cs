using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using static Vora.Application.Tests.Iptv.TransportStreamSample;

namespace Vora.Application.Tests.Iptv;

public class LiveInputResolverTests
{
    private sealed class Redirected : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Func<Uri, HttpResponseMessage> _respond;
        private readonly Uri _from;
        private readonly Uri _to;

        public Redirected(Uri from, Uri to, Func<Uri, HttpResponseMessage> respond)
        {
            _from = from;
            _to = to;
            _respond = respond;
        }

        public List<string> Requested { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var asked = request.RequestUri ?? throw new InvalidOperationException("No address.");
            Requested.Add(asked.AbsoluteUri);
            var answered = asked == _from ? _to : asked;
            var response = _respond(answered);
            response.RequestMessage = new HttpRequestMessage(HttpMethod.Get, answered);
            return Task.FromResult(response);
        }
    }

    private const string Master = """
        #EXTM3U
        #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",DEFAULT=YES,URI="audio/en.m3u8?jwt=t1"
        #EXT-X-STREAM-INF:BANDWIDTH=3321280,AUDIO="audio"
        3321280/playlist.m3u8?jwt=t1
        """;

    private const string MuxedMaster = """
        #EXTM3U
        #EXT-X-STREAM-INF:BANDWIDTH=800000
        low/index.m3u8
        #EXT-X-STREAM-INF:BANDWIDTH=2400000
        high/index.m3u8
        """;

    private const string Variant = """
        #EXTM3U
        #EXT-X-TARGETDURATION:5
        #EXT-X-MEDIA-SEQUENCE:7
        #EXTINF:5,
        seg_7.ts
        #EXTINF:5,
        seg_8.ts
        #EXTINF:5,
        seg_9.ts
        #EXTINF:5,
        seg_10.ts
        """;

    private static readonly Uri Redirect = new("https://redirect.example.com/plu-abc.m3u8");
    private static readonly Uri Stitcher = new("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1");

    private sealed class PairingRemuxer(byte[]? result) : ILiveSegmentRemuxer
    {
        public List<(LiveSegmentPart Video, LiveSegmentPart? Audio)> Calls { get; } = [];

        public Task<byte[]?> ToTransportStreamAsync(LiveSegmentPart video, LiveSegmentPart? audio, CancellationToken cancellationToken = default)
        {
            Calls.Add((video, audio));
            return Task.FromResult(result);
        }
    }

    private const string FragmentedVariant = """
        #EXTM3U
        #EXT-X-TARGETDURATION:4
        #EXT-X-MEDIA-SEQUENCE:20
        #EXT-X-MAP:URI="init.mp4"
        #EXTINF:4,
        seg_20.m4s
        #EXTINF:4,
        seg_21.m4s
        #EXTINF:4,
        seg_22.m4s
        #EXTINF:4,
        seg_23.m4s
        """;

    private const string AudioRendition = """
        #EXTM3U
        #EXT-X-TARGETDURATION:4
        #EXT-X-MEDIA-SEQUENCE:20
        #EXT-X-MAP:URI="a_init.mp4"
        #EXTINF:4,
        a_20.m4s
        #EXTINF:4,
        a_21.m4s
        #EXTINF:4,
        a_22.m4s
        #EXTINF:4,
        a_23.m4s
        """;

    private static LiveInputResolver Resolver(IHttpClientFactory upstream, ILiveSegmentRemuxer? remuxer = null) =>
        new(upstream, remuxer ?? new PairingRemuxer(null), NullLogger<LiveInputResolver>.Instance);

    private static StubUpstream FragmentedChannel(string audioRendition) => new StubUpstream()
        .On(Path("/master.m3u8"), Master)
        .On(Path("/3321280/playlist.m3u8"), FragmentedVariant)
        .On(Path("/audio/en.m3u8"), audioRendition)
        .OnBytes(Path("/3321280/init.mp4"), [1, 2, 3], "video/mp4")
        .OnBytes(Path("/3321280/seg_21.m4s"), [4, 5, 6], "video/mp4")
        .OnBytes(Path("/audio/a_init.mp4"), [7, 8], "audio/mp4")
        .OnBytes(Path("/audio/a_21.m4s"), [9], "audio/mp4");

    private static IptvUpstream Upstream(string url) => new(url, IptvRequestPolicy.None);

    private static Func<Uri, bool> Path(string name) => uri => uri.AbsolutePath.EndsWith(name, StringComparison.Ordinal);

    private static HttpResponseMessage Text(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    private static HttpResponseMessage Bytes(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    [Fact]
    public async Task A_redirected_stitched_playlist_whose_video_segments_carry_the_audio_is_joined_from_where_it_was_redirected_to()
    {
        var stub = new Redirected(Redirect, Stitcher, uri => uri.AbsolutePath switch
        {
            "/channel/abc/master.m3u8" => Text(Master),
            "/channel/abc/3321280/playlist.m3u8" => Text(Variant),
            "/channel/abc/3321280/seg_8.ts" => Bytes(Segment(0, 30)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound)
        });

        var input = await Resolver(stub).ResolveAsync(Upstream(Redirect.AbsoluteUri), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1", Hls: true, Joined: true));
        stub.Requested.Should().Equal(
            Redirect.AbsoluteUri,
            "https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1",
            "https://stitcher.example.com/channel/abc/3321280/seg_8.ts");
    }

    [Fact]
    public async Task Video_segments_without_audio_whose_audio_playlist_cannot_be_read_keep_two_inputs()
    {
        var stub = new StubUpstream()
            .On(Path("/master.m3u8"), Master)
            .On(Path("/3321280/playlist.m3u8"), Variant)
            .OnBytes(Path("/seg_8.ts"), Segment(0, 30, withAudio: false), "video/mp2t");

        var input = await Resolver(stub).ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput(
            "https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1",
            "https://stitcher.example.com/channel/abc/audio/en.m3u8?jwt=t1",
            Hls: true));
    }

    [Fact]
    public async Task A_master_without_an_audio_playlist_is_joined_from_its_best_variant()
    {
        var stub = new StubUpstream()
            .On(Path("/live/news.m3u8"), MuxedMaster)
            .On(Path("/high/index.m3u8"), Variant)
            .OnBytes(Path("/high/seg_8.ts"), Segment(0, 30), "video/mp2t");

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("https://iptv.example.com/live/high/index.m3u8", Hls: true, Joined: true));
    }

    [Fact]
    public async Task A_media_playlist_given_directly_is_joined_as_it_is()
    {
        var stub = new StubUpstream()
            .On(Path("/live/news.m3u8"), Variant)
            .OnBytes(Path("/live/seg_8.ts"), Segment(0, 30), "video/mp2t");

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("https://iptv.example.com/live/news.m3u8", Hls: true, Joined: true));
    }

    [Fact]
    public async Task Fragmented_video_and_its_audio_playlist_are_paired_by_segment_number_and_joined()
    {
        var remuxer = new PairingRemuxer(Segment(0, 30));

        var input = await Resolver(FragmentedChannel(AudioRendition), remuxer).ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput(
            "https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1",
            "https://stitcher.example.com/channel/abc/audio/en.m3u8?jwt=t1",
            Hls: true,
            Joined: true));
        var (video, audio) = remuxer.Calls.Single();
        video.Initialization.Should().Equal((byte)1, (byte)2, (byte)3);
        video.Data.Should().Equal((byte)4, (byte)5, (byte)6);
        audio.Should().NotBeNull();
        audio?.Initialization.Should().Equal((byte)7, (byte)8);
        audio?.Data.Should().Equal((byte)9);
    }

    [Fact]
    public async Task An_undated_audio_playlist_numbered_unlike_the_video_keeps_two_inputs()
    {
        var remuxer = new PairingRemuxer(Segment(0, 30));

        var input = await Resolver(FragmentedChannel(AudioRendition.Replace("SEQUENCE:20", "SEQUENCE:900", StringComparison.Ordinal)), remuxer)
            .ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Joined.Should().BeFalse();
        input.AudioUrl.Should().NotBeNull();
        remuxer.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_pair_whose_sound_and_picture_start_seconds_apart_keeps_two_inputs()
    {
        var remuxer = new PairingRemuxer(Segment(0, 30, audioLead: 5 * TransportStreamJoiner.ClockRate));

        var input = await Resolver(FragmentedChannel(AudioRendition), remuxer).ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Joined.Should().BeFalse();
    }

    [Fact]
    public async Task A_segment_that_cannot_be_read_leaves_the_stream_to_ffmpeg()
    {
        var stub = new StubUpstream().On(Path("/live/news.m3u8"), Variant);

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("https://iptv.example.com/live/news.m3u8", Hls: true));
    }

    [Fact]
    public async Task A_stream_that_is_not_an_hls_playlist_is_never_fetched()
    {
        var stub = new StubUpstream().Fail(_ => true, new InvalidOperationException("A tuner or TS stream must not be opened just to look at it."));

        var input = await Resolver(stub).ResolveAsync(Upstream("http://192.168.1.50:5004/auto/v7.1"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("http://192.168.1.50:5004/auto/v7.1"));
        stub.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task A_playlist_that_cannot_be_read_is_given_to_ffmpeg_as_it_was()
    {
        var stub = new StubUpstream().On(_ => true, string.Empty, status: HttpStatusCode.Forbidden);

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("https://iptv.example.com/live/news.m3u8", Hls: true));
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_leaves_the_address_as_it_was()
    {
        var stub = new StubUpstream().Fail(_ => true, new HttpRequestException("connection refused"));

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput("https://iptv.example.com/live/news.m3u8", Hls: true));
    }

    [Theory]
    [InlineData("https://jmp2.uk/plu-64f8a949f5b5e4000862467c.m3u8", true)]
    [InlineData("http://provider.example.com:8080/live/u/p/1001.M3U8?token=x", true)]
    [InlineData("http://provider.example.com:8080/live/u/p/1001.ts", false)]
    [InlineData("http://192.168.1.50:5004/auto/v7.1", false)]
    [InlineData("rtmp://example.com/live/stream.m3u8", false)]
    public void Only_an_hls_playlist_address_is_looked_at(string url, bool looked)
    {
        LiveInputResolver.IsHlsAddress(url).Should().Be(looked);
    }

    private const string MasterWithSubtitles = """
        #EXTM3U
        #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="subs",NAME="English",LANGUAGE="en",URI="subs/en.m3u8?jwt=t1"
        #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",DEFAULT=YES,URI="audio/en.m3u8?jwt=t1"
        #EXT-X-STREAM-INF:BANDWIDTH=3321280,AUDIO="audio",SUBTITLES="subs"
        3321280/playlist.m3u8?jwt=t1
        """;

    [Fact]
    public async Task A_joined_channel_keeps_its_subtitle_playlist_so_the_feed_can_carry_it()
    {
        var stub = new StubUpstream()
            .On(Path("/master.m3u8"), MasterWithSubtitles)
            .On(Path("/3321280/playlist.m3u8"), Variant)
            .OnBytes(Path("/seg_8.ts"), Segment(0, 30), "video/mp2t");

        var input = await Resolver(stub).ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Joined.Should().BeTrue();
        input.Subtitles.Should().Be(new LiveSubtitles("https://stitcher.example.com/channel/abc/subs/en.m3u8?jwt=t1", "English", "en"));
    }

    [Fact]
    public async Task A_channel_ffmpeg_reads_itself_gets_no_subtitles_because_nothing_could_time_them()
    {
        var stub = new StubUpstream()
            .On(Path("/master.m3u8"), MasterWithSubtitles)
            .On(Path("/3321280/playlist.m3u8"), Variant)
            .OnBytes(Path("/seg_8.ts"), Segment(0, 30, withAudio: false), "video/mp2t");

        var input = await Resolver(stub).ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Joined.Should().BeFalse();
        input.Subtitles.Should().BeNull();
    }

    private static string Dated(string date, long firstSequence, string prefix) => $"""
        #EXTM3U
        #EXT-X-TARGETDURATION:5
        #EXT-X-MEDIA-SEQUENCE:{firstSequence}
        #EXT-X-PROGRAM-DATE-TIME:{date}
        #EXTINF:5,
        {prefix}{firstSequence}.ts
        #EXTINF:5,
        {prefix}{firstSequence + 1}.ts
        #EXTINF:5,
        {prefix}{firstSequence + 2}.ts
        #EXTINF:5,
        {prefix}{firstSequence + 3}.ts
        """;

    [Fact]
    public async Task Video_segments_without_audio_are_paired_with_the_audio_segment_of_their_date_however_it_is_numbered()
    {
        var remuxer = new PairingRemuxer(Segment(0, 30));
        var stub = new StubUpstream()
            .On(Path("/master.m3u8"), MasterWithSubtitles)
            .On(Path("/3321280/playlist.m3u8"), Dated("2026-12-04T00:09:38.899Z", 7, "seg_"))
            .On(Path("/audio/en.m3u8"), Dated("2026-12-04T00:09:38.891Z", 8, "a_"))
            .OnBytes(Path("/seg_8.ts"), Segment(0, 30, withAudio: false), "video/mp2t")
            .OnBytes(Path("/audio/a_8.ts"), [8], "video/mp2t")
            .OnBytes(Path("/audio/a_9.ts"), [9], "video/mp2t");

        var input = await Resolver(stub, remuxer).ResolveAsync(Upstream("https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1"), TestContext.Current.CancellationToken);

        input.Should().Be(new LiveInput(
            "https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1",
            "https://stitcher.example.com/channel/abc/audio/en.m3u8?jwt=t1",
            Hls: true,
            Joined: true,
            new LiveSubtitles("https://stitcher.example.com/channel/abc/subs/en.m3u8?jwt=t1", "English", "en")));
        remuxer.Calls.Single().Audio?.Data.Should().Equal((byte)9);
    }
}
