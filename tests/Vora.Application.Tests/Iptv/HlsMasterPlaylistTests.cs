using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class HlsMasterPlaylistTests
{
    private static readonly Uri Address = new("https://cdn.example.com/stitch/hls/channel/abc/master.m3u8?sid=s1&jwt=t1");

    private const string StitchedMaster = """
        #EXTM3U
        #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="subs",NAME="English",DEFAULT=NO,FORCED=NO,URI="subtitle/subs/en/playlist.m3u8?sid=s1&jwt=t1",LANGUAGE="en"
        #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="audio",LANGUAGE="en",NAME="English [Original]",AUTOSELECT=YES,DEFAULT=YES,CHANNELS="2",URI="audio/audio/English/audio.m3u8?sid=s1&jwt=t1"
        #EXT-X-STREAM-INF:PROGRAM-ID=1,BANDWIDTH=1042180,SUBTITLES="subs",AUDIO="audio"
        1042180/playlist.m3u8?sid=s1&jwt=t1
        #EXT-X-STREAM-INF:PROGRAM-ID=1,BANDWIDTH=3321280,SUBTITLES="subs",AUDIO="audio"
        3321280/playlist.m3u8?sid=s1&jwt=t1
        #EXT-X-STREAM-INF:PROGRAM-ID=1,BANDWIDTH=640930,SUBTITLES="subs",AUDIO="audio"
        640930/playlist.m3u8?sid=s1&jwt=t1
        """;

    [Fact]
    public void A_master_whose_variants_take_their_audio_from_an_audio_playlist_is_read_as_the_best_video_and_that_audio()
    {
        var input = HlsMasterPlaylist.SeparateAudio(StitchedMaster, Address);

        input.Should().Be(new LiveInput(
            "https://cdn.example.com/stitch/hls/channel/abc/3321280/playlist.m3u8?sid=s1&jwt=t1",
            "https://cdn.example.com/stitch/hls/channel/abc/audio/audio/English/audio.m3u8?sid=s1&jwt=t1",
            Hls: true));
    }

    [Fact]
    public void The_default_audio_of_the_group_is_preferred_over_the_first()
    {
        const string master = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aac",NAME="Spanish",DEFAULT=NO,URI="es.m3u8"
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aac",NAME="English",DEFAULT=YES,URI="en.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=2000000,CODECS="avc1.64001f,mp4a.40.2",RESOLUTION=1280x720,AUDIO="aac"
            https://video.example.com/720.m3u8
            """;

        var input = HlsMasterPlaylist.SeparateAudio(master, Address);

        input.Should().Be(new LiveInput("https://video.example.com/720.m3u8", "https://cdn.example.com/stitch/hls/channel/abc/en.m3u8", Hls: true));
    }

    [Fact]
    public void A_master_with_its_audio_inside_the_variants_stays_one_input()
    {
        const string master = """
            #EXTM3U
            #EXT-X-STREAM-INF:BANDWIDTH=2000000,CODECS="avc1.64001f,mp4a.40.2",RESOLUTION=1280x720
            720.m3u8
            #EXT-X-STREAM-INF:BANDWIDTH=800000,CODECS="avc1.64001e,mp4a.40.2",RESOLUTION=640x360
            360.m3u8
            """;

        HlsMasterPlaylist.SeparateAudio(master, Address).Should().BeNull();
    }

    [Fact]
    public void An_audio_group_without_playlists_of_its_own_stays_one_input()
    {
        const string master = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID="aac",NAME="English",DEFAULT=YES
            #EXT-X-STREAM-INF:BANDWIDTH=2000000,AUDIO="aac"
            720.m3u8
            """;

        HlsMasterPlaylist.SeparateAudio(master, Address).Should().BeNull();
    }

    [Fact]
    public void A_media_playlist_stays_one_input()
    {
        const string media = """
            #EXTM3U
            #EXT-X-VERSION:3
            #EXT-X-TARGETDURATION:5
            #EXT-X-MEDIA-SEQUENCE:117
            #EXTINF:5.000000,
            hls_2400-00117.ts
            """;

        HlsMasterPlaylist.SeparateAudio(media, Address).Should().BeNull();
    }

    [Fact]
    public void Windows_line_endings_are_read_the_same()
    {
        var input = HlsMasterPlaylist.SeparateAudio(StitchedMaster.Replace("\n", "\r\n"), Address);

        input?.AudioUrl.Should().EndWith("audio/audio/English/audio.m3u8?sid=s1&jwt=t1");
    }

    [Fact]
    public void The_subtitle_playlist_of_the_chosen_variant_comes_with_its_name_and_language()
    {
        var choice = HlsMasterPlaylist.Choose(StitchedMaster, Address);

        choice!.Subtitles.Should().Be(new LiveSubtitles("https://cdn.example.com/stitch/hls/channel/abc/subtitle/subs/en/playlist.m3u8?sid=s1&jwt=t1", "English", "en"));
    }

    [Fact]
    public void Forced_subtitles_are_passed_over_and_the_default_of_a_group_is_preferred()
    {
        const string master = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="s",NAME="Forced",FORCED=YES,DEFAULT=YES,URI="forced.m3u8",LANGUAGE="en"
            #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="s",NAME="Spanish",URI="es.m3u8",LANGUAGE="es"
            #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="s",NAME="English",DEFAULT=YES,URI="en.m3u8",LANGUAGE="en"
            #EXT-X-STREAM-INF:BANDWIDTH=2000000,SUBTITLES="s"
            video.m3u8
            """;

        HlsMasterPlaylist.Choose(master, Address)!.Subtitles!.Name.Should().Be("English");
    }

    [Fact]
    public void A_variant_without_a_subtitle_group_brings_no_subtitles()
    {
        const string master = """
            #EXTM3U
            #EXT-X-MEDIA:TYPE=SUBTITLES,GROUP-ID="s",NAME="English",URI="en.m3u8"
            #EXT-X-STREAM-INF:BANDWIDTH=2000000
            video.m3u8
            """;

        HlsMasterPlaylist.Choose(master, Address)!.Subtitles.Should().BeNull();
    }

}
