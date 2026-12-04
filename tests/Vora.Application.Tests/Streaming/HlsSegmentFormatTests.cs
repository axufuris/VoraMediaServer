using FluentAssertions;
using Vora.Application.Streaming;
using Vora.Domain.Enums;
using Xunit;

namespace Vora.Application.Tests.Streaming;

public class HlsSegmentFormatTests
{
    [Theory]
    [InlineData("iPhone")]
    [InlineData("iPad")]
    [InlineData("Mac")]
    [InlineData("Apple TV")]
    [InlineData("apple tv")]
    public void Apple_players_take_HEVC_in_fragmented_MP4(string deviceType)
    {
        HlsSegmentFormat.UsesFragmentedMp4(deviceType, VideoCodec.Hevc).Should().BeTrue();
    }

    [Theory]
    [InlineData("iPhone")]
    [InlineData("Apple TV")]
    public void Apple_players_keep_MPEG_TS_for_H264(string deviceType)
    {
        HlsSegmentFormat.UsesFragmentedMp4(deviceType, VideoCodec.H264).Should().BeFalse();
    }

    [Theory]
    [InlineData("Browser")]
    [InlineData("Android")]
    [InlineData("Fire TV")]
    [InlineData("Roku")]
    [InlineData("")]
    [InlineData(null)]
    public void Other_players_keep_MPEG_TS_for_HEVC(string? deviceType)
    {
        HlsSegmentFormat.UsesFragmentedMp4(deviceType, VideoCodec.Hevc).Should().BeFalse();
    }

    [Fact]
    public void The_init_segment_name_round_trips()
    {
        var id = Guid.NewGuid();

        FragmentedMp4Segments.IsInitFileName(FragmentedMp4Segments.InitFileName(id), out var parsed).Should().BeTrue();
        parsed.Should().Be(id);
        FragmentedMp4Segments.IsInitFileName($"{id}_3.m4s", out _).Should().BeFalse();
    }

    [Fact]
    public void Packaging_tags_the_video_hvc1_and_keeps_the_original_timestamps()
    {
        var arguments = FragmentedMp4Segments.Arguments("/t/in.ts", "/t/work", audioIsAac: false);

        arguments.Should().ContainInOrder("-tag:v", "hvc1");
        arguments.Should().Contain("-copyts");
        arguments.Should().ContainInOrder("-hls_segment_type", "fmp4");
        arguments.Should().Contain("movflags=+frag_discont+skip_sidx");
        arguments.Should().NotContain("aac_adtstoasc");
    }

    [Fact]
    public void Packaging_AAC_unwraps_the_ADTS_framing()
    {
        FragmentedMp4Segments.Arguments("/t/in.ts", "/t/work", audioIsAac: true).Should().ContainInOrder("-bsf:a", "aac_adtstoasc");
    }
}
