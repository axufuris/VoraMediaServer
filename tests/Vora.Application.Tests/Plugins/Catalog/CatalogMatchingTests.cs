using Vora.Plugins.Dtos;
using Vora.Plugins.Providers.Catalog;

namespace Vora.Application.Tests.Plugins.Catalog;

public class CatalogMatchingTests
{
    [Theory]
    [InlineData("The Whale", "Whale", "Whole")]
    [InlineData("Moby-Dick", "Moby Dick", "Whole")]
    [InlineData("Les Miserables", "Les Misérables", "Whole")]
    [InlineData("Pride & Prejudice", "Pride and Prejudice", "Whole")]
    [InlineData("Frankenstein", "Frankenstein: The Modern Prometheus", "MainTitle")]
    [InlineData("Frankenstein: The Modern Prometheus", "Frankenstein", "MainTitle")]
    [InlineData("Frankenstein", "Frankenstein; or, The Modern Prometheus", "Whole")]
    [InlineData("Moby Dick or, The Whale", "Moby-Dick", "Whole")]
    [InlineData("Trick", "Trick or Treat", "None")]
    [InlineData("Saga: First Part", "Saga: Second Part", "None")]
    [InlineData("Emma", "Emma Brown", "None")]
    public void Titles_match_as_a_reader_would(string wanted, string title, string expected) =>
        CatalogNames.Match(wanted, title).ToString().Should().Be(expected);

    [Theory]
    [InlineData("Melville, Herman", "Herman Melville", true)]
    [InlineData("H. Melville", "Herman Melville", true)]
    [InlineData("Le Guin, Ursula K.", "Ursula K. Le Guin", true)]
    [InlineData("Neil Gaiman, Terry Pratchett", "Terry Pratchett", true)]
    [InlineData("Neil Gaiman & Terry Pratchett", "Terry Pratchett", true)]
    [InlineData("Martin Luther King, Jr.", "Martin Luther King", true)]
    [InlineData("Charlotte Brontë", "Emily Bronte", false)]
    [InlineData("Melville", "Herman Melville", false)]
    public void People_match_however_the_name_is_written(string wanted, string person, bool expected) =>
        CatalogNames.AnyPersonMatches(wanted, [person]).Should().Be(expected);

    [Fact]
    public void Two_books_sharing_a_main_title_are_not_guessed_between()
    {
        var books = new[] { Book("1", "Saga: First Part"), Book("2", "Saga: Second Part") };

        BookMatcher.Pick(new BookQuery { Title = "Saga", Author = "Ann Author" }, books).Should().BeNull();
    }

    [Fact]
    public void A_doubled_record_loses_to_the_one_readers_use()
    {
        var books = new[]
        {
            Book("copy", "Frankenstein") with { FirstPublishedYear = 2017, RatingCount = 1 },
            Book("real", "Frankenstein; or, The Modern Prometheus") with { FirstPublishedYear = 1818, RatingCount = 238 },
        };

        BookMatcher.Pick(new BookQuery { Title = "Frankenstein", Author = "Ann Author", Year = 2017 }, books)!.ProviderId.Should().Be("real");
    }

    [Fact]
    public void Without_an_author_a_title_needs_its_year()
    {
        var books = new[] { Book("1", "Emma") with { FirstPublishedYear = 1815 } };

        BookMatcher.Pick(new BookQuery { Title = "Emma" }, books).Should().BeNull();
        BookMatcher.Pick(new BookQuery { Title = "Emma", Year = 1990 }, books).Should().BeNull();
        BookMatcher.Pick(new BookQuery { Title = "Emma", Year = 1815 }, books)!.ProviderId.Should().Be("1");
    }

    [Fact]
    public void The_narration_is_the_one_with_the_same_narrator_or_the_nearest_length()
    {
        var books = new[]
        {
            Book("short", "Emma") with { Narrators = [new BookPerson("Nat Reader")], Duration = TimeSpan.FromHours(4) },
            Book("long", "Emma") with { Narrators = [new BookPerson("Viv Voice")], Duration = TimeSpan.FromHours(16) },
        };
        var query = new BookQuery { Title = "Emma", Author = "Ann Author" };

        BookMatcher.Pick(query with { Duration = TimeSpan.FromHours(15.8) }, books)!.ProviderId.Should().Be("long");
        BookMatcher.Pick(query with { Narrator = "Nat Reader" }, books)!.ProviderId.Should().Be("short");
        BookMatcher.Pick(query with { Narrator = "Someone Else" }, books).Should().BeNull();
    }

    [Fact]
    public void A_comic_run_is_chosen_by_its_year_and_never_guessed()
    {
        var runs = new[] { Run("1961", 1961), Run("2018", 2018) };
        var query = new ComicSeriesQuery { Name = "Space Family" };

        ComicMatcher.Pick(query with { YearBegan = 2018 }, runs)!.ProviderId.Should().Be("2018");
        ComicMatcher.Pick(query with { YearBegan = 2017 }, runs)!.ProviderId.Should().Be("2018");
        ComicMatcher.Pick(query with { YearBegan = 1998 }, runs).Should().BeNull();
        ComicMatcher.Pick(query, runs).Should().BeNull();
    }

    [Fact]
    public void A_collected_edition_and_its_series_from_the_same_year_are_told_apart()
    {
        var runs = new[] { Run("single", 2018) with { SeriesType = "Single Issue" }, Run("trade", 2018) with { SeriesType = "Trade Paperback" } };
        var query = new ComicSeriesQuery { Name = "Space Family", YearBegan = 2018 };

        ComicMatcher.Pick(query, runs)!.ProviderId.Should().Be("single");
        ComicMatcher.Pick(query with { IsCollectedEdition = true }, runs)!.ProviderId.Should().Be("trade");
    }

    [Theory]
    [InlineData("001", "1")]
    [InlineData("#12", "12")]
    [InlineData("0", "0")]
    [InlineData("000", "0")]
    [InlineData("0.5", "0.5")]
    [InlineData("½", "½")]
    [InlineData("012AU", "12AU")]
    [InlineData(" ", null)]
    public void Issue_numbers_lose_their_padding(string number, string? expected) => ComicMatcher.IssueNumber(number).Should().Be(expected);

    [Theory]
    [InlineData("978-0-14-243724-7", "9780142437247")]
    [InlineData("ISBN 0142437247", "0142437247")]
    [InlineData("080442957x", "080442957X")]
    [InlineData("9780142437248", null)]
    [InlineData("1234567890123", null)]
    [InlineData("", null)]
    public void Only_a_real_isbn_is_used(string isbn, string? expected) => Isbns.Clean(isbn).Should().Be(expected);

    [Fact]
    public void Html_becomes_plain_paragraphs()
    {
        CatalogText.FromHtml("<p>One &amp; <i>two</i>.</p><table><tr><td>List</td></tr></table><p>Three<br/>four, 1 < 2</p>")
            .Should().Be("One & two.\n\nThree\nfour, 1 < 2");
    }

    [Fact]
    public void Text_too_tangled_to_clean_is_still_returned()
    {
        CatalogText.FromHtml(string.Concat(Enumerable.Repeat("<table>", 200_000)) + "The end").Should().Be("The end");
    }

    [Fact]
    public void Markdown_loses_its_links_and_source_notes()
    {
        CatalogText.FromMarkdown("Wrote *Moby Dick* and [Typee](http://x.test). ([Source][1].)\r\n\r\n[1]:http://x.test/a")
            .Should().Be("Wrote Moby Dick and Typee.");
    }

    private static BookMetadata Book(string id, string title) => new() { ProviderId = id, Title = title, Authors = [new BookPerson("Ann Author")] };

    private static ComicSeriesMetadata Run(string id, int year) => new() { ProviderId = id, Name = "Space Family", YearBegan = year };
}
