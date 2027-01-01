using Vora.Application.Books.Scanning;

namespace Vora.Application.Tests.Books;

public class AudiobookFoldersTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "audiobooks");

    private static string At(string relative) => Path.Combine([Root, .. relative.Split('/')]);

    private static List<string[]> Group(params string[] files) =>
        AudiobookFolders.Group(Root, files.Select(At))
            .Select(unit => unit.Files.Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/')).ToArray())
            .ToList();

    [Fact]
    public void A_folder_of_tracks_is_one_book_in_natural_order()
    {
        var book = Assert.Single(Group("Ada Lane/The Harbour/10.mp3", "Ada Lane/The Harbour/2.mp3", "Ada Lane/The Harbour/1.mp3"));

        Assert.Equal(["Ada Lane/The Harbour/1.mp3", "Ada Lane/The Harbour/2.mp3", "Ada Lane/The Harbour/10.mp3"], book);
    }

    [Theory]
    [InlineData("CD1", "CD2")]
    [InlineData("Disc 1", "Disc 2")]
    [InlineData("Disk 01", "Disk 02")]
    [InlineData("Part 1", "Part 2")]
    public void Disc_folders_belong_to_the_book_above_them(string first, string second)
    {
        var book = Assert.Single(Group($"Ada Lane/The Harbour/{second}/01.mp3", $"Ada Lane/The Harbour/{first}/01.mp3"));

        Assert.Equal([$"Ada Lane/The Harbour/{first}/01.mp3", $"Ada Lane/The Harbour/{second}/01.mp3"], book);
    }

    [Fact]
    public void Single_file_books_side_by_side_in_an_author_folder_are_separate_books()
    {
        Assert.Equal(2, Group("Ada Lane/The Harbour.m4b", "Ada Lane/The Lighthouse.m4b").Count);
    }

    [Fact]
    public void Numbered_books_in_an_author_folder_are_separate_books()
    {
        Assert.Equal(2, Group("Ada Lane/01 - The Harbour.m4b", "Ada Lane/02 - The Lighthouse.m4b").Count);
    }

    [Fact]
    public void Files_in_the_library_folder_are_separate_books()
    {
        Assert.Equal(2, Group("The Harbour.m4b", "The Lighthouse.mp3").Count);
    }

    [Theory]
    [InlineData("The Harbour Part 1.m4b", "The Harbour Part 2.m4b")]
    [InlineData("The Harbour (1 of 2).m4b", "The Harbour (2 of 2).m4b")]
    [InlineData("The Harbour-01.m4b", "The Harbour-02.m4b")]
    public void Parts_of_one_book_stay_together(string first, string second)
    {
        Assert.Single(Group($"Ada Lane/{first}", $"Ada Lane/{second}"));
    }

    [Fact]
    public void Numbered_chapters_inside_a_book_folder_are_one_book()
    {
        Assert.Single(Group("Ada Lane/The Harbour/01 - Arrival.m4a", "Ada Lane/The Harbour/02 - Storm.m4a"));
    }

    [Fact]
    public void A_whole_book_file_beside_its_tracks_is_another_edition()
    {
        var books = Group("Ada Lane/The Harbour/The Harbour.m4b", "Ada Lane/The Harbour/01.mp3", "Ada Lane/The Harbour/02.mp3");

        Assert.Equal(2, books.Count);
        Assert.Contains(books, book => book.Length == 1 && book[0].EndsWith(".m4b", StringComparison.Ordinal));
        Assert.Contains(books, book => book.Length == 2);
    }

    [Theory]
    [InlineData("CD 3", 3)]
    [InlineData("disc-12", 12)]
    [InlineData("Part 1 of 3", 1)]
    [InlineData("Discworld", null)]
    [InlineData("1984", null)]
    [InlineData("Part of Me", null)]
    public void Only_disc_names_are_disc_folders(string folder, int? expected)
    {
        Assert.Equal(expected, AudiobookFolders.DiscNumber(folder));
    }
}
