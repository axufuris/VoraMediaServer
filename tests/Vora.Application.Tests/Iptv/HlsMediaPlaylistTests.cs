using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class HlsMediaPlaylistTests
{
    private static readonly Uri Address = new("https://stitcher.example.com/channel/abc/3321280/playlist.m3u8?jwt=t1");

    private const string Stitched = """
        #EXTM3U
        #EXT-X-VERSION:5
        #EXT-X-TARGETDURATION:5
        #EXT-X-DISCONTINUITY-SEQUENCE:230
        #EXT-X-MEDIA-SEQUENCE:4953
        #EXT-X-KEY:METHOD=AES-128,URI="https://keys.example.com/clip/1.key"
        #EXTINF:5,
        https://cdn.example.com/clip/1/seg_0.ts
        #EXTINF:4.933,
        https://cdn.example.com/clip/1/seg_1.ts
        #EXT-X-DISCONTINUITY
        #EXT-X-KEY:METHOD=AES-128,URI="key/2.key",IV=0x000000000000000000000000000000AB
        #EXTINF:3,
        clip2/seg_0.ts?token=x
        #EXT-X-DISCONTINUITY
        #EXT-X-KEY:METHOD=NONE
        #EXTINF:5.0,
        content/seg_9.ts
        """;

    [Fact]
    public void A_stitched_playlist_lists_each_segment_with_its_number_discontinuity_and_key()
    {
        var playlist = HlsMediaPlaylist.Parse(Stitched, Address);

        playlist.Joinable.Should().BeTrue();
        playlist.Ended.Should().BeFalse();
        playlist.TargetDuration.Should().Be(5);
        playlist.Segments.Select(segment => segment.Sequence).Should().Equal(4953, 4954, 4955, 4956);
        playlist.Segments.Select(segment => segment.Discontinuity).Should().Equal(false, false, true, true);
        playlist.Segments.Select(segment => segment.Duration).Should().Equal(5, 4.933, 3, 5);
        playlist.Segments[2].Address.Should().Be(new Uri("https://stitcher.example.com/channel/abc/3321280/clip2/seg_0.ts?token=x"));

        playlist.Segments[0].Key.Should().NotBeNull();
        playlist.Segments[0].Key?.Address.Should().Be(new Uri("https://keys.example.com/clip/1.key"));
        playlist.Segments[0].Key?.InitializationVector.Should().BeNull("the segment number is the IV");
        playlist.Segments[2].Key?.Address.Should().Be(new Uri("https://stitcher.example.com/channel/abc/3321280/key/2.key"));
        playlist.Segments[2].Key?.InitializationVector.Should().Equal(new byte[15].Append((byte)0xAB));
        playlist.Segments[3].Key.Should().BeNull();
    }

    [Theory]
    [InlineData("#EXT-X-MAP:URI=\"init.mp4\",BYTERANGE=\"720@0\"")]
    [InlineData("#EXT-X-BYTERANGE:1000@0")]
    [InlineData("#EXT-X-KEY:METHOD=SAMPLE-AES,URI=\"k.key\"")]
    public void A_playlist_whose_segments_cannot_be_read_whole_says_so(string tag)
    {
        var playlist = HlsMediaPlaylist.Parse($"#EXTM3U\n#EXT-X-TARGETDURATION:6\n{tag}\n#EXTINF:6,\nseg.ts\n", Address);

        playlist.Joinable.Should().BeFalse();
    }

    [Fact]
    public void A_fragmented_mp4_playlist_gives_each_segment_its_init_section()
    {
        var playlist = HlsMediaPlaylist.Parse("#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXT-X-MAP:URI=\"../init_1.mp4\"\n#EXTINF:6,\nseg_1.m4s\n#EXT-X-DISCONTINUITY\n#EXT-X-MAP:URI=\"init_2.mp4\"\n#EXTINF:6,\nseg_2.m4s\n", Address);

        playlist.Joinable.Should().BeTrue();
        playlist.Segments.Select(segment => segment.Initialization).Should().Equal(
            new Uri("https://stitcher.example.com/channel/abc/init_1.mp4"),
            new Uri("https://stitcher.example.com/channel/abc/3321280/init_2.mp4"));
    }

    [Fact]
    public void An_empty_playlist_cannot_be_joined()
    {
        HlsMediaPlaylist.Parse("#EXTM3U\n#EXT-X-TARGETDURATION:6\n", Address).Joinable.Should().BeFalse();
    }

    [Fact]
    public void A_live_playlist_starts_three_segments_from_its_end_and_a_finished_one_at_its_start()
    {
        var live = HlsMediaPlaylist.Parse(Stitched, Address);
        var finished = HlsMediaPlaylist.Parse(Stitched + "\n#EXT-X-ENDLIST\n", Address);

        live.LiveStartIndex(HlsLiveFeed.SegmentsBehindLive).Should().Be(1);
        finished.Ended.Should().BeTrue();
        finished.LiveStartIndex(HlsLiveFeed.SegmentsBehindLive).Should().Be(0);
    }
}
