using Vora.Application.Streaming;
using Vora.Plugins;

namespace Vora.Application.Tests.Streaming;

public class DirectPlayContentTypeTests
{
    [Theory]
    [InlineData("Show - S01E01.mp4", "video/mp4")]
    [InlineData("Show - S01E01.MP4", "video/mp4")]
    [InlineData("Show - S01E01.m4v", "video/x-m4v")]
    [InlineData("IMG_0001.MOV", "video/quicktime")]
    [InlineData("Show - S01E01.mkv", "video/x-matroska")]
    [InlineData("clip.webm", "video/webm")]
    [InlineData("Show - S01E01.avi", "video/x-msvideo")]
    [InlineData("00001.mts", "video/mp2t")]
    public void The_library_file_name_names_the_type(string name, string expected) =>
        Assert.Equal(expected, DirectPlayContentType.For("/media/tv/Show/Season 1/" + name));

    [Fact]
    public void Every_video_extension_a_library_scans_has_a_type()
    {
        var untyped = MediaFileExtensions.Video.Concat(MediaFileExtensions.HomeVideo)
            .Where(extension => DirectPlayContentType.For("/media/file" + extension) == DirectPlayContentType.Unknown);

        Assert.Empty(untyped);
    }

    [Fact]
    public void A_name_without_a_known_extension_stays_binary()
    {
        Assert.Equal(DirectPlayContentType.Unknown, DirectPlayContentType.For("/media/file.xyz"));
        Assert.Equal(DirectPlayContentType.Unknown, DirectPlayContentType.For("/media/file"));
    }
}
