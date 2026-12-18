using FluentAssertions;
using Vora.Application.Iptv;
using Vora.Application.Streaming;
using Vora.Application.Streaming.ViewModels;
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
        arguments.Should().Contain("movflags=+frag_discont+skip_sidx:use_editlist=0:avoid_negative_ts=disabled");
        arguments.Should().NotContain("aac_adtstoasc");
    }

    [Fact]
    public void Packaging_AAC_unwraps_the_ADTS_framing()
    {
        FragmentedMp4Segments.Arguments("/t/in.ts", "/t/work", audioIsAac: true).Should().ContainInOrder("-bsf:a", "aac_adtstoasc");
    }

    [Theory]
    [InlineData("aac\n", "aac")]
    [InlineData("aac\n\naac\n", "aac")]
    [InlineData("\r\neac3\r\n", "eac3")]
    public void The_probed_audio_codec_is_the_first_line_whatever_the_ffprobe_version_prints(string output, string expected)
    {
        FragmentedMp4Segments.FirstLine(output).Should().Be(expected);
    }

    [Fact]
    public void No_probe_output_means_no_audio_codec()
    {
        FragmentedMp4Segments.FirstLine("\n").Should().BeNull();
    }

    [Fact]
    public void An_Apple_player_that_sent_no_limits_is_not_offered_HEVC_in_live_TV()
    {
        var limits = HlsSegmentFormat.LiveLimits(null, "iPhone");

        limits.VideoCodecs.Should().BeEquivalentTo("h264", "vp9", "av1");
    }

    [Fact]
    public void An_Apple_player_that_listed_HEVC_in_live_TV_has_it_taken_out_and_keeps_its_other_limits()
    {
        var sent = new LiveVideoLimits(["h264", "hevc"], 41, ["main", "high"], 1080);

        var limits = HlsSegmentFormat.LiveLimits(sent, "Apple TV");

        limits.VideoCodecs.Should().Equal("h264");
        limits.MaxH264Level.Should().Be(41);
        limits.H264Profiles.Should().Equal("main", "high");
        limits.MaxHeight.Should().Be(1080);
        LiveVideoDecision.Plays(new LiveVideoFormat("hevc", null, null, 1080, 30, false), limits).Should().BeFalse();
        LiveVideoDecision.Plays(new LiveVideoFormat("h264", "high", 40, 1080, 30, false), limits).Should().BeTrue();
    }

    [Fact]
    public void Other_players_keep_the_live_TV_limits_they_sent()
    {
        var sent = new LiveVideoLimits(["h264", "hevc"], null, null);

        HlsSegmentFormat.LiveLimits(sent, "Android").Should().BeSameAs(sent);
        HlsSegmentFormat.LiveLimits(sent, null).Should().BeSameAs(sent);
    }

    [Theory]
    [InlineData(StreamingState.Remux, "DirectStream", "DoVi/HDR10", true)]
    [InlineData(StreamingState.Transcode, "DirectStream", "DoVi", true)]
    [InlineData(StreamingState.Remux, "DirectStream", "HDR10", false)]
    [InlineData(StreamingState.Transcode, "Transcode", "DoVi/HDR10", false)]
    public void A_stream_keeps_Dolby_Vision_when_its_video_is_copied_and_the_decision_delivers_it(StreamingState strategy, string videoStrategy, string outputHdr, bool keeps)
    {
        var decision = new PlaybackDecisionVM { Decision = strategy, VideoStrategy = videoStrategy, OutputHdrType = outputHdr, TargetVideoCodec = VideoCodec.Hevc };

        HlsSegmentFormat.KeepsDolbyVision(decision).Should().Be(keeps);
        HlsSegmentFormat.UsesFragmentedMp4("Android", decision).Should().Be(keeps, "an Android player gets fragmented MP4 only for Dolby Vision");
    }

    [Fact]
    public void An_Apple_player_still_gets_HEVC_without_Dolby_Vision_as_fragmented_MP4()
    {
        var decision = new PlaybackDecisionVM { Decision = StreamingState.Remux, VideoStrategy = "DirectStream", OutputHdrType = "HDR10", TargetVideoCodec = VideoCodec.Hevc };

        HlsSegmentFormat.UsesFragmentedMp4("Apple TV", decision).Should().BeTrue();
    }
}
