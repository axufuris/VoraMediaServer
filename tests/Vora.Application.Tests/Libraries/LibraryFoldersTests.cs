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

    [Fact]
    public void Unreachable_lists_only_the_folders_that_cannot_be_opened()
    {
        string[] folders = [@"D:\Media\Movies", @"\\nas\media\movies", " ", @"Z:\Films"];

        var unreachable = LibraryFolders.Unreachable(folders, folder => folder.StartsWith('D'));

        unreachable.Should().Equal(@"\\nas\media\movies", @"Z:\Films");
    }

    [Fact]
    public void A_share_on_windows_points_at_the_run_as_page()
    {
        var message = LibraryFolders.UnreachableMessage("Movies", [@"\\nas\media\movies"], windows: true);

        message.Should().StartWith(@"Vora can't open ""\\nas\media\movies"", a folder of Movies, so the scan found nothing in it.");
        message.Should().Contain(@"NT SERVICE\Vora can't sign in to another computer");
        message.Should().Contain("under Run as, choose a Windows user that can open the share");
        message.Should().NotContain("mapped network drive");
    }

    [Fact]
    public void A_drive_letter_on_windows_suggests_the_network_path()
    {
        var message = LibraryFolders.UnreachableMessage("TV", [@"Z:\TV"], windows: true);

        message.Should().Contain(@"If Z: is a mapped network drive, a service can't see it: use the share's network path instead, like \\nas\media\movies.");
        message.Should().NotContain("Run as");
    }

    [Fact]
    public void Several_folders_are_counted_and_get_every_hint_that_fits()
    {
        var message = LibraryFolders.UnreachableMessage("Films", [@"Z:\Films", @"\\nas\films"], windows: true);

        message.Should().StartWith(@"Vora can't open 2 folders of Films, so the scan found nothing in them: ""Z:\Films"", ""\\nas\films"".");
        message.Should().Contain("Run as").And.Contain("If Z: is a mapped network drive");
    }

    [Fact]
    public void Docker_is_told_to_check_the_mount()
    {
        var message = LibraryFolders.UnreachableMessage("Movies", ["/media/movies"], windows: false);

        message.Should().Contain("mounted into the container");
        message.Should().NotContain("Run as").And.NotContain("mapped network drive");
    }

    [Fact]
    public void Can_open_a_real_folder_and_not_a_missing_one()
    {
        var folder = Directory.CreateTempSubdirectory("vora-folders-");
        try
        {
            LibraryFolders.CanOpen(folder.FullName).Should().BeTrue();
            LibraryFolders.CanOpen(Path.Combine(folder.FullName, "missing")).Should().BeFalse();
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
