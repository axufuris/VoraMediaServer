using Vora.Application.Media;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Media;

public class PartResolutionTests
{
    private const string Unnamed = "/m/John Wick (2014)/John Wick (2014).mkv";

    private static MediaVideoTrack Video(int? width, int? height, string codec = "hevc", int index = 0) =>
        new() { StreamIndex = index, Codec = codec, Width = width, Height = height, IsDefault = true };

    [Theory]
    [InlineData(3840, 2160, "2160p")]
    [InlineData(3840, 1600, "2160p")]
    [InlineData(4096, 1716, "2160p")]
    [InlineData(2560, 1440, "1440p")]
    [InlineData(1920, 1080, "1080p")]
    [InlineData(1916, 796, "1080p")]
    [InlineData(1440, 1080, "1080p")]
    [InlineData(1080, 1920, "1080p")]
    [InlineData(1280, 536, "720p")]
    [InlineData(720, 576, "576p")]
    [InlineData(720, 480, "480p")]
    [InlineData(720, 304, "480p")]
    [InlineData(320, 240, null)]
    public void A_name_without_a_resolution_takes_the_measured_one(int width, int height, string? expected) =>
        PartResolution.Of(Unnamed, [Video(width, height)]).Should().Be(expected);

    [Fact]
    public void The_resolution_in_the_name_wins() =>
        PartResolution.Of("/m/John Wick (2014) 1080p.mkv", [Video(3840, 2160)]).Should().Be("1080p");

    [Fact]
    public void A_cover_image_is_not_measured()
    {
        PartResolution.Of(Unnamed, [Video(3000, 3000, "mjpeg"), Video(1280, 720, index: 1)]).Should().Be("720p");
        PartResolution.Of(Unnamed, [Video(3000, 3000, "mjpeg")]).Should().BeNull();
    }

    [Fact]
    public void A_track_without_a_size_awaits_measuring()
    {
        PartResolution.Of(Unnamed, [Video(null, null)]).Should().BeNull();
        PartResolution.AwaitsMeasuring([Video(null, null)]).Should().BeTrue();
        PartResolution.AwaitsMeasuring([Video(320, 240)]).Should().BeFalse();
        PartResolution.AwaitsMeasuring([]).Should().BeFalse();
    }

    [Fact]
    public void A_file_named_4k_ranks_above_1080p() =>
        PartResolution.Rank("4k").Should().BeGreaterThan(PartResolution.Rank("1080p"));
}
