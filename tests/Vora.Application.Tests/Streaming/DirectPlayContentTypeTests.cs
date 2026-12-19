using Vora.Application.Streaming;

namespace Vora.Application.Tests.Streaming;

public class DirectPlayContentTypeTests
{
    [Theory]
    [InlineData("mp4", "video/mp4")]
    [InlineData("MP4", "video/mp4")]
    [InlineData("m4v", "video/x-m4v")]
    [InlineData("mov", "video/quicktime")]
    [InlineData("mkv", "video/x-matroska")]
    [InlineData("webm", "video/webm")]
    [InlineData("avi", "video/x-msvideo")]
    [InlineData("ts", "video/mp2t")]
    public void The_stored_container_names_the_type(string container, string expected) =>
        Assert.Equal(expected, DirectPlayContentType.For(container, "/media/tv/Show/Season 1/Show - S01E01.bin"));

    [Fact]
    public void The_library_file_name_is_used_when_no_container_is_stored() =>
        Assert.Equal("video/mp4", DirectPlayContentType.For(null, "/media/tv/Show/Season 5/Show - S05E05 - Guests SDTV.mp4"));

    [Fact]
    public void The_container_wins_over_a_misleading_file_name() =>
        Assert.Equal("video/mp4", DirectPlayContentType.For("mp4", "/mnt/remote/abc/Show S05E05.mp4.mkv"));

    [Fact]
    public void An_unknown_container_and_name_stay_binary() =>
        Assert.Equal("application/octet-stream", DirectPlayContentType.For("xyz", "/media/file"));
}
