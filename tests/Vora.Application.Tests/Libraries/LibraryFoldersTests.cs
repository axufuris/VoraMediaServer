using Vora.Application.Libraries;

namespace Vora.Application.Tests.Libraries;

public class LibraryFoldersTests
{
    [Fact]
    public void Linux_keeps_folders_exactly_as_given()
    {
        string[] folders = ["/media/movies", "/media/tv/", " /media/odd "];

        LibraryFolders.Normalize(folders, windows: false).Should().Equal(folders);
    }

    [Theory]
    [InlineData("D:/Media/Movies", @"D:\Media\Movies")]
    [InlineData(@"D:\Media\Movies\", @"D:\Media\Movies")]
    [InlineData(@" D:\Media//Movies ", @"D:\Media\Movies")]
    [InlineData("D:", @"D:\")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData("D:/", @"D:\")]
    [InlineData(@"\\nas\media\movies\", @"\\nas\media\movies")]
    [InlineData("//nas/media", @"\\nas\media")]
    [InlineData(@"\\nas\\media", @"\\nas\media")]
    public void Windows_uses_backslashes_and_no_trailing_separator(string typed, string stored)
    {
        LibraryFolders.Normalize([typed], windows: true).Should().Equal(stored);
    }
}
