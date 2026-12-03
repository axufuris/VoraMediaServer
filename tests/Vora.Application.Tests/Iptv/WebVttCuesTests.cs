using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public sealed class WebVttCuesTests
{
    private const long Second = TransportStreamJoiner.ClockRate;

    [Fact]
    public void A_segment_without_a_timestamp_map_is_on_the_stream_clock_as_pluto_sends_it()
    {
        const string pluto = """
            WEBVTT

            22:38:28.330 --> 22:38:30.733 position:10% line:63.33% size:80% align:start
            and we saw that

            cue-2
            22:38:31.834 --> 22:38:33.095 position:10% line:74% size:80% align:start
            Is there any way
            you could help?
            """;

        var cues = WebVttCues.ParseOnStreamClock(pluto);

        cues.Should().Equal(
            new LiveCaptionCue((22 * 3600 + 38 * 60 + 28) * Second + 330 * 90, (22 * 3600 + 38 * 60 + 30) * Second + 733 * 90, "position:10% line:63.33% size:80% align:start", "and we saw that"),
            new LiveCaptionCue((22 * 3600 + 38 * 60 + 31) * Second + 834 * 90, (22 * 3600 + 38 * 60 + 33) * Second + 95 * 90, "position:10% line:74% size:80% align:start", "Is there any way\nyou could help?"));
    }

    [Fact]
    public void A_timestamp_map_places_local_time_on_the_stream_clock()
    {
        const string mapped = "WEBVTT\nX-TIMESTAMP-MAP=LOCAL:00:00:02.000,MPEGTS:900000\n\n00:00:03.500 --> 00:00:05.000\nHello\n";

        var cues = WebVttCues.ParseOnStreamClock(mapped);

        cues.Should().Equal(new LiveCaptionCue(900_000 + 3 * Second / 2, 900_000 + 3 * Second, string.Empty, "Hello"));
    }

    [Fact]
    public void Notes_styles_regions_and_broken_cues_are_left_out()
    {
        const string text = "\uFEFFWEBVTT - captions\r\n\r\nNOTE made by a tool\r\n\r\nSTYLE\r\n::cue { color: yellow }\r\n\r\n01:02.500 --> 01:04.000\r\nShort form\r\n\r\n00:00:09.000 --> 00:00:08.000\r\nEnds before it starts\r\n\r\n00:00:aa.000 --> 00:00:01.000\r\nNot a time\r\n";

        var cues = WebVttCues.ParseOnStreamClock(text);

        cues.Should().Equal(new LiveCaptionCue(62 * Second + Second / 2, 64 * Second, string.Empty, "Short form"));
    }

    [Fact]
    public void Text_that_is_not_webvtt_reads_as_nothing()
    {
        WebVttCues.ParseOnStreamClock("<html>error</html>").Should().BeNull();
        WebVttCues.ParseOnStreamClock("WEBVTT\n").Should().BeEmpty();
    }

    [Fact]
    public void A_time_is_written_back_as_hours_minutes_seconds_and_milliseconds()
    {
        WebVttCues.Timestamp(0).Should().Be("00:00:00.000");
        WebVttCues.Timestamp(Second + 45 * 90).Should().Be("00:00:01.045");
        WebVttCues.Timestamp(26 * 3600 * Second + 61 * Second).Should().Be("26:01:01.000");
        WebVttCues.Timestamp(-5).Should().Be("00:00:00.000");
    }
}
