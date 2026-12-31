using Vora.Plugins;

namespace Vora.Application.Tests.Media;

public class VideoResolutionTests
{
    [Theory]
    [InlineData("/m/Dune (2021) 2160p.mkv", "2160p")]
    [InlineData("/m/Dune.2021.1080P.BluRay.mkv", "1080p")]
    [InlineData("/m/Dune (2021) 4K.mkv", "4k")]
    [InlineData("/tv/Show/Season 1/Show - S01E01 - 720p.mp4", "720p")]
    [InlineData("/m/1080p Folder/Dune (2021).mkv", null)]
    [InlineData("/m/Dune (2021).1080p", null)]
    [InlineData("/m/Dune (2021).mkv", null)]
    public void The_name_is_read_without_its_folder_or_extension(string path, string? expected) =>
        VideoResolution.InFileName(path).Should().Be(expected);

    [Theory]
    [InlineData("Apollo 13 (1995) {imdb-tt0112384} {edition-Remastered} [4K Remaster][Remux-1080p][DTS-HD MA 5.1][AVC]-FraMeSToR.mkv", "1080p")]
    [InlineData("Apollo 13 (1995) {imdb-tt0112384} [Remux-2160p][HDR10][DTS-X 7.1][HEVC]-FraMeSToR.mkv", "2160p")]
    [InlineData("Heat (1995) 1080p remastered in 4K.mkv", "1080p")]
    [InlineData("Heat (1995) 4K Remaster.mkv", null)]
    [InlineData("Heat.1995.4K.Remastered.BluRay.mkv", null)]
    [InlineData("Heat (1995) remastered in 4K.mkv", null)]
    [InlineData("Heat (1995) 4K restoration.mkv", null)]
    [InlineData("Heat (1995) 4K Digital Restoration.mkv", null)]
    [InlineData("Heat (1995) from 4K master.mkv", null)]
    [InlineData("Heat (1995) from a new 4K scan.mkv", null)]
    [InlineData("Heat (1995) 4K Remaster 4K.mkv", "4k")]
    [InlineData("Heat (1995) {edition-Remastered} [4K].mkv", "4k")]
    [InlineData("Heat (1995) [4K][Remastered].mkv", "4k")]
    [InlineData("Planet Earth in 4K.mkv", "4k")]
    [InlineData("4K Scandal (2020).mkv", "4k")]
    [InlineData("24K Magic.mkv", null)]
    public void A_4K_master_in_the_name_is_not_the_resolution(string name, string? expected) =>
        VideoResolution.InFileName("/m/" + name).Should().Be(expected);

    [Theory]
    [InlineData("2160p", 2160)]
    [InlineData("4k", 2160)]
    [InlineData("4K", 2160)]
    [InlineData("UHD", 2160)]
    [InlineData("8K", 4320)]
    [InlineData("1440p", 1440)]
    [InlineData("1080P", 1080)]
    [InlineData("1080i", 1080)]
    [InlineData("720", 720)]
    [InlineData("576p", 576)]
    [InlineData("sd", 480)]
    [InlineData("360p", 360)]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("Unknown", 0)]
    public void A_label_reads_as_its_height(string? label, int expected) =>
        VideoResolution.Height(label).Should().Be(expected);

    [Fact]
    public void A_height_is_labelled_the_way_the_reader_reads_it()
    {
        foreach (var height in new[] { 2160, 1440, 1080, 720, 576, 480, 360, 240 })
            VideoResolution.Height(VideoResolution.Label(height)).Should().Be(height);
    }

    [Theory]
    [InlineData(4320, 2160)]
    [InlineData(2160, 2160)]
    [InlineData(2159, 1440)]
    [InlineData(1600, 1440)]
    [InlineData(1440, 1440)]
    [InlineData(1080, 1080)]
    [InlineData(1000, 720)]
    [InlineData(576, 540)]
    [InlineData(480, 480)]
    [InlineData(404, 360)]
    [InlineData(240, 240)]
    [InlineData(200, 200)]
    public void A_height_is_delivered_at_the_rung_at_or_below_it(int height, int expected) =>
        VideoResolution.Deliverable(height).Should().Be(expected);

    [Theory]
    [InlineData(2160, "2160p")]
    [InlineData(1800, "2160p")]
    [InlineData(1260, "1440p")]
    [InlineData(1080, "1080p")]
    [InlineData(810, "720p")]
    [InlineData(600, "576p")]
    [InlineData(520, "540p")]
    [InlineData(500, "480p")]
    [InlineData(405, "360p")]
    [InlineData(300, "360p")]
    [InlineData(299, "240p")]
    [InlineData(144, "144p")]
    [InlineData(0, null)]
    public void A_picture_is_named_after_the_nearest_common_height(int heightClass, string? expected) =>
        VideoResolution.OfPicture(heightClass).Should().Be(expected);
}
