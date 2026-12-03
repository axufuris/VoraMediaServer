using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public sealed class LiveMasterPlaylistTests
{
    [Fact]
    public void A_channel_with_broadcast_captions_declares_them_as_cc1_on_its_one_variant()
    {
        var master = LiveMasterPlaylist.Build("index.m3u8", 6_000_000, closedCaptions: true);

        master.Should().Be(
            "#EXTM3U\n" +
            "#EXT-X-VERSION:3\n" +
            "#EXT-X-MEDIA:TYPE=CLOSED-CAPTIONS,GROUP-ID=\"cc\",NAME=\"Closed captions\",INSTREAM-ID=\"CC1\",DEFAULT=NO,AUTOSELECT=YES\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=6000000,CLOSED-CAPTIONS=\"cc\"\n" +
            "index.m3u8\n");
    }

    [Fact]
    public void A_channel_without_captions_says_none_so_players_do_not_offer_cc()
    {
        var master = LiveMasterPlaylist.Build("index.m3u8", 2_500_000, closedCaptions: false);

        master.Should().Be(
            "#EXTM3U\n" +
            "#EXT-X-VERSION:3\n" +
            "#EXT-X-STREAM-INF:BANDWIDTH=2500000,CLOSED-CAPTIONS=NONE\n" +
            "index.m3u8\n");
        master.Should().NotContain("TYPE=CLOSED-CAPTIONS");
    }

    [Fact]
    public void The_bandwidth_is_the_largest_segment_spread_over_the_segment_length()
    {
        LiveMasterPlaylist.Bandwidth([2_000_000, 3_000_000], 4).Should().Be(6_000_000);
        LiveMasterPlaylist.Bandwidth([1_000_001], 2).Should().Be(4_000_004);
    }

    [Fact]
    public void A_bandwidth_that_cannot_be_measured_still_gives_a_valid_variant()
    {
        LiveMasterPlaylist.Bandwidth([], 4).Should().Be(0);
        LiveMasterPlaylist.Build("index.m3u8", 0, closedCaptions: false).Should().Contain("BANDWIDTH=64000,");
    }
}
