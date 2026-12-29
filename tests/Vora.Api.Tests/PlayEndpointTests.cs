using System.Buffers.Binary;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Streaming;

namespace Vora.Api.Tests;

public sealed class PlayEndpointTests : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private readonly VoraApiTestFactory _factory;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-play-" + Guid.NewGuid().ToString("N"));
    private readonly string _webRoot;
    private readonly string _movie;
    private readonly IStreamRepository _sessions = Substitute.For<IStreamRepository>();
    private readonly IStreamManager _streams = Substitute.For<IStreamManager>();
    private readonly ITranscodeService _transcoder = Substitute.For<ITranscodeService>();

    public PlayEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
        _webRoot = Path.Combine(_root, "wwwroot");
        Directory.CreateDirectory(_webRoot);
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><title>Vora</title>");
        _movie = Path.Combine(_root, "Arrival.mkv");
        File.WriteAllBytes(_movie, new byte[4321]);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private (HttpClient Client, IStreamingTokenSigner Signer) Host(bool followRedirects = true)
    {
        var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseWebRoot(_webRoot);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IStreamRepository>();
                services.AddSingleton(_sessions);
                services.RemoveAll<IStreamManager>();
                services.AddSingleton(_streams);
                services.RemoveAll<ITranscodeService>();
                services.AddSingleton(_transcoder);
            });
        });
        return (factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = followRedirects }), factory.Services.GetRequiredService<IStreamingTokenSigner>());
    }

    private Guid Session(string strategy, string? path = null)
    {
        var id = Guid.NewGuid();
        _sessions.GetSessionAsync(id).Returns(new StreamSession { Id = id, MediaItemId = Guid.NewGuid(), Strategy = strategy });
        _streams.GetPlayableFilePathAsync(id).Returns(path ?? _movie);
        return id;
    }

    private static string PlayUrl(IStreamingTokenSigner signer, Guid id) =>
        $"/api/streaming/play/{id}?t={signer.Sign(StreamManager.PlayTokenScope, id.ToString(), TimeSpan.FromMinutes(5))}";

    private static HttpRequestMessage Head(string url) => new(HttpMethod.Head, url);

    [Fact]
    public async Task A_head_on_a_direct_play_url_answers_with_the_files_headers_and_no_body()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host();
        var id = Session("DirectPlay");
        var token = signer.Sign(StreamManager.PlayTokenScope, id.ToString(), TimeSpan.FromMinutes(5));

        var response = await client.SendAsync(Head($"/api/streaming/play/{id}?t={token}"), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentLength.Should().Be(4321);
        response.Headers.AcceptRanges.Should().Contain("bytes");
        response.Content.Headers.ContentType?.MediaType.Should().Be("video/x-matroska");
        (await response.Content.ReadAsByteArrayAsync(cancellationToken)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_cast_receiver_on_another_origin_may_read_the_stream_but_not_without_its_token()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host();
        var id = Session("DirectPlay");

        var signed = await client.GetAsync(PlayUrl(signer, id), cancellationToken);
        var unsigned = await client.GetAsync($"/api/streaming/play/{id}", cancellationToken);

        signed.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("*");
        unsigned.StatusCode.Should().Be(HttpStatusCode.NotFound);
        unsigned.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task A_direct_play_get_names_the_files_type()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host();
        var id = Session("DirectPlay");

        var response = await client.GetAsync(PlayUrl(signer, id), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("video/x-matroska");
        (await response.Content.ReadAsByteArrayAsync(cancellationToken)).Length.Should().Be(4321);
    }

    [Fact]
    public async Task A_direct_play_range_of_a_symlinked_file_is_served_from_its_target()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "A symbolic link on Windows needs Developer Mode or an elevated process.");
        var cancellationToken = TestContext.Current.CancellationToken;
        var bytes = Enumerable.Range(0, 20_000).Select(i => (byte)(i % 251)).ToArray();
        var target = Path.Combine(_root, "Show S01E01.mp4.mkv");
        File.WriteAllBytes(target, bytes);
        var link = Path.Combine(_root, "Show - S01E01.mp4");
        File.CreateSymbolicLink(link, target);
        var (client, signer) = Host();
        var id = Session("DirectPlay", link);
        using var request = new HttpRequestMessage(HttpMethod.Get, PlayUrl(signer, id));
        request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(10_000, 10_999);

        var response = await client.SendAsync(request, cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        response.Content.Headers.ContentType?.MediaType.Should().Be("video/mp4");
        (await response.Content.ReadAsByteArrayAsync(cancellationToken)).Should().Equal(bytes.Skip(10_000).Take(1000));
    }

    [Fact]
    public async Task A_head_with_a_bad_token_is_not_found_as_a_get_is()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, _) = Host();
        var id = Session("DirectPlay");

        var head = await client.SendAsync(Head($"/api/streaming/play/{id}?t=not-a-token"), cancellationToken);
        var get = await client.GetAsync($"/api/streaming/play/{id}?t=not-a-token", cancellationToken);

        head.StatusCode.Should().Be(HttpStatusCode.NotFound);
        get.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_head_on_a_session_that_streams_through_hls_starts_nothing()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host();
        var id = Session("Transcode");
        var token = signer.Sign(StreamManager.PlayTokenScope, id.ToString(), TimeSpan.FromMinutes(5));

        var response = await client.SendAsync(Head($"/api/streaming/play/{id}?t={token}"), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.MethodNotAllowed);
        response.Content.Headers.Allow.Should().Equal("GET");
        await _transcoder.DidNotReceive().StartTranscodeSessionAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PlaybackDecisionVM>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("GET", "/api/no-such-route")]
    [InlineData("HEAD", "/api/no-such-route")]
    [InlineData("GET", "/hubs/NoSuchHub")]
    public async Task An_unknown_api_or_hub_path_is_not_found_instead_of_the_web_app(string method, string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, _) = Host();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.Should().NotBe("text/html");
    }

    [Fact]
    public async Task A_web_app_address_still_gets_the_web_app()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, _) = Host();

        var response = await client.GetAsync("/library/movies", cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/html");
    }

    [Fact]
    public async Task A_dolby_vision_stream_with_a_compatible_base_layer_is_redirected_to_its_media_playlist_without_a_master()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host(followRedirects: false);
        var (id, mediaItemId) = RemuxSession("DoVi/HDR10Plus");
        await File.WriteAllBytesAsync(Path.Combine(_root, $"{mediaItemId}_init.mp4"), HevcInit(), cancellationToken);
        _transcoder.PackagingOf(mediaItemId).Returns(new FragmentedMp4Packaging(new DolbyVisionConfiguration(8, 6, 1), "aac"));

        var response = await client.GetAsync(PlayUrl(signer, id), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location?.OriginalString.Should().StartWith("/api/streaming/hls/s/").And.EndWith($"/{mediaItemId}.m3u8");
    }

    [Fact]
    public async Task A_dolby_vision_stream_without_a_compatible_base_layer_gets_its_master_playlist_from_play_itself_naming_the_media_playlist_by_absolute_path()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host(followRedirects: false);
        var (id, mediaItemId) = RemuxSession("DoVi");
        await File.WriteAllBytesAsync(Path.Combine(_root, $"{mediaItemId}_init.mp4"), HevcInit(), cancellationToken);
        _transcoder.PackagingOf(mediaItemId).Returns(new FragmentedMp4Packaging(new DolbyVisionConfiguration(5, 6, 0), "aac"));

        var response = await client.GetAsync(PlayUrl(signer, id), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/vnd.apple.mpegurl");
        response.Headers.CacheControl?.NoStore.Should().BeTrue();
        var lines = (await response.Content.ReadAsStringAsync(cancellationToken)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        lines.Should().Contain(line => line.StartsWith("#EXT-X-STREAM-INF:") && line.Contains("CODECS=\"dvh1.05.06"));
        lines.Should().NotContain(line => line.Contains("SUPPLEMENTAL-CODECS"));
        lines[^1].Should().StartWith("/api/streaming/hls/s/").And.EndWith($"/{mediaItemId}.m3u8");
        File.Exists(Path.Combine(_root, $"{mediaItemId}_master.m3u8")).Should().BeFalse();
    }

    [Fact]
    public async Task A_stream_without_dolby_vision_is_still_redirected_to_its_media_playlist()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host(followRedirects: false);
        var (id, mediaItemId) = RemuxSession("HDR10");
        _transcoder.PackagingOf(mediaItemId).Returns(FragmentedMp4Packaging.Plain);

        var response = await client.GetAsync(PlayUrl(signer, id), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Redirect);
        response.Headers.Location?.OriginalString.Should().StartWith("/api/streaming/hls/s/").And.EndWith($"/{mediaItemId}.m3u8");
    }

    private (Guid Session, Guid MediaItem) RemuxSession(string outputHdrType)
    {
        var id = Guid.NewGuid();
        var mediaItemId = Guid.NewGuid();
        _sessions.GetSessionAsync(id).Returns(new StreamSession
        {
            Id = id,
            MediaItemId = mediaItemId,
            Strategy = "Remux",
            VideoStrategy = "DirectStream",
            AudioStrategy = "DirectStream",
            VideoCodec = "hevc",
            AudioCodec = "aac",
            Container = "hls",
            HdrType = outputHdrType,
            OutputHdrType = outputHdrType,
            BandwidthKbps = 23155
        });
        _sessions.GetSessionDeviceTypeAsync(id).Returns("iPhone");
        _streams.GetPlayableFilePathAsync(id).Returns(_movie);
        _transcoder.StartTranscodeSessionAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<PlaybackDecisionVM>(), Arg.Any<CancellationToken>())
            .Returns(Path.Combine(_root, $"{mediaItemId}.m3u8"));
        return (id, mediaItemId);
    }

    private static byte[] HevcInit()
    {
        var hvcC = new byte[23];
        hvcC[0] = 1;
        hvcC[1] = 0x02;
        BinaryPrimitives.WriteUInt32BigEndian(hvcC.AsSpan(2), 0x20000000);
        hvcC[6] = 0xB0;
        hvcC[12] = 153;
        var sampleEntry = Box("hvc1", [.. new byte[78], .. Box("hvcC", hvcC)]);
        var stsd = Box("stsd", [0, 0, 0, 0, 0, 0, 0, 1, .. sampleEntry]);
        var moov = Box("moov", [.. Box("mvhd", new byte[100]), .. Box("trak", [.. Box("tkhd", new byte[84]), .. Box("mdia", [.. Box("mdhd", new byte[24]), .. Box("minf", Box("stbl", stsd))])])]);
        return [.. Box("ftyp", Encoding.ASCII.GetBytes("iso5\0\0\0\u0001iso5iso6mp41")), .. moov];
    }

    private static byte[] Box(string type, byte[] payload)
    {
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }
}
