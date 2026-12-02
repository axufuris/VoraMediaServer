using Vora.Plugins;

namespace Vora.Application.Tests.Scanner;

public sealed class ResilientDirectoryLinkTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-walk-links-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> _skipped = [];

    public ResilientDirectoryLinkTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); }
        catch (IOException) { }
    }

    private string Folder(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    private string Touch(params string[] parts)
    {
        var path = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private static void Link(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            Assert.Skip($"This machine refuses to create a symbolic link: {ex.Message}");
        }
    }

    private List<string> Walk(string root) =>
        ResilientDirectory.EnumerateFiles(root, (directory, _) => _skipped.Add(directory)).Take(100).ToList();

    [Fact]
    public void A_folder_linked_back_to_an_ancestor_is_walked_once()
    {
        var episode = Touch("Show", "Season 01", "episode.mkv");
        Link(Path.Combine(_root, "Show", "Season 01", "back"), _root);

        Walk(_root).Should().Equal(episode);
        _skipped.Should().BeEmpty();
    }

    [Fact]
    public void Folders_linked_to_each_other_by_relative_links_are_each_walked_once_per_path()
    {
        var a = Touch("a", "x.mkv");
        var b = Touch("b", "y.mkv");
        Link(Path.Combine(_root, "a", "toB"), Path.Combine("..", "b"));
        Link(Path.Combine(_root, "b", "toA"), Path.Combine("..", "a"));

        Walk(_root).Should().BeEquivalentTo(
            a, b, Path.Combine(_root, "a", "toB", "y.mkv"), Path.Combine(_root, "b", "toA", "x.mkv"));
        _skipped.Should().BeEmpty();
    }

    [Fact]
    public void A_linked_folder_outside_the_library_is_walked()
    {
        var library = Folder("library");
        Touch("elsewhere", "Films", "film.mkv");
        Link(Path.Combine(library, "Movies"), Path.Combine(_root, "elsewhere", "Films"));

        Walk(library).Should().Equal(Path.Combine(library, "Movies", "film.mkv"));
    }

    [Fact]
    public void A_library_whose_root_is_a_link_is_walked()
    {
        Touch("disk", "Show", "episode.mkv");
        var library = Path.Combine(_root, "library");
        Link(library, Path.Combine(_root, "disk"));

        Walk(library).Should().Equal(Path.Combine(library, "Show", "episode.mkv"));
    }

    [Fact]
    public void A_second_link_to_a_folder_in_the_library_still_lists_its_files()
    {
        var film = Touch("Movies", "film.mkv");
        Link(Path.Combine(_root, "Favourites"), Path.Combine(_root, "Movies"));

        Walk(_root).Should().BeEquivalentTo(film, Path.Combine(_root, "Favourites", "film.mkv"));
    }
}
