using System.Text.Json;
using Vora.Application.Analysis.Results;
using Vora.Infrastructure.Analysis;

namespace Vora.Infrastructure.Tests;

public class SampleEntryTagTests
{
    private static string? Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return SampleEntryTag.Read(document.RootElement);
    }

    [Theory]
    [InlineData("""{ "codec_name": "hevc", "codec_tag_string": "hev1" }""", "hev1")]
    [InlineData("""{ "codec_name": "hevc", "codec_tag_string": "hvc1" }""", "hvc1")]
    [InlineData("""{ "codec_name": "hevc", "codec_tag_string": "dvhe" }""", "dvhe")]
    [InlineData("""{ "codec_name": "h264", "codec_tag_string": "avc1" }""", "avc1")]
    public void Reads_the_sample_entry_the_container_marks_the_track_with(string json, string expected)
    {
        Read(json).Should().Be(expected);
    }

    [Theory]
    [InlineData("""{ "codec_name": "hevc", "codec_tag_string": "[0][0][0][0]" }""")]
    [InlineData("""{ "codec_name": "hevc", "codec_tag_string": "" }""")]
    [InlineData("""{ "codec_name": "hevc", "codec_tag_string": 0 }""")]
    [InlineData("""{ "codec_name": "hevc" }""")]
    public void A_track_with_no_mark_reads_as_none(string json)
    {
        Read(json).Should().BeNull();
    }

    [Fact]
    public void The_play_time_probe_carries_the_mark_of_each_video_stream()
    {
        var json = """
            {
                "streams": [
                    { "index": 0, "codec_type": "video", "codec_name": "hevc", "codec_tag_string": "hev1", "width": 1920, "height": 1080, "avg_frame_rate": "24000/1001" },
                    { "index": 2, "codec_type": "video", "codec_name": "hevc", "codec_tag_string": "[0][0][0][0]", "width": 1280, "height": 720, "avg_frame_rate": "25/1" }
                ]
            }
            """;

        FFmpegAnalyzerService.ReadVideoStreams(json).Should().Equal(
            new VideoStreamFacts(0, 1920, 1080, 23.976, null, CodecTag: "hev1", Rotation: 0),
            new VideoStreamFacts(2, 1280, 720, 25, null, Rotation: 0));
    }
}
