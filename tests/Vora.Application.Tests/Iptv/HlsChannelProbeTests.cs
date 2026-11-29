using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class HlsChannelProbeTests
{
    private const string Address = "https://tv.example.com/live/channel.m3u8";

    private readonly List<TimeSpan> _waits = [];

    private HlsChannelProbe Probe(StubUpstream upstream) =>
        new(new HlsLiveFeed(upstream, IptvRequestPolicy.None, Substitute.For<ILiveSegmentRemuxer>(), NullLogger.Instance), (wait, _) =>
        {
            _waits.Add(wait);
            return Task.CompletedTask;
        });

    private static Func<Uri, bool> Path(string name) => uri => uri.AbsolutePath.EndsWith(name, StringComparison.Ordinal);

    private static string Media(long first, int count, string prefix = "seg", int target = 6, bool ended = false)
    {
        var playlist = new StringBuilder($"#EXTM3U\n#EXT-X-TARGETDURATION:{target}\n#EXT-X-MEDIA-SEQUENCE:{first}\n");
        for (var index = 0; index < count; index++) playlist.Append($"#EXTINF:{target},\n{prefix}_{first + index}.ts\n");
        if (ended) playlist.Append("#EXT-X-ENDLIST\n");
        return playlist.ToString();
    }

    [Fact]
    public async Task A_playlist_with_nothing_in_it_does_not_play()
    {
        var upstream = new StubUpstream().On(Path("/channel.m3u8"), "#EXTM3U\n#EXT-X-VERSION:3\n");

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.NoSegments);
    }

    [Fact]
    public async Task A_video_playlist_that_stopped_moving_while_its_audio_carries_on_is_stalled()
    {
        const string master = "#EXTM3U\n#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud\",NAME=\"English\",DEFAULT=YES,URI=\"audio.m3u8\"\n#EXT-X-STREAM-INF:BANDWIDTH=2000000,AUDIO=\"aud\"\nvideo.m3u8\n";
        var upstream = new StubUpstream()
            .On(Path("/channel.m3u8"), master)
            .On(Path("/video.m3u8"), Media(41243, 3, "v", target: 10))
            .OnEach(Path("/audio.m3u8"), Media(67942, 3, "a", target: 10), Media(67944, 3, "a", target: 10))
            .OnBytes(Path("/v_41245.ts"), [0x47], "video/mp2t");

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.Stalled);
        _waits.Should().Equal(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task A_live_playlist_that_moves_on_plays()
    {
        var upstream = new StubUpstream()
            .OnEach(Path("/channel.m3u8"), Media(100, 4), Media(101, 4))
            .OnBytes(Path("/seg_103.ts"), [0x47], "video/mp2t");

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.Healthy);
        _waits.Should().Equal(TimeSpan.FromSeconds(6));
    }

    [Fact]
    public async Task A_playlist_that_moves_only_by_the_second_look_still_plays()
    {
        var upstream = new StubUpstream()
            .OnEach(Path("/channel.m3u8"), Media(100, 4, target: 30), Media(100, 4, target: 30), Media(101, 4, target: 30))
            .OnBytes(Path("/seg_103.ts"), [0x47], "video/mp2t");

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.Healthy);
        _waits.Should().Equal(TimeSpan.FromSeconds(12), TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task A_finished_playlist_plays_without_waiting_for_it_to_move()
    {
        var upstream = new StubUpstream()
            .On(Path("/channel.m3u8"), Media(0, 3, ended: true))
            .OnBytes(Path("/seg_2.ts"), [0x47], "video/mp2t");

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.Healthy);
        _waits.Should().BeEmpty();
    }

    [Fact]
    public async Task A_playlist_whose_newest_segment_does_not_load_does_not_play()
    {
        var upstream = new StubUpstream().On(Path("/channel.m3u8"), Media(100, 4));

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.SegmentUnreachable);
    }

    [Fact]
    public async Task An_address_that_answers_with_a_web_page_is_unreachable()
    {
        var upstream = new StubUpstream().On(Path("/channel.m3u8"), "<html><body>Not here</body></html>", "text/html");

        (await Probe(upstream).ProbeAsync(Address, TestContext.Current.CancellationToken)).Should().Be(ChannelHealth.Unreachable);
    }
}
