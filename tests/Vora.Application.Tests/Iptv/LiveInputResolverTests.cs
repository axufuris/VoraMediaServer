using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class LiveInputResolverTests
{
    private sealed class StubUpstream : HttpMessageHandler, IHttpClientFactory
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public StubUpstream(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        public List<string> Requested { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requested.Add(request.RequestUri?.AbsoluteUri ?? string.Empty);
            return Task.FromResult(_respond(request));
        }
    }

    private const string Master = """
        #EXTM3U
        #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",NAME="English",DEFAULT=YES,URI="audio/en.m3u8?jwt=t1"
        #EXT-X-STREAM-INF:BANDWIDTH=3321280,AUDIO="audio"
        3321280/playlist.m3u8?jwt=t1
        """;

    private static LiveInputResolver Resolver(StubUpstream upstream) => new(upstream, NullLogger<LiveInputResolver>.Instance);

    private static IptvUpstream Upstream(string url) => new(url, IptvRequestPolicy.None);

    [Fact]
    public async Task A_redirected_stitched_playlist_is_read_from_where_it_was_redirected_to()
    {
        var stub = new StubUpstream(request => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(Master),
            RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://stitcher.example.com/channel/abc/master.m3u8?jwt=t1")
        });

        var input = await Resolver(stub).ResolveAsync(Upstream("https://redirect.example.com/plu-abc.m3u8"));

        input.Should().Be(new LiveInput(
            "https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1",
            "https://stitcher.example.com/channel/abc/audio/en.m3u8?jwt=t1",
            Hls: true));
        stub.Requested.Should().Equal("https://redirect.example.com/plu-abc.m3u8");
    }

    [Fact]
    public async Task A_stream_that_is_not_an_hls_playlist_is_never_fetched()
    {
        var stub = new StubUpstream(_ => throw new InvalidOperationException("A tuner or TS stream must not be opened just to look at it."));

        var input = await Resolver(stub).ResolveAsync(Upstream("http://192.168.1.50:5004/auto/v7.1"));

        input.Should().Be(new LiveInput("http://192.168.1.50:5004/auto/v7.1"));
        stub.Requested.Should().BeEmpty();
    }

    [Fact]
    public async Task A_playlist_that_cannot_be_read_is_given_to_ffmpeg_as_it_was()
    {
        var stub = new StubUpstream(_ => new HttpResponseMessage(HttpStatusCode.Forbidden));

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"));

        input.Should().Be(new LiveInput("https://iptv.example.com/live/news.m3u8", Hls: true));
    }

    [Fact]
    public async Task A_provider_that_cannot_be_reached_leaves_the_address_as_it_was()
    {
        var stub = new StubUpstream(_ => throw new HttpRequestException("connection refused"));

        var input = await Resolver(stub).ResolveAsync(Upstream("https://iptv.example.com/live/news.m3u8"));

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
}
