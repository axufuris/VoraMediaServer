using Vora.Application.Backups;

namespace Vora.Application.Tests.Backups;

public class BackupPathMapTests
{
    private static BackupPathMap Map(params (string From, string To)[] mappings) =>
        new(mappings.Select(m => new BackupPathMapping { From = m.From, To = m.To }));

    [Theory]
    [InlineData("/media/Movies/Heat (1995)/Heat.mkv", @"D:\Media\Movies\Heat (1995)\Heat.mkv")]
    [InlineData("/media", @"D:\Media")]
    [InlineData("/media/", @"D:\Media\")]
    public void A_docker_path_moves_under_a_windows_folder(string path, string expected) =>
        Map(("/media", @"D:\Media")).Map(path).Should().Be(expected);

    [Fact]
    public void A_windows_path_moves_under_a_docker_folder_whatever_its_case() =>
        Map((@"D:\Media", "/media")).Map(@"d:\media\Movies\Heat.mkv").Should().Be("/media/Movies/Heat.mkv");

    [Fact]
    public void A_docker_folder_matches_only_its_own_case() =>
        Map(("/media", @"D:\Media")).Map("/Media/Movies/Heat.mkv").Should().Be("/Media/Movies/Heat.mkv");

    [Fact]
    public void A_folder_matches_whole_names_only() =>
        Map(("/media", @"D:\Media")).Map("/media2/Heat.mkv").Should().Be("/media2/Heat.mkv");

    [Fact]
    public void The_longest_matching_folder_wins() =>
        Map(("/media", @"D:\Media"), ("/media/Music", @"E:\Music")).Map("/media/Music/Radiohead/02.flac").Should().Be(@"E:\Music\Radiohead\02.flac");

    [Theory]
    [InlineData(@"\\nas\media\Movies\Heat.mkv", @"\\nas\media", "/mnt/nas", "/mnt/nas/Movies/Heat.mkv")]
    [InlineData("/data/Movies/Heat.mkv", "/data", @"\\nas\media", @"\\nas\media\Movies\Heat.mkv")]
    [InlineData("/Movies/Heat.mkv", "/", @"D:\", @"D:\Movies\Heat.mkv")]
    [InlineData(@"D:\Movies\Heat.mkv", @"D:\", "/media", "/media/Movies/Heat.mkv")]
    [InlineData("/movies/Heat.mkv", "/movies/", "/srv/films/", "/srv/films/Heat.mkv")]
    public void Shares_roots_and_trailing_separators_map_cleanly(string path, string from, string to, string expected) =>
        Map((from, to)).Map(path).Should().Be(expected);

    [Fact]
    public void A_path_no_mapping_covers_is_kept_as_written() =>
        Map(("/media", @"D:\Media")).Map("/recordings/news.ts").Should().Be("/recordings/news.ts");

    [Fact]
    public void Blank_and_unchanged_mappings_are_ignored()
    {
        var map = Map(("", @"D:\Media"), ("/media", " "), ("/media", "/media/"));

        map.IsEmpty.Should().BeTrue();
        map.Map("/media/Heat.mkv").Should().Be("/media/Heat.mkv");
    }

    [Fact]
    public void Null_stays_null() => Map(("/media", @"D:\Media")).MapOrNull(null).Should().BeNull();
}
