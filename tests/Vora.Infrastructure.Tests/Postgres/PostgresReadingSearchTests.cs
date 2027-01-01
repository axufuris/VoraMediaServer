using Vora.Application.Books.Details;
using Vora.Application.Media;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingSearchTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private readonly string _tag = string.Concat(Guid.NewGuid().ToString("N")[..8].Select(c => "bcdfghjklmpqrvwx"[Convert.ToInt32(c.ToString(), 16)]));
    private readonly Guid _ebooks = Guid.NewGuid();
    private readonly Guid _audiobooks = Guid.NewGuid();
    private readonly Guid _comics = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ReadingSearchViewer Viewer(bool ebooks = true, bool audiobooks = true, bool comics = true, MediaAccessFilter? access = null) =>
        new(null, access ?? MediaAccessFilter.Everything, ebooks, audiobooks, comics);

    private async Task SeedAsync()
    {
        await using var db = database.NewContext();
        var series = new BookSeries { Name = "Tideline " + _tag, MatchKey = "tideline " + _tag };
        var author = new Actor { Name = "Ada " + _tag };
        var narrator = new Actor { Name = "Nat " + _tag };
        var penciller = new Actor { Name = "Ben " + _tag };
        db.AddRange(
            new MediaLibrary { Id = _ebooks, Name = "E " + _tag, Type = LibraryType.EBook, FolderPaths = ["/e"] },
            new MediaLibrary { Id = _audiobooks, Name = "A " + _tag, Type = LibraryType.Audiobook, FolderPaths = ["/a"] },
            new MediaLibrary { Id = _comics, Name = "C " + _tag, Type = LibraryType.Comic, FolderPaths = ["/c"] },
            series, author, narrator, penciller);

        Book Add(string title, Guid library, BookFormat format, params (Actor Person, MediaCastRole Role)[] people)
        {
            var book = new Book { Title = title, LibraryId = library, Format = format, Authors = author.Name };
            foreach (var (person, role) in people) book.Cast.Add(new MediaCastMember { Actor = person, Roles = role, MediaItem = book });
            db.Books.Add(book);
            return book;
        }

        var first = Add($"Salt Road {_tag}", _ebooks, BookFormat.EBook, (author, MediaCastRole.Author));
        first.Series = series;
        first.SeriesPosition = 1;
        first.Isbn = "9780306406157";
        Add($"The Salt Road Home {_tag}", _ebooks, BookFormat.EBook, (author, MediaCastRole.Author));
        var heard = Add($"Salt Road {_tag}", _audiobooks, BookFormat.Audiobook, (author, MediaCastRole.Author), (narrator, MediaCastRole.Narrator));
        heard.Narrators = narrator.Name;
        heard.Asin = "B0" + _tag.ToUpperInvariant();

        var comic = new ComicSeries { Title = $"Salt Harbor {_tag}", SeriesKey = "salt harbor " + _tag, LibraryId = _comics };
        var run = new ComicRun { ComicSeries = comic };
        db.AddRange(comic, run);
        for (var number = 1; number <= 12; number++)
        {
            var issue = new ComicIssue { Title = $"{comic.Title} #{number}", IssueKey = number.ToString(), LibraryId = _comics, ComicSeries = comic, ComicRun = run, Number = number.ToString(), ReadingOrder = number, StoryTitle = number == 7 ? $"Low Tide {_tag}" : null };
            issue.Cast.Add(new MediaCastMember { Actor = penciller, Roles = MediaCastRole.Penciller, MediaItem = issue });
            db.ComicIssues.Add(issue);
        }
        await db.SaveChangesAsync(Token);
    }

    private async Task<List<string>> BooksAsync(string text, BookFormat format, MediaAccessFilter? access = null)
    {
        await using var db = database.NewContext();
        return (await new BookRepository(db, new CatalogCredits([], [])).SearchAsync(text, format, null, access ?? MediaAccessFilter.Everything, 10, Token)).Select(b => b.Title).ToList();
    }

    private async Task<List<ComicSearchResultVM>> ComicsAsync(string text)
    {
        await using var db = database.NewContext();
        return await new ComicRepository(db, new CatalogCredits([], [])).SearchAsync(text, null, MediaAccessFilter.Everything, 10, Token);
    }

    private async Task<List<BookPersonSearchResultVM>> PeopleAsync(string text, ReadingSearchViewer viewer)
    {
        await using var db = database.NewContext();
        return await new SearchRepository(db).SearchBookPeopleAsync(text, 10, viewer, Token);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Books_are_found_by_title_people_series_and_number()
    {
        await SeedAsync();
        var road = $"Salt Road {_tag}";
        var home = $"The Salt Road Home {_tag}";

        (await BooksAsync("salt road " + _tag, BookFormat.EBook)).Should().Equal(road, home);
        (await BooksAsync("ada " + _tag, BookFormat.EBook)).Should().BeEquivalentTo(road, home);
        (await BooksAsync("tideline " + _tag, BookFormat.EBook)).Should().Equal(road);
        (await BooksAsync("978-0-306-40615-7", BookFormat.EBook)).Should().Contain(road).And.NotContain(home);
        (await BooksAsync("nat " + _tag, BookFormat.Audiobook)).Should().Equal(road);
        (await BooksAsync("b0" + _tag, BookFormat.Audiobook)).Should().Equal(road);
        (await BooksAsync("salt%" + _tag, BookFormat.EBook)).Should().BeEmpty();
        (await BooksAsync("salt road " + _tag, BookFormat.EBook, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_audiobooks] })).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Books_are_found_by_their_series_and_number()
    {
        await SeedAsync();
        await using (var db = database.NewContext())
        {
            var series = new BookSeries { Name = "Longshore " + _tag, MatchKey = "longshore " + _tag };
            db.Add(series);
            foreach (var (format, library) in new[] { (BookFormat.EBook, _ebooks), (BookFormat.Audiobook, _audiobooks) })
            {
                foreach (var (title, position) in new[] { ("Gulls", 2m), ("Between", 2.5m), ("Kelp", 12m), ($"Longshore {_tag} 125", 20m), ("Foam", 25m) })
                    db.Books.Add(new Book { Title = title, LibraryId = library, Format = format, Series = series, SeriesPosition = position, Authors = "Cy " + _tag });
            }
            db.Books.Add(new Book { Title = $"Longshore {_tag} 12", LibraryId = _ebooks, Format = BookFormat.EBook });
            await db.SaveChangesAsync(Token);
        }

        foreach (var format in new[] { BookFormat.EBook, BookFormat.Audiobook })
        {
            (await BooksAsync($"longshore {_tag} 2.5", format)).Should().Equal("Between");
            (await BooksAsync($"longshore {_tag}, book #2,5", format)).Should().Equal("Between");
            (await BooksAsync($"cy {_tag} 25", format)).First().Should().Be("Foam");
            (await BooksAsync($"longshore {_tag} 02", format)).Should().Equal("Gulls");
            (await BooksAsync($"longshore {_tag} 7", format)).Should().BeEmpty();
        }

        (await BooksAsync($"longshore {_tag} 12", BookFormat.Audiobook)).Should().Equal("Kelp", $"Longshore {_tag} 125");
        (await BooksAsync($"longshore {_tag} 12", BookFormat.EBook)).Should().Equal($"Longshore {_tag} 12", "Kelp", $"Longshore {_tag} 125");

        await using var read = database.NewContext();
        var page = await new BookRepository(read, new CatalogCredits([], [])).ListAsync(new() { LibraryId = _ebooks, Search = $"longshore {_tag} 2.5" }, null, MediaAccessFilter.Everything, Token);
        page.Items.Select(b => b.Title).Should().Equal("Between");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Comics_are_found_by_series_by_issue_number_and_by_story()
    {
        await SeedAsync();

        var series = (await ComicsAsync("salt harbor " + _tag)).Should().ContainSingle().Subject;
        (series.Kind, series.Issues, series.Unread).Should().Be((ComicSearchResultKind.Series, 12, 12));

        var twelve = (await ComicsAsync($"harbor {_tag} #12")).Should().ContainSingle().Subject;
        (twelve.Kind, twelve.Title, twelve.SeriesId).Should().Be((ComicSearchResultKind.Issue, $"Salt Harbor {_tag} #12", series.Id));

        (await ComicsAsync("low tide " + _tag)).Should().ContainSingle().Which.Title.Should().EndWith("#7");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task People_come_with_their_roles_and_the_library_that_holds_most_of_their_titles()
    {
        await SeedAsync();

        var ada = (await PeopleAsync("ada " + _tag, Viewer())).Should().ContainSingle().Subject;
        ada.Should().BeEquivalentTo(new { Roles = new[] { "Author" }, LibraryId = _ebooks, LibraryType = "EBook", Titles = 3 });
        var ben = (await PeopleAsync("ben " + _tag, Viewer())).Should().ContainSingle().Subject;
        ben.Should().BeEquivalentTo(new { Roles = new[] { "Penciller" }, LibraryId = _comics, Titles = 12 });
        (await PeopleAsync(_tag, Viewer())).Select(p => p.Name).Should().Equal("Ada " + _tag, "Ben " + _tag, "Nat " + _tag);

        (await PeopleAsync(_tag, Viewer(comics: false, audiobooks: false))).Select(p => p.Name).Should().Equal("Ada " + _tag);
        (await PeopleAsync("ben " + _tag, Viewer(access: new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_ebooks] }))).Should().BeEmpty();

        await using var db = database.NewContext();
        (await new SearchRepository(db).SearchActorsAsync(_tag, 10)).Should().BeEmpty();
    }
}
