using Vora.Plugins;

namespace Vora.Infrastructure.Tests;

// The scanner and the folder watcher both decide what to leave alone with this
// one rule. When they disagreed, a file one skipped and the other counted came
// back as "new" on every start, and enough of them queued a full library scan
// on every restart.
public class LibraryFileFilterTests
{
    [Fact]
    public void Server_wide_ignored_folders_join_the_librarys_own_filters()
    {
        LibraryFileFilter.Combine(new[] { ".TDARR" }, new[] { ".recycle", ".TDARR", " " })
            .Should().Equal(".TDARR", ".recycle");
    }

    [Theory]
    [InlineData("/music/.recycle/Artist/01.mp3", true)]
    [InlineData("/music/Artist/Album.TDARR/01.mp3", false)]
    [InlineData("/music/Artist/01 Song.TDARR.mp3", true)]
    [InlineData("/music/Artist/Album/._01 Song.mp3", true)]
    [InlineData("/music/Artist/Album/01 Song.mp3", false)]
    [InlineData("/music/recycle bin/01.mp3", false)]
    public void A_file_is_excluded_by_its_name_a_whole_folder_on_its_path_or_being_a_resource_fork(string path, bool excluded)
    {
        LibraryFileFilter.IsExcluded(path, new List<string> { ".recycle", ".TDARR" }).Should().Be(excluded);
    }

    [Fact]
    public void Resource_forks_are_skipped_even_with_no_filters()
    {
        LibraryFileFilter.IsExcluded("/music/._Song.flac", null).Should().BeTrue();
        LibraryFileFilter.IsExcluded("/music/Song.flac", null).Should().BeFalse();
    }

    [Theory]
    [InlineData("/tv/Ted Lasso/Season 2/Plex Versions/Original Quality/Ted Lasso/S02E09.mp4", true)]
    [InlineData("/movies/Heat (1995)/Plex Versions/Optimized for TV/Heat (1995).mp4", true)]
    [InlineData("/tv/Plex Versions Fan Club/Season 1/Show - S01E01 - Pilot.mkv", false)]
    [InlineData("/tv/Ted Lasso/Season 2/Ted Lasso.2x9 - Beard After Hours.mp4", false)]
    public void Plexs_own_optimized_copies_are_left_alone_with_no_filter_set(string path, bool excluded)
    {
        LibraryFileFilter.IsExcluded(path, null).Should().Be(excluded);
    }

    [Theory]
    [InlineData("/music/Audiobooks/Ada Example/01.mp3", true)]
    [InlineData("/music/audiobooks/01.mp3", true)]
    [InlineData("/music/Audiobooks Live/01.mp3", false)]
    [InlineData("/other/music/Audiobooks/01.mp3", false)]
    public void A_filter_that_is_a_folder_leaves_out_only_that_folder(string path, bool excluded) =>
        LibraryFileFilter.IsExcluded(path, ["/music/Audiobooks/"]).Should().Be(excluded);

    [Theory]
    [InlineData("/books/Ada Example/The Long Road/.convert-work/5f0c/01.m4b", true)]
    [InlineData("/books/.recycle/01.m4b", true)]
    [InlineData("/books/Ada Example/.partial.m4b", true)]
    [InlineData("/books/.@__thumb/01.m4b", true)]
    [InlineData("/books/Ada Example/The Long Road/01.m4b", false)]
    [InlineData("/books/.38 Special/Album/01.mp3", false)]
    [InlineData("/books/.hack++SIGN/01.mkv", false)]
    [InlineData("/books/.hackSIGN/01.mkv", false)]
    [InlineData("/books/...And Then/01.mkv", false)]
    [InlineData("/books/.5.mp3", false)]
    [InlineData("/books/.A Title Like This (2020).mkv", false)]
    [InlineData("/elsewhere/.work/01.mkv", false)]
    public void A_hidden_folder_or_file_is_left_alone_but_a_title_that_starts_with_a_dot_is_not(string path, bool hidden) =>
        LibraryFileFilter.IsHidden(path, ["/books"]).Should().Be(hidden);

    [Theory]
    [InlineData("/mnt/.media/books", "/mnt/.media/books/Ada Example/01.m4b", false)]
    [InlineData("/mnt/.media/books/", "/mnt/.media/books/.work/01.m4b", true)]
    [InlineData(@"\\nas\.media", @"\\nas\.media\Ada Example\01.m4b", false)]
    [InlineData(@"\\nas\.media", @"\\nas\.media\.work\01.m4b", true)]
    public void A_library_folder_that_is_itself_hidden_still_works(string folder, string path, bool hidden) =>
        LibraryFileFilter.IsHidden(path, [folder]).Should().Be(hidden);

    [Fact]
    public void A_folder_filter_works_with_windows_paths() =>
        LibraryFileFilter.IsExcluded(@"\\nas\music\Audiobooks\01.mp3", [@"\\nas\music\Audiobooks"]).Should().BeTrue();
}
