using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;
using Vora.Domain.Entities.Iptv;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Tests.Iptv;

public class IptvHealthCheckServiceTests
{
    [Fact]
    public async Task An_hls_channel_whose_playlist_answers_but_holds_nothing_is_marked_unhealthy_and_a_plain_stream_that_answers_is_not()
    {
        var empty = new IptvChannel { ExternalChannelId = "ket", Name = "KET", StreamUrl = "https://tv.example.com/ket/playlist.m3u8" };
        var plain = new IptvChannel { ExternalChannelId = "news", Name = "News", StreamUrl = "https://tv.example.com/news.ts" };
        var playlist = new IptvPlaylist { Name = "Local", EnableHealthCheck = true, Channels = [empty, plain] };
        var repository = Substitute.For<IIptvRepository>();
        repository.GetPlaylistByIdAsync(playlist.Id).Returns(playlist);
        var upstream = new StubUpstream()
            .On(uri => uri.AbsolutePath == "/ket/playlist.m3u8", "#EXTM3U\n#EXT-X-VERSION:3\n")
            .OnBytes(uri => uri.AbsolutePath == "/news.ts", [0x47, 0x40], "video/mp2t");
        var service = new IptvHealthCheckService(
            repository, upstream, new IptvUpstreamResolver(new PlainSecretProtector()), Substitute.For<ILiveSegmentRemuxer>(),
            Substitute.For<ITaskProgressReporter>(), NullLogger<IptvHealthCheckService>.Instance);

        await service.CheckPlaylistAsync(playlist.Id, TestContext.Current.CancellationToken);

        var saved = repository.ReceivedCalls().Single(call => call.GetMethodInfo().Name == nameof(IIptvRepository.UpdateChannelHealthAsync)).GetArguments()[0];
        saved.Should().BeEquivalentTo(new Dictionary<Guid, bool> { [empty.Id] = false, [plain.Id] = true });
    }
}
