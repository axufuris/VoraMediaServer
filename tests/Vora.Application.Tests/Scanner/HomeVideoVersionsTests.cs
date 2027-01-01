using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Scanner;

public class HomeVideoVersionsTests
{
    private static readonly string[] Folders = ["/videos", "/family-upscaled", @"D:\Family"];

    private static HomeVideoFile File(string path, double seconds = 95, int height = 0) => new(path, TimeSpan.FromSeconds(seconds), height);

    private static bool Same(HomeVideoFile one, HomeVideoFile other)
    {
        var same = new HomeVideoVersions(Folders).AreTheSameVideo(one, other);
        new HomeVideoVersions(Folders).AreTheSameVideo(other, one).Should().Be(same);
        return same;
    }

    [Theory]
    [InlineData("/videos/4K/Trips/Beach Day.mkv", "/videos/1080p/Trips/Beach Day.mkv")]
    [InlineData("/videos/Trips/UHD/Beach Day.mkv", "/videos/Trips/Full HD/Beach Day.mp4")]
    [InlineData("/videos/Trips/4K/Beach Day.mkv", "/videos/Trips/Beach Day.mkv")]
    [InlineData("/videos/Trips 4K/Beach Day.mkv", "/videos/Trips (1080p)/Beach Day.mkv")]
    [InlineData("/videos/2160/Beach Day.mkv", "/videos/1080/beach day.mkv")]
    [InlineData("/videos/Beach Day 4K.mkv", "/videos/Beach Day 1080p.mkv")]
    [InlineData("/videos/Beach Day [2160p].mkv", "/videos/Beach Day.mkv")]
    [InlineData("/videos/Beach_Day_1080p.mkv", "/videos/Beach.Day.(4K60).mkv")]
    [InlineData("/videos/Beach Day 3840x2160.mkv", "/videos/Beach Day 1920x1080.mkv")]
    [InlineData("/videos/4K/Beach Day 4K.mkv", "/videos/1080p/Beach Day 1080p.mkv")]
    [InlineData("/videos/Beach Day/4K.mkv", "/videos/Beach Day/1080p.mkv")]
    [InlineData(@"D:\Family\4K\Beach Day.mkv", @"D:\Family\1080p\Beach Day.mkv")]
    public void The_same_name_in_another_resolution_is_the_same_video(string one, string other)
    {
        var descriptive = !one.Contains("/4K.mkv");
        Same(File(one, height: 2160), File(other, height: 1080)).Should().BeTrue();
        Same(File(one), File(other)).Should().Be(descriptive);
    }

    [Theory]
    [InlineData("/videos/Summer/IMG_0001.mov", "/videos/Winter/IMG_0001.mov")]
    [InlineData("/videos/Beach Day.mov", "/videos/Beach Day.mp4")]
    [InlineData("/videos/4K/Beach Day.mov", "/videos/UHD/Beach Day.mov")]
    [InlineData("/videos/4K/Trips/Beach Day.mkv", "/videos/1080p/School/Beach Day.mkv")]
    [InlineData("/videos/Beach Day 1 4K.mkv", "/videos/Beach Day 2 1080p.mkv")]
    [InlineData("/videos/IMG_1080.mov", "/videos/IMG_2160.mov")]
    public void Other_names_or_places_are_other_videos(string one, string other) =>
        Same(File(one, height: 2160), File(other, height: 1080)).Should().BeFalse();

    [Theory]
    [InlineData(95, 95.9, true)]
    [InlineData(95, 97, false)]
    [InlineData(8, 8.1, true)]
    [InlineData(8, 8.6, false)]
    [InlineData(7200, 7203, false)]
    public void Only_videos_as_long_as_each_other_match(double one, double other, bool expected) =>
        Same(File("/videos/4K/Beach Day.mkv", one), File("/videos/1080p/Beach Day.mkv", other)).Should().Be(expected);

    [Fact]
    public void A_length_nobody_could_read_never_matches()
    {
        Same(File("/videos/4K/Beach Day.mkv"), new HomeVideoFile("/videos/1080p/Beach Day.mkv")).Should().BeFalse();
        new HomeVideoVersions(Folders).AreNamedAlike(File("/videos/4K/Beach Day.mkv"), new HomeVideoFile("/videos/1080p/Beach Day.mkv")).Should().BeTrue();
    }

    [Fact]
    public void A_name_a_camera_gave_also_needs_another_picture_size()
    {
        Same(File("/videos/4K/IMG_0001.mov", height: 1080), File("/videos/1080p/IMG_0001.mov", height: 1080)).Should().BeFalse();
        Same(File("/videos/4K/IMG_0001.mov"), File("/videos/1080p/IMG_0001.mov")).Should().BeFalse();
        Same(File("/videos/4K/IMG_0001.mov", height: 2160), File("/videos/1080p/IMG_0001.mov", height: 1080)).Should().BeTrue();
    }

    [Fact]
    public void The_same_place_in_two_library_folders_matches_a_described_video_of_another_size()
    {
        Same(File("/videos/Trips/Beach Day.mkv", height: 1080), File("/family-upscaled/Trips/Beach Day.mkv", height: 2160)).Should().BeTrue();
        Same(File("/videos/Trips/Beach Day.mkv", height: 1080), File("/family-upscaled/Trips/Beach Day.mkv", height: 1080)).Should().BeFalse();
        Same(File("/videos/Trips/IMG_0001.mkv", height: 1080), File("/family-upscaled/Trips/IMG_0001.mkv", height: 2160)).Should().BeFalse();
    }

    [Theory]
    [InlineData("Beach Day 4K", "Beach Day")]
    [InlineData("2019-07-04 Beach Day [1080p]", "2019-07-04 Beach Day")]
    [InlineData("4K Beach Day", "Beach Day")]
    [InlineData("Beach 4K Day", "Beach Day")]
    [InlineData("IMG_1080", "IMG_1080")]
    [InlineData("4K", "4K")]
    public void The_title_of_a_video_with_versions_names_no_resolution(string title, string expected) =>
        HomeVideoVersions.TitleWithoutResolution(title).Should().Be(expected);
}
