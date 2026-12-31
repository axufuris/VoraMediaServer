using Vora.Application.Media;
using Vora.Domain.Entities.Media;

namespace Vora.Application.Tests.Media;

public class PartResolutionTests
{
    private const string Unnamed = "/m/John Wick (2014)/John Wick (2014).mkv";
    private static readonly DateTime BeforeSizes = PartResolution.SizesStoredSince.AddDays(-1);
    private static readonly DateTime AfterSizes = PartResolution.SizesStoredSince.AddDays(1);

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
    [InlineData(720, 304, "360p")]
    [InlineData(320, 240, "240p")]
    [InlineData(176, 144, "144p")]
    public void A_name_without_a_resolution_takes_the_measured_one(int width, int height, string expected) =>
        PartResolution.Of(Unnamed, [Video(width, height)]).Should().Be(expected);

    [Theory]
    [InlineData("John Wick (2014) 1080p.mkv", 3840, 2160, "2160p")]
    [InlineData("John Wick (2014) 2160p.mkv", 1920, 1080, "1080p")]
    [InlineData("Apollo 13 (1995) {imdb-tt0112384} {edition-Remastered} [4K Remaster][Remux-1080p][DTS-HD MA 5.1][AVC]-FraMeSToR.mkv", 1920, 1080, "1080p")]
    [InlineData("John Wick (2014) 4K Remaster.mkv", 1920, 804, "1080p")]
    [InlineData("John Wick (2014) remastered in 4K.mkv", 1280, 720, "720p")]
    [InlineData("John Wick (2014) 4K restoration.mkv", 3840, 1600, "2160p")]
    [InlineData("John Wick (2014) from 4K master.mkv", 1920, 1080, "1080p")]
    [InlineData("John Wick (2014) 720p.mkv", 640, 360, "360p")]
    public void The_picture_wins_over_the_name(string name, int width, int height, string expected) =>
        PartResolution.Of("/m/" + name, [Video(width, height)]).Should().Be(expected);

    [Fact]
    public void A_name_is_read_while_the_picture_is_not_measured() =>
        PartResolution.Of("/m/Apollo 13 (1995) {imdb-tt0112384} {edition-Remastered} [4K Remaster][Remux-1080p][DTS-HD MA 5.1][AVC]-FraMeSToR.mkv", [Video(null, null)]).Should().Be("1080p");

    [Theory]
    [InlineData("John Wick (2014) 480p.mkv", 720, 304, "480p")]
    [InlineData("John Wick (2014) 1080p 3D FSBS.mkv", 3840, 1080, "1080p")]
    public void The_name_stays_where_the_picture_size_says_less(string name, int width, int height, string expected) =>
        PartResolution.Of("/m/" + name, [Video(width, height)]).Should().Be(expected);

    [Fact]
    public void A_cover_image_is_not_measured()
    {
        PartResolution.Of(Unnamed, [Video(3000, 3000, "mjpeg"), Video(1280, 720, index: 1)]).Should().Be("720p");
        PartResolution.Of(Unnamed, [Video(3000, 3000, "mjpeg")]).Should().BeNull();
    }

    [Fact]
    public void Only_a_file_analyzed_before_sizes_were_stored_awaits_measuring()
    {
        PartResolution.Of(Unnamed, [Video(null, null)]).Should().BeNull();
        PartResolution.AwaitsMeasuring(BeforeSizes, [Video(null, null)]).Should().BeTrue();
        PartResolution.AwaitsMeasuring(AfterSizes, [Video(null, null)]).Should().BeFalse();
        PartResolution.AwaitsMeasuring(null, [Video(null, null)]).Should().BeFalse();
        PartResolution.AwaitsMeasuring(BeforeSizes, [Video(320, 240)]).Should().BeFalse();
        PartResolution.AwaitsMeasuring(BeforeSizes, [Video(null, null, "mjpeg")]).Should().BeFalse();
        PartResolution.AwaitsMeasuring(BeforeSizes, []).Should().BeFalse();
    }
}
