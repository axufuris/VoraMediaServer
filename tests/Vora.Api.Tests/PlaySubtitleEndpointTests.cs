using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using Vora.Api.Tests.Infra;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;

namespace Vora.Api.Tests;

public sealed class PlaySubtitleEndpointTests : IClassFixture<VoraApiTestFactory>, IDisposable
{
    private readonly VoraApiTestFactory _factory;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-play-subtitle-" + Guid.NewGuid().ToString("N"));
    private readonly string _movie;
    private readonly string _vtt;
    private readonly IStreamRepository _sessions = Substitute.For<IStreamRepository>();
    private readonly ISubtitleExtractionService _extractor = Substitute.For<ISubtitleExtractionService>();

    public PlaySubtitleEndpointTests(VoraApiTestFactory factory)
    {
        _factory = factory;
        Directory.CreateDirectory(_root);
        _movie = Path.Combine(_root, "Arrival.mkv");
        File.WriteAllBytes(_movie, new byte[64]);
        _vtt = Path.Combine(_root, "Arrival.vtt");
        File.WriteAllText(_vtt, "WEBVTT\n\n00:00:01.000 --> 00:00:02.000\nHello\n");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private (HttpClient Client, IStreamingTokenSigner Signer) Host()
    {
        var factory = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IStreamRepository>();
            services.AddSingleton(_sessions);
            services.RemoveAll<ISubtitleExtractionService>();
            services.AddSingleton(_extractor);
        }));
        return (factory.CreateClient(), factory.Services.GetRequiredService<IStreamingTokenSigner>());
    }

    private (Guid SessionId, Guid TrackId) SessionWithSubtitle(string codec)
    {
        var sessionId = Guid.NewGuid();
        var track = new MediaSubtitleTrack { Codec = codec, StreamIndex = 2, Language = "eng" };
        var part = new MediaPart { FilePath = _movie };
        part.SubtitleTracks.Add(track);
        _sessions.GetSessionAsync(sessionId).Returns(new StreamSession { Id = sessionId, MediaItemId = Guid.NewGuid(), Strategy = "DirectPlay" });
        _sessions.GetMediaPartForSessionAsync(sessionId).Returns(part);
        _extractor.GetOrExtractWebVttAsync(Arg.Any<SubtitleSource>(), Arg.Any<string>(), part.Id, track.Id, Arg.Any<CancellationToken>()).Returns(_vtt);
        return (sessionId, track.Id);
    }

    private static string Url(Guid sessionId, Guid trackId, string? token) =>
        $"/api/streaming/play/{sessionId}/subtitle/{trackId}.vtt" + (token == null ? "" : $"?t={token}");

    private static string PlayToken(IStreamingTokenSigner signer, Guid sessionId) =>
        signer.Sign(StreamManager.PlayTokenScope, sessionId.ToString(), TimeSpan.FromMinutes(5));

    [Fact]
    public async Task The_streams_own_play_token_gets_its_text_subtitle_without_signing_in_and_any_page_may_read_it()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (client, signer) = Host();
        var (sessionId, trackId) = SessionWithSubtitle("subrip");

        var response = await client.GetAsync(Url(sessionId, trackId, PlayToken(signer, sessionId)), cancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentType?.MediaType.Should().Be("text/vtt");
        response.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("*");
        (await response.Content.ReadAsStringAsync(cancellationToken)).Should().StartWith("WEBVTT");
    }

    [Fact]
    public async Task Without_a_token_nothing_is_served()
    {
        var (client, _) = Host();
        var (sessionId, trackId) = SessionWithSubtitle("subrip");

        var response = await client.GetAsync(Url(sessionId, trackId, null), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        response.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
    }

    [Fact]
    public async Task Another_streams_play_token_is_refused()
    {
        var (client, signer) = Host();
        var (sessionId, trackId) = SessionWithSubtitle("subrip");

        var response = await client.GetAsync(Url(sessionId, trackId, PlayToken(signer, Guid.NewGuid())), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_token_of_another_kind_for_the_same_stream_is_refused()
    {
        var (client, signer) = Host();
        var (sessionId, trackId) = SessionWithSubtitle("subrip");
        var hlsToken = signer.Sign(StreamManager.HlsTokenScope, sessionId.ToString(), TimeSpan.FromMinutes(5));

        var response = await client.GetAsync(Url(sessionId, trackId, hlsToken), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_track_of_another_file_is_not_served()
    {
        var (client, signer) = Host();
        var (sessionId, _) = SessionWithSubtitle("subrip");

        var response = await client.GetAsync(Url(sessionId, Guid.NewGuid(), PlayToken(signer, sessionId)), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task An_image_subtitle_is_not_served()
    {
        var (client, signer) = Host();
        var (sessionId, trackId) = SessionWithSubtitle("hdmv_pgs_subtitle");

        var response = await client.GetAsync(Url(sessionId, trackId, PlayToken(signer, sessionId)), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task The_signed_in_route_still_refuses_an_anonymous_request_with_a_play_token()
    {
        var (client, signer) = Host();
        var (sessionId, trackId) = SessionWithSubtitle("subrip");

        var response = await client.GetAsync(
            $"/api/streaming/sessions/{sessionId}/subtitle/{trackId}.vtt?t={PlayToken(signer, sessionId)}", TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
