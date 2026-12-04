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

    private static string Rendition(long firstSequence, string extension, double adLength) => $"""
        #EXTM3U
        #EXT-X-TARGETDURATION:5
        #EXT-X-DISCONTINUITY-SEQUENCE:64
        #EXT-X-MEDIA-SEQUENCE:{firstSequence}
        #EXT-X-PROGRAM-DATE-TIME:2026-12-04T00:09:38.899Z
        #EXTINF:5,
        ad/1.{extension}
        #EXTINF:5,
        ad/2.{extension}
        #EXT-X-DISCONTINUITY
        #EXT-X-PROGRAM-DATE-TIME:2026-12-04T00:09:49.233Z
        #EXTINF:{adLength.ToString(System.Globalization.CultureInfo.InvariantCulture)},
        show/1.{extension}
        #EXTINF:5,
        show/2.{extension}
        #EXTINF:5,
        show/3.{extension}
        """;

    [Fact]
    public void Each_segment_starts_at_the_date_given_for_it_or_at_the_end_of_the_one_before()
    {
        var playlist = HlsMediaPlaylist.Parse(Rendition(1826, "ts", 0.767), Address);

        playlist.Segments.Select(segment => segment.ProgramDateTime).Should().Equal(
            DateTimeOffset.Parse("2026-12-04T00:09:38.899Z", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse("2026-12-04T00:09:43.899Z", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse("2026-12-04T00:09:49.233Z", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse("2026-12-04T00:09:50.000Z", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse("2026-12-04T00:09:55.000Z", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_break_without_a_date_leaves_its_segments_undated_until_the_next_date()
    {
        var playlist = HlsMediaPlaylist.Parse("#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXT-X-PROGRAM-DATE-TIME:2026-12-04T00:00:00+00:00\n#EXTINF:6,\na.ts\n#EXT-X-DISCONTINUITY\n#EXTINF:6,\nb.ts\n#EXTINF:6,\nc.ts\n#EXT-X-PROGRAM-DATE-TIME:2026-12-04T01:00:00+00:00\n#EXTINF:6,\nd.ts\n", Address);

        playlist.Segments.Select(segment => segment.ProgramDateTime?.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture)).Should().Equal("00:00:00", null, null, "01:00:00");
    }

    [Fact]
    public void Renditions_numbered_apart_are_paired_by_their_dates()
    {
        var video = HlsMediaPlaylist.Parse(Rendition(1826, "ts", 0.767), Address);
        var audio = HlsMediaPlaylist.Parse(Rendition(1827, "aac.ts", 0.789).Replace("38.899Z", "38.891Z", StringComparison.Ordinal).Replace("49.233Z", "49.227Z", StringComparison.Ordinal), Address);
        var subtitles = HlsMediaPlaylist.Parse(Rendition(1825, "vtt", 0.767), Address);

        video.Segments.Select(segment => audio.Beside(segment)?.Sequence).Should().Equal(1827, 1828, 1829, 1830, 1831);
        video.Segments.Select(segment => subtitles.Beside(segment)?.Sequence).Should().Equal(1825, 1826, 1827, 1828, 1829);
        video.Segments.Select(segment => audio.Beside(segment)?.Address.AbsolutePath.Split('/')[^2]).Should().Equal("ad", "ad", "show", "show", "show");
    }

    [Fact]
    public void A_dated_segment_has_no_partner_until_one_is_listed_within_half_its_length()
    {
        var video = HlsMediaPlaylist.Parse(Rendition(1826, "ts", 0.767), Address);
        var audio = HlsMediaPlaylist.Parse(Rendition(1827, "aac.ts", 0.789), Address);
        var behind = HlsMediaPlaylist.Parse(Rendition(1827, "aac.ts", 0.789).Replace("38.899Z", "36.399Z", StringComparison.Ordinal).Replace("49.233Z", "51.733Z", StringComparison.Ordinal), Address);
        var next = new HlsSegment(1831, new Uri(Address, "show/4.ts"), 5, false, null, null, DateTimeOffset.Parse("2026-12-04T00:10:00Z", System.Globalization.CultureInfo.InvariantCulture));

        audio.Beside(next).Should().BeNull("the audio playlist does not list it yet");
        audio.ListsBeyond(next).Should().BeFalse("its audio may still be listed");
        audio.ListsBeyond(video.Segments[0]).Should().BeTrue();
        behind.Beside(video.Segments[0]).Should().BeNull("2.5 s apart is no closer to this segment than to the next");
    }

    [Fact]
    public void Undated_renditions_are_paired_by_segment_number()
    {
        var video = HlsMediaPlaylist.Parse(Stitched, Address);
        var undated = HlsMediaPlaylist.Parse(Stitched.Replace("4953", "4954", StringComparison.Ordinal), Address);
        var dated = HlsMediaPlaylist.Parse(Rendition(4953, "ts", 0.767), Address);

        video.Segments.Select(segment => undated.Beside(segment)?.Sequence).Should().Equal(null, 4954, 4955, 4956);
        undated.ListsBeyond(video.Segments[0]).Should().BeTrue();
        undated.ListsBeyond(video.Segments[^1] with { Sequence = 4957 }).Should().BeFalse();
        dated.Beside(video.Segments[1])?.Sequence.Should().Be(4954, "a video segment without a date is paired by number");
    }
}
