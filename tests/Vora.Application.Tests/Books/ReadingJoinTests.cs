using Vora.Application.Books.Joining;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Tests.Books;

public class ReadingJoinTests
{
    private static readonly Guid Author = Guid.NewGuid();

    private static JoinableAuthor Person(string name, params string[] ids) => new(Guid.NewGuid(), name) { CatalogIds = ids.ToHashSet(), Books = 1 };

    private static IReadOnlyList<Join> Join(params JoinableAuthor[] authors) => AuthorJoins.Find(authors, (_, _) => false);

    private static JoinableSeries Series(string name, params (Guid? Work, decimal? Position)[] books) =>
        new(Guid.NewGuid(), name) { AuthorIds = new HashSet<Guid> { Author }, Books = books.Select(b => new PlacedBook(b.Work, b.Position)).ToList() };

    private static IReadOnlyList<Join> Join(params JoinableSeries[] series) => SeriesJoins.Find(series, (_, _) => false);

    [Theory]
    [InlineData("E. R. Burrows", "Edgar Burrows")]
    [InlineData("E. R. Burrows", "Edgar Rice Burrows")]
    [InlineData("Burrows, Edgar", "E.R. Burrows")]
    public void One_id_and_names_that_fit_make_one_author(string one, string other)
    {
        var (first, second) = (Person(one, "a|1") with { Books = 9 }, Person(other, "a|1", "b|2"));

        Join(first, second).Should().Equal(new Join(first.Id, second.Id));
    }

    [Theory]
    [InlineData("Jane Doyle", "James Doyle", "a|1", "a|1")]
    [InlineData("E. A. Burrows", "E. R. Burrows", "a|1", "a|1")]
    [InlineData("Currer Bell", "Charlotte Bronte", "a|1", "a|1")]
    [InlineData("J. Doyle", "James Doyle", "a|1", "a|2")]
    [InlineData("J. Doyle", "James Doyle", "a|1", "b|1")]
    public void Names_that_differ_or_different_ids_stay_apart(string one, string other, string firstId, string secondId) =>
        Join(Person(one, firstId), Person(other, secondId)).Should().BeEmpty();

    [Fact]
    public void Initials_that_fit_two_people_join_neither() =>
        Join(Person("J. Doyle", "a|1", "a|2"), Person("James Doyle", "a|1"), Person("John Doyle", "a|2")).Should().BeEmpty();

    [Fact]
    public void Authors_an_admin_set_on_both_sides_or_split_stay_apart_and_one_set_by_hand_is_the_one_kept()
    {
        var (first, second) = (Person("E. Burrows", "a|1") with { Books = 9 }, Person("Edgar Burrows", "a|1") with { IsSetByHand = true });

        Join(first, second).Should().Equal(new Join(second.Id, first.Id));
        Join(first with { IsSetByHand = true }, second).Should().BeEmpty();
        AuthorJoins.Find([first, second], (_, _) => true).Should().BeEmpty();
    }

    [Fact]
    public void A_catalog_id_goes_to_the_one_author_its_name_fits()
    {
        var (initials, other, twin) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var stored = CatalogAuthors.Stored([new BookPerson("Edgar Burrows", "1"), new BookPerson("No Id"), new BookPerson("Ann Lee", "2")]);

        CatalogAuthors.Identify(new Dictionary<Guid, string> { [initials] = "E. R. Burrows", [other] = "Pen Name" }, stored).Should().Equal((initials, "1"));
        CatalogAuthors.Identify(new Dictionary<Guid, string> { [initials] = "E. Burrows", [twin] = "Ed Burrows" }, stored).Should().BeEmpty();
    }

    [Fact]
    public void Series_that_differ_by_a_plural_join_when_their_numbers_fit()
    {
        var one = Series("Moon Diaries", (Guid.NewGuid(), 3), (Guid.NewGuid(), 1));
        var other = Series("The Moon Diary's", (Guid.NewGuid(), 4));
        var plural = Series("Moons Diaries", (Guid.NewGuid(), 4));

        Join(one, plural).Should().Equal(new Join(one.Id, plural.Id));
        Join(one, other).Should().BeEmpty();
        Join(one, plural with { Books = [new PlacedBook(Guid.NewGuid(), 3)] }).Should().BeEmpty();
        Join(one, plural with { Books = [new PlacedBook(Guid.NewGuid(), null)] }).Should().BeEmpty();
        Join(one, plural with { AuthorIds = new HashSet<Guid> { Guid.NewGuid() } }).Should().BeEmpty();
    }

    [Fact]
    public void A_single_word_that_differs_by_a_plural_needs_a_book_in_common()
    {
        var book = Guid.NewGuid();

        Join(Series("Wanderer", (Guid.NewGuid(), 1)), Series("Wanderers", (Guid.NewGuid(), 2))).Should().BeEmpty();
        Join(Series("Wanderer", (book, 1)), Series("Wanderers", (book, 1))).Should().HaveCount(1);
    }

    [Fact]
    public void A_name_with_another_series_in_front_joins_when_it_holds_the_same_books_at_the_same_numbers()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var listened = Series("Long Nights", (first, 1), (second, 2), (Guid.NewGuid(), 4));
        var read = Series("Harbor, Lights, Long Nights", (first, 1), (Guid.NewGuid(), 3));

        Join(read, listened).Should().Equal(new Join(listened.Id, read.Id));
        Join(listened, read with { Books = [new PlacedBook(first, 7)] }).Should().BeEmpty();
        Join(listened, read with { Books = [new PlacedBook(Guid.NewGuid(), 3)] }).Should().BeEmpty();
    }

    [Fact]
    public void A_series_inside_a_bigger_one_stays_its_own()
    {
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        Join(Series("Harbor", (first, 1), (second, 2)), Series("Harbor: Long Nights", (first, 1), (second, 2))).Should().BeEmpty();
    }

    [Fact]
    public void Series_an_admin_filled_on_both_sides_or_split_stay_apart()
    {
        var book = Guid.NewGuid();
        var (one, other) = (Series("Moon Diary", (book, 1)) with { IsSetByHand = true }, Series("Moons Diary", (book, 1)));

        Join(other, one).Should().Equal(new Join(one.Id, other.Id));
        Join(one, other with { IsSetByHand = true }).Should().BeEmpty();
        SeriesJoins.Find([one, other], (_, _) => true).Should().BeEmpty();
    }

    private static JoinableEdition Edition(BookFormat format, string title, params string[] ids) =>
        new(Guid.NewGuid(), Guid.NewGuid(), format) { AuthorId = Author, Titles = [title], WorkIds = ids };

    private static void Joined(bool expected, params JoinableEdition[] editions) => EditionJoins.Find(editions).Should().HaveCount(expected ? 1 : 0);

    [Fact]
    public void Ids_join_books_whatever_they_are_called_and_a_better_id_has_the_last_word()
    {
        var (read, listened) = (Edition(BookFormat.EBook, "whalehunt", "gr:1", "hc:5", "ol:W1"), Edition(BookFormat.Audiobook, "longvoyage"));

        EditionJoins.Find([read, listened with { WorkIds = ["GR:1", "ol:W2"] }]).Should().Equal(new Join(read.WorkId, listened.WorkId));
        Joined(true, read, listened with { WorkIds = ["hc:5"] });
        Joined(true, read, listened with { WorkIds = ["ol:W1"] });
        Joined(false, read, listened with { WorkIds = ["gr:2", "ol:W1"] });
        Joined(false, read, listened with { WorkIds = ["ol:W2"] });
        Joined(false, read with { IsSetByHand = true }, listened with { WorkIds = ["gr:1"] });
    }

    [Fact]
    public void Two_books_of_one_format_or_with_other_numbers_need_more_than_a_shared_catalog_record()
    {
        var series = Guid.NewGuid();
        var (one, other) = (Edition(BookFormat.EBook, "whalehunt", "ol:W1"), Edition(BookFormat.EBook, "longvoyage", "ol:W1"));

        Joined(false, one, other);
        Joined(true, one, other with { Titles = ["whalehunt"] });
        Joined(true, one with { WorkIds = ["gr:1"] }, other with { WorkIds = ["gr:1"] });
        Joined(false, one with { SeriesId = series, Position = 1 }, other with { Format = BookFormat.Audiobook, SeriesId = series, Position = 2 });
    }

    [Fact]
    public void Three_books_with_one_id_become_one()
    {
        var books = new[] { Edition(BookFormat.EBook, "one", "gr:1"), Edition(BookFormat.Audiobook, "two", "gr:1", "ol:W"), Edition(BookFormat.Audiobook, "two", "ol:W") };

        EditionJoins.Find(books).Should().Equal(new Join(books[0].WorkId, books[1].WorkId), new Join(books[0].WorkId, books[2].WorkId));
    }

    [Fact]
    public void Folder_and_title_join_the_two_formats_when_no_id_says_otherwise()
    {
        var (read, listened) = (Edition(BookFormat.EBook, "whalehunt"), Edition(BookFormat.Audiobook, "whalehunt"));
        var series = Guid.NewGuid();

        Joined(true, read, listened);
        Joined(true, read with { WorkIds = ["ol:W1"] }, listened with { WorkIds = ["gr:1"] });
        Joined(false, read with { WorkIds = ["ol:W1"] }, listened with { WorkIds = ["ol:W2"] });
        Joined(false, read, listened with { Format = BookFormat.EBook });
        Joined(false, read, listened with { AuthorId = Guid.NewGuid() });
        Joined(false, read, listened, Edition(BookFormat.Audiobook, "whalehunt"));
        Joined(false, read with { SeriesId = series, Position = 1 }, listened with { SeriesId = series, Position = 2 });
        Joined(false, read with { SeriesId = series, Position = 1 }, Edition(BookFormat.Audiobook, "longvoyage") with { SeriesId = series, Position = 1 });
    }

    [Fact]
    public void A_folder_gives_a_book_its_other_titles_without_numbers_notes_and_the_author()
    {
        string[] roots = ["/media/books", @"D:\Books"];

        BookFolders.TitlesOf("The Whale: A Novel", "Ann Lee", ["/media/books/Ann Lee/Sea Tales/Book 2 - The Long Voyage (2011) [Unabridged]/Ann Lee - The Whale.m4b"], roots)
            .Should().Equal("whaleanovel", "whale", "longvoyage");
        BookFolders.TitlesOf("Whale", "Ann Lee", [@"D:\Books\Ann Lee\01.m4b"], roots).Should().Equal("whale");
        BookFolders.Above("/elsewhere/a/b.epub", roots).Should().BeEmpty();
    }

    [Fact]
    public void Authors_whose_books_share_a_folder_join_when_their_names_fit_and_no_id_says_otherwise()
    {
        var folder = new HashSet<string> { "annlee" };
        var (one, other) = (Person("Ann Lee") with { Folders = folder, Books = 3 }, Person("A. Lee") with { Folders = folder });

        Join(one, other).Should().Equal(new Join(one.Id, other.Id));
        Join(one, Person("Bo Lee") with { Folders = folder }).Should().BeEmpty();
        Join(one with { CatalogIds = new HashSet<string> { "a|1" } }, other with { CatalogIds = new HashSet<string> { "a|2" } }).Should().BeEmpty();
        Join(one with { CatalogIds = new HashSet<string> { "a|1" } }, other with { CatalogIds = new HashSet<string> { "b|2" } }).Should().HaveCount(1);
    }

    [Fact]
    public void An_author_without_ids_never_bridges_two_whom_a_source_tells_apart()
    {
        var folder = new HashSet<string> { "annlee" };
        JoinableAuthor Known(string name, params string[] ids) => Person(name) with { Folders = folder, CatalogIds = ids.ToHashSet() };

        Join(Known("Ann Lee"), Known("A. Lee", "a|1"), Known("Ann M. Lee", "a|2")).Should().BeEmpty();
        Join(Known("Ann Lee", "a|1", "a|2"), Known("A. Lee", "a|1"), Known("Ann M. Lee", "a|2")).Should().HaveCount(2);
    }

    [Fact]
    public void A_series_split_by_hand_does_not_come_back_through_a_third_name()
    {
        var (one, two, three) = (Series("Long Nights", (Guid.NewGuid(), 1), (Guid.NewGuid(), 2)), Series("Long Night", (Guid.NewGuid(), 3)), Series("Long Nights Series", (Guid.NewGuid(), 4)));

        SeriesJoins.Find([one, two, three], (_, _) => false).Should().HaveCount(2);
        SeriesJoins.Find([one, two, three], (a, b) => a.Id != one.Id && b.Id != one.Id).Should().HaveCount(1);
    }

    [Fact]
    public void Series_in_one_folder_join_when_one_name_ends_with_the_other()
    {
        IReadOnlySet<string> In(string folder, string series) => SeriesJoins.FolderKey(folder, series) is { } key ? new HashSet<string> { key } : new HashSet<string>();
        var (one, other) = (Series("Long Nights", (Guid.NewGuid(), 1), (Guid.NewGuid(), 2)), Series("Harbor, Long Nights", (Guid.NewGuid(), 3)));
        var inner = Series("Harbor: Long Nights", (Guid.NewGuid(), 3));

        Join(one, other).Should().BeEmpty();
        Join(one with { Folders = In("Long Nights", one.Name) }, other with { Folders = In("Long Nights", other.Name) }).Should().HaveCount(1);
        Join(Series("Harbor", (Guid.NewGuid(), 1)) with { Folders = In("Harbor", "Harbor") }, inner with { Folders = In("Harbor", inner.Name) }).Should().BeEmpty();
    }

    [Fact]
    public void Only_books_that_could_join_something_are_asked_about_again()
    {
        KnownBook Book(string author, BookFormat format, Guid? work = null) => new(Guid.NewGuid(), Guid.NewGuid(), author, format, work ?? Guid.NewGuid());
        var pair = Guid.NewGuid();
        KnownBook[] nothingToJoin = [Book("Ann Lee", BookFormat.EBook), Book("Ann Lee", BookFormat.EBook), Book("Bo Ray", BookFormat.EBook, pair), Book("Bo Ray", BookFormat.Audiobook, pair), Book("Bo Ray", BookFormat.Audiobook)];
        KnownBook[] spelledTwice = [Book("E. Burrows", BookFormat.EBook), Book("Edgar Burrows", BookFormat.EBook)];
        KnownBook[] otherTitles = [Book("Cy Fox", BookFormat.EBook), Book("Cy Fox", BookFormat.Audiobook)];

        BooksToAskAgain.Find([.. nothingToJoin, .. spelledTwice, .. otherTitles]).Should().BeEquivalentTo([.. spelledTwice, .. otherTitles]);
    }
}
