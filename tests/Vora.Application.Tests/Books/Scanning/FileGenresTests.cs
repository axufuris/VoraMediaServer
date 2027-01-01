using Vora.Application.Books.Scanning;

namespace Vora.Application.Tests.Books.Scanning;

public sealed class FileGenresTests
{
    [Theory]
    [InlineData("FICTION / Mystery & Detective / General", "Fiction|Mystery & Detective")]
    [InlineData("Detective and mystery stories, English", "Detective and mystery stories")]
    [InlineData("Wizards -- Fiction", "Wizards|Fiction")]
    [InlineData("Sci-Fi/Fantasy;fantasy", "Sci-Fi|Fantasy")]
    [InlineData("science fiction", "Science Fiction")]
    [InlineData("LGBT", "LGBT")]
    [InlineData("Audiobook", "")]
    [InlineData("Speech", "")]
    [InlineData("Books & Spoken", "")]
    [InlineData("FIC028000", "")]
    [InlineData("1914-1918", "")]
    [InlineData("nyt:bestseller=2020", "")]
    [InlineData("  ", "")]
    public void Subjects_are_split_and_what_is_no_genre_is_left_out(string subject, string expected) =>
        Assert.Equal(expected, string.Join("|", FileGenres.Clean([subject])));

    [Fact]
    public void Repeats_are_dropped_and_the_list_has_an_end()
    {
        Assert.Equal(["Fantasy"], FileGenres.Clean(["Fantasy", "FANTASY", "fantasy"]));
        Assert.Equal(FileGenres.Most, FileGenres.Clean(Enumerable.Range('A', 26).Select(letter => $"Genre {(char)letter}")).Count);
    }
}
