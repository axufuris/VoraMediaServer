using Vora.Application.Books.Scanning;

namespace Vora.Application.Tests.Books;

public class AudiobookIdentityTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "audiobooks");

    private static AudiobookUnit Unit(params string[] files)
    {
        var paths = files.Select(f => Path.Combine([Root, .. f.Split('/')])).ToList();
        return new AudiobookUnit(Root, AudiobookFolders.BookFolder(Root, paths[0]), paths);
    }

    private static BookPathDetails Path_(string file, string? pattern = null) =>
        AudiobookPathNames.Read(Unit(file), standsAlone: false, pattern);

    private static BookIdentity Resolve(AudiobookTags tags, params string[] files)
    {
        var unit = Unit(files);
        return AudiobookIdentities.Resolve(unit, AudiobookPathNames.Read(unit, standsAlone: false), tags);
    }

    [Theory]
    [InlineData("Ada Lane/The Harbour/01.mp3", "Ada Lane", "The Harbour", null, null, null)]
    [InlineData("Ada Lane/The Harbour - Tom Reed/01.mp3", "Ada Lane", "The Harbour", null, null, "Tom Reed")]
    [InlineData("Ada Lane/The Harbour, Book 2 - Tom Reed/01.mp3", "Ada Lane", "The Harbour", null, "2", "Tom Reed")]
    [InlineData("Ada Lane/Coast Stories/Book 1 - 2019 - The Harbour {Tom Reed}/01.mp3", "Ada Lane", "The Harbour", "Coast Stories", "1", "Tom Reed")]
    [InlineData("Ada Lane/Coast Stories/Vol. 2.5 - The Pier/01.mp3", "Ada Lane", "The Pier", "Coast Stories", "2.5", null)]
    [InlineData("Ada Lane/Coast Stories/3 - The Lighthouse/book.m4b", "Ada Lane", "The Lighthouse", "Coast Stories", "3", null)]
    [InlineData("Ada Lane/Coast Stories/2019 - The Harbour/01.mp3", "Ada Lane", "The Harbour", "Coast Stories", null, null)]
    [InlineData("Ada Lane/2019 - The Harbour/01.mp3", "Ada Lane", "The Harbour", null, null, null)]
    [InlineData("Ada Lane - The Harbour.m4b", "Ada Lane", "The Harbour", null, null, null)]
    [InlineData("The Harbour.m4b", null, "The Harbour", null, null, null)]
    public void Reads_common_folder_layouts(string file, string? author, string title, string? series, string? position, string? narrator)
    {
        var details = Path_(file);

        Assert.Equal(author, details.Author);
        Assert.Equal(title, details.Title);
        Assert.Equal(series, details.Series);
        Assert.Equal(position, details.SeriesPosition?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(narrator, details.Narrator);
    }

    [Fact]
    public void A_custom_pattern_is_tried_first()
    {
        var details = Path_("The Harbour by Ada Lane/01.mp3", @"^(?<Title>.+?) by (?<Author>[^/]+)/");

        Assert.Equal(("Ada Lane", "The Harbour"), (details.Author, details.Title));
    }

    [Theory]
    [InlineData("(?<Author>.+)")]
    [InlineData("(?<Title>.+")]
    public void A_pattern_that_cannot_work_is_refused(string pattern)
    {
        Assert.NotNull(AudiobookPathNames.ProblemWith(pattern));
    }

    [Theory]
    [InlineData("Ada Lane/Long Walk (2019)/01.mp3", "Long Walk", 2019)]
    [InlineData("Ada Lane/Long Walk [1987]/01.mp3", "Long Walk", 1987)]
    [InlineData("Ada Lane/Nineteen (19)/01.mp3", "Nineteen (19)", null)]
    [InlineData("Ada Lane/2019/01.mp3", "2019", null)]
    public void A_year_in_brackets_after_the_title_is_its_year(string file, string title, int? year)
    {
        var book = Resolve(new AudiobookTags(), file);

        Assert.Equal((title, year), (book.Title, book.Year));
    }

    [Fact]
    public void The_tags_name_the_book_and_its_people()
    {
        var book = Resolve(
            new AudiobookTags { Album = "The Harbour (Unabridged)", Title = "Chapter 1", Authors = ["Ada Lane"], Narrators = ["Tom Reed"], Series = "Coast Stories Series", SeriesPart = "2", Asin = "B0ABCDEFGH" },
            "x/harbour/01.mp3", "x/harbour/02.mp3");

        Assert.Equal("The Harbour", book.Title);
        Assert.Equal(["Ada Lane"], book.Authors);
        Assert.Equal(["Tom Reed"], book.Narrators);
        Assert.Equal(("Coast Stories", 2m), (book.Series, book.SeriesPosition));
        Assert.Equal("B0ABCDEFGH", book.Asin);
        Assert.False(book.IsAbridged);
    }

    [Theory]
    [InlineData("Track 01")]
    [InlineData("Chapter 3")]
    [InlineData("The Harb...")]
    public void A_title_tag_that_is_not_a_title_gives_way_to_the_folder(string tag)
    {
        Assert.Equal("The Harbour", Resolve(new AudiobookTags { Title = tag }, "Ada Lane/The Harbour/book.m4b").Title);
    }

    [Theory]
    [InlineData("The Harbour: Coast Stories, Book 2", "The Harbour", "Coast Stories", 2)]
    [InlineData("The Harbour (Coast Stories #3)", "The Harbour", "Coast Stories", 3)]
    [InlineData("The Harbour (Coast Stories 04)", "The Harbour", "Coast Stories", 4)]
    [InlineData("Coast Stories #5: The Harbour", "The Harbour", "Coast Stories", 5)]
    [InlineData("[Coast Stories, Book 6] The Harbour", "The Harbour", "Coast Stories", 6)]
    [InlineData("[The Coast Stories #7] - The Harbour", "The Harbour", "The Coast Stories", 7)]
    [InlineData("(Coast Stories Vol. 2): The Harbour (Unabridged)", "The Harbour", "Coast Stories", 2)]
    [InlineData("The Harbour - Coast Stories Series, Book 13", "The Harbour", "Coast Stories", 13)]
    public void Reads_the_series_out_of_a_title(string tag, string title, string series, int position)
    {
        var book = Resolve(new AudiobookTags { Title = tag }, "Ada Lane/x/book.m4b");

        Assert.Equal((title, series, (decimal?)position), (book.Title, book.Series, book.SeriesPosition));
    }

    [Theory]
    [InlineData("The Harbour (Part 2)")]
    [InlineData("The Harbour (Disc 1)")]
    [InlineData("[Coast Stories] The Harbour")]
    [InlineData("(Part 2) The Harbour")]
    [InlineData("Room 12: The Harbour")]
    public void A_number_that_is_not_a_place_in_a_series_stays_in_the_title(string tag)
    {
        var book = Resolve(new AudiobookTags { Title = tag }, "Ada Lane/x/book.m4b");

        Assert.Equal((tag, null), (book.Title, book.Series));
    }

    [Fact]
    public void A_novel_after_a_colon_is_the_subtitle()
    {
        var book = Resolve(new AudiobookTags { Title = "The Harbour: A Coast Stories Novel" }, "Ada Lane/The Harbour/book.m4b");

        Assert.Equal(("The Harbour", "A Coast Stories Novel"), (book.Title, book.Subtitle));
    }

    [Theory]
    [InlineData("Ada Lane/The Harbour - Tom Reed/Ada Lane - Coast Stories (Lane) 18 - The Harbour (2021).m4b", 18)]
    [InlineData("Ada Lane/The Harbour, Book 1 - Tom Reed/A._B._Lane_-_Coast_Stories_01_-_The_Harbour_(2015)_{Tom_Reed}_[MP3_64k]-Group.m4b", 1)]
    public void The_file_name_gives_the_series_when_nothing_else_does(string file, int position)
    {
        var book = Resolve(new AudiobookTags { Title = "The Harbour" }, file);

        Assert.Equal(("The Harbour", "Coast Stories", (decimal?)position), (book.Title, book.Series, book.SeriesPosition));
    }

    [Fact]
    public void An_author_written_in_lower_case_is_spelled_as_the_folder_does()
    {
        Assert.Equal(["A.B. Lane"], Resolve(new AudiobookTags { Title = "the harbour", Authors = ["a.b. lane"] }, "A.B. Lane/The Harbour/b.m4b").Authors);
        Assert.Equal(["A. B. Lane"], Resolve(new AudiobookTags { Title = "The Harbour", Authors = ["A. B. Lane"] }, "A.B. Lane/The Harbour/b.m4b").Authors);
    }

    [Fact]
    public void A_composer_narrates_only_when_nobody_better_is_named()
    {
        Assert.Equal(["Tom Reed"], Resolve(new AudiobookTags { Composers = ["Tom Reed"], Authors = ["Ada Lane"] }, "Ada Lane/The Harbour/b.m4b").Narrators);
        Assert.Equal(["Kim West"], Resolve(new AudiobookTags { Composers = ["Tom Reed"] }, "Ada Lane/The Harbour - Kim West/b.m4b").Narrators);
        Assert.Empty(Resolve(new AudiobookTags { Composers = ["Ada Lane"], Authors = ["Ada Lane"] }, "Ada Lane/The Harbour/b.m4b").Narrators);
    }

    [Fact]
    public void Knows_an_abridged_reading()
    {
        Assert.True(Resolve(new AudiobookTags { Title = "The Harbour (Abridged)" }, "Ada Lane/The Harbour/b.m4b").IsAbridged);
    }

    [Fact]
    public void Reads_an_asin_from_the_file_name()
    {
        Assert.Equal("B0ABCDEFGH", Resolve(AudiobookTags.None, "Ada Lane/The Harbour/The Harbour [B0ABCDEFGH].m4b").Asin);
    }
}
