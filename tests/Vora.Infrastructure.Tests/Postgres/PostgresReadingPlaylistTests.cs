using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Media.SmartPlaylists;
using Vora.Application.Playlists;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Playlists;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingPlaylistTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IAsyncLifetime
{
    private static readonly PlaylistAccessFilter Everything = new() { ReadingTypes = PlaylistMediaTypes.Reading };
    private static readonly PlaylistAccessFilter OlderApp = new();

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _reader = Guid.NewGuid();
    private readonly Guid _other = Guid.NewGuid();
    private readonly MediaLibrary _ebooks = new() { Id = Guid.NewGuid(), Name = "E", Type = LibraryType.EBook, FolderPaths = ["/e"] };
    private readonly MediaLibrary _audiobooks = new() { Id = Guid.NewGuid(), Name = "A", Type = LibraryType.Audiobook, FolderPaths = ["/a"] };
    private readonly MediaLibrary _comics = new() { Id = Guid.NewGuid(), Name = "C", Type = LibraryType.Comic, FolderPaths = ["/c"] };
    private readonly MediaLibrary _films = new() { Id = Guid.NewGuid(), Name = "M", Type = LibraryType.Movie, FolderPaths = ["/m"] };
    private readonly List<object> _rows = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (!PostgresDatabase.IsConfigured) return;
        await using var db = database.NewContext();
        db.AddRange(_ebooks, _audiobooks, _comics, _films,
            new UserProfile { Id = _reader, Name = "R", User = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" } },
            new UserProfile { Id = _other, Name = "O", User = new User { DisplayName = _tag + "o", Email = _tag + "o@example.com", PasswordHash = "x" } });
        await db.SaveChangesAsync(Token);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Book Book(string title, BookFormat format = BookFormat.EBook, Action<Book>? change = null)
    {
        var book = new Book { Id = Guid.NewGuid(), Title = title, Format = format, LibraryId = format == BookFormat.EBook ? _ebooks.Id : _audiobooks.Id };
        change?.Invoke(book);
        _rows.Add(book);
        return book;
    }

    private List<ComicIssue> Comic(string title, int issues)
    {
        var series = new ComicSeries { Id = Guid.NewGuid(), Title = title, SeriesKey = title + _tag, LibraryId = _comics.Id };
        var run = new ComicRun { ComicSeries = series };
        var made = Enumerable.Range(1, issues).Select(i => new ComicIssue
        {
            Id = Guid.NewGuid(), Title = $"{title} #{i}", IssueKey = $"{i}", Number = $"{i}", SortNumber = i, ReadingOrder = i, LibraryId = _comics.Id, ComicSeries = series, ComicRun = run
        }).ToList();
        _rows.Add(series);
        _rows.AddRange(made);
        return made;
    }

    private void Read(MediaItem title, double progress, bool finished = false) =>
        _rows.Add(new UserReadingState { ProfileId = _reader, MediaItem = title, Progress = progress, IsFinished = finished, LastReadAt = DateTime.UtcNow });

    private async Task SaveAsync()
    {
        await using var db = database.NewContext();
        db.AddRange(_rows);
        await db.SaveChangesAsync(Token);
    }

    private async Task<T> ManageAsync<T>(Func<PlaylistManager, Task<T>> ask)
    {
        await using var db = database.NewContext();
        return await ask(new PlaylistManager(new PlaylistRepository(db), new NoImages(), Titles(db)));
    }

    private static ReadingTitles Titles(VoraDbContext db)
    {
        var (books, comics, reading, notifier) = (new BookRepository(db, new CatalogCredits([], [])), new ComicRepository(db, new CatalogCredits([], [])), new ReadingStateRepository(db), Substitute.For<IClientNotifier>());
        return new ReadingTitles(books, comics, new ReadingManager(books, reading, Substitute.For<IReadingWatchlist>(), notifier), new ComicReadingManager(comics, reading, Substitute.For<IReadingWatchlist>(), notifier));
    }

    private sealed class NoImages : IPlaylistImageStore
    {
        public Task<string?> SaveAsync(Guid playlistId, byte[] bytes) => Task.FromResult<string?>(null);
        public void Delete(string? imageUrl) { }
    }

    private Task<Guid> ListAsync(PlaylistMediaType type, params Guid[] ids) =>
        ManageAsync(m => m.CreatePlaylistWithItemsAsync(_reader, type.ToString(), null, type, ids));

    private async Task<List<Guid>> SmartAsync(PlaylistMediaType type, SmartPlaylistSortBy sort, params SmartPlaylistRule[] rules)
    {
        await using var db = database.NewContext();
        var definition = new SmartPlaylistDefinition { SortBy = sort, Root = new SmartPlaylistRuleGroup { Rules = [.. rules] } };
        var evaluator = new SmartPlaylistEvaluator(db);
        var items = await evaluator.EvaluateAsync(definition, type, _reader, Everything);
        (await evaluator.CountAsync(definition, type, _reader, Everything)).Should().Be(items.Count);
        (await evaluator.CountAsync(definition, type, _reader, OlderApp)).Should().Be(0);
        return items.Select(i => i.Id).ToList();
    }

    private static SmartPlaylistRule Rule(SmartPlaylistField field, SmartPlaylistOperator op, string? value = null, string? second = null) =>
        new() { Field = field, Operator = op, Value = value, SecondValue = second };

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_reading_list_keeps_its_order_and_shows_how_far_each_book_is()
    {
        var (first, second) = (Book("First", change: b => b.PosterUrl = "/one.jpg"), Book("Second"));
        Read(first, 1, finished: true);
        Read(second, 0.4);
        await SaveAsync();

        var id = await ListAsync(PlaylistMediaType.Books, second.Id, first.Id);
        var list = await ManageAsync(m => m.GetPlaylistDetailsAsync(id, _reader, Everything));

        list.Should().NotBeNull();
        list?.Items.Select(i => i.Title).Should().Equal("Second", "First");
        list?.Items.Select(i => i.IsPlayed).Should().Equal(false, true);
        list?.Items.Select(i => i.Book?.Progress).Should().Equal(0.4, 1);
        list?.Items.Select(i => i.Type).Should().AllBe("Book");
        list?.PosterUrls.Should().Equal($"{DrawnCoverAddress.Prefix}{second.Id}{DrawnCoverAddress.Extension}", "/one.jpg");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_playlist_takes_only_titles_of_its_own_type()
    {
        var (book, heard) = (Book("Book"), Book("Heard", BookFormat.Audiobook));
        var issue = Comic("Comic", 1)[0];
        var film = new Movie { Id = Guid.NewGuid(), Title = "Film", LibraryId = _films.Id };
        _rows.Add(film);
        await SaveAsync();
        Guid[] all = [book.Id, heard.Id, issue.Id, issue.ComicSeries.Id, film.Id];

        foreach (var (type, fits) in new[] { (PlaylistMediaType.Books, book.Id), (PlaylistMediaType.Audiobooks, heard.Id), (PlaylistMediaType.Comics, issue.Id), (PlaylistMediaType.Mixed, film.Id) })
        {
            var id = await ListAsync(type, all);
            (await ManageAsync(m => m.GetPlaylistDetailsAsync(id, _reader, Everything)))?.Items.Select(i => i.MediaItemId).Should().Equal(fits);

            var empty = await ListAsync(type);
            foreach (var title in all) (await ManageAsync(m => m.AddToPlaylistAsync(empty, _reader, title, Everything))).Should().Be(title == fits);
        }
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task An_app_that_cannot_show_reading_playlists_never_hears_of_them()
    {
        var book = Book("Book");
        await SaveAsync();
        var id = await ListAsync(PlaylistMediaType.Books, book.Id);
        var ordinary = await ListAsync(PlaylistMediaType.Movies);
        await ManageAsync(m => m.SetSharedAsync(id, _reader, true));

        (await ManageAsync(m => m.GetPlaylistsAsync(_reader, OlderApp))).Select(p => p.Id).Should().Equal(ordinary);
        (await ManageAsync(m => m.GetPlaylistsAsync(_reader, Everything))).Select(p => p.Id).Should().BeEquivalentTo([id, ordinary]);
        (await ManageAsync(m => m.GetSharedByOthersAsync(_other, OlderApp))).Should().NotContain(p => p.Id == id);
        (await ManageAsync(m => m.GetSharedByOthersAsync(_other, Everything))).Should().Contain(p => p.Id == id);
        (await ManageAsync(m => m.GetPlaylistDetailsAsync(id, _reader, OlderApp))).Should().BeNull();
        (await ManageAsync(m => m.CopyPlaylistAsync(id, _other, OlderApp))).Should().BeNull();
        (await ManageAsync(m => m.CopyPlaylistAsync(id, _other, Everything))).Should().NotBeNull();
    }

    [Theory(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    [InlineData(PlaylistMediaType.Books)]
    [InlineData(PlaylistMediaType.Comics)]
    public async Task Marking_a_list_unread_starts_every_title_over_for_that_profile_only(PlaylistMediaType type)
    {
        MediaItem[] titles = type == PlaylistMediaType.Comics ? [.. Comic("Comic", 2)] : [Book("One"), Book("Two")];
        Read(titles[0], 1, finished: true);
        Read(titles[1], 0.4);
        _rows.Add(new UserReadingState { ProfileId = _other, MediaItem = titles[0], Progress = 1, IsFinished = true, LastReadAt = DateTime.UtcNow });
        await SaveAsync();
        var ids = titles.Select(t => t.Id).ToList();
        var id = await ListAsync(type, [.. ids]);

        (await ManageAsync(m => m.MarkAllUnplayedAsync(id, _reader, Everything))).Should().BeTrue();

        await using var db = database.NewContext();
        var states = await db.UserReadingStates.Where(s => ids.Contains(s.MediaItemId)).ToListAsync(Token);
        states.Where(s => s.ProfileId == _reader).Should().HaveCount(2).And.OnlyContain(s => !s.IsFinished && s.Progress == 0);
        states.Single(s => s.ProfileId == _other).IsFinished.Should().BeTrue();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_shared_reading_list_shows_a_viewer_only_what_they_may_open()
    {
        var (gentle, grim) = (Book("Gentle", change: b => b.ContentRating = "All Ages"), Book("Grim", change: b => b.ContentRating = "Adult"));
        await SaveAsync();
        var id = await ListAsync(PlaylistMediaType.Books, grim.Id, gentle.Id);
        await ManageAsync(m => m.SetSharedAsync(id, _reader, true));
        var child = Everything with { Reading = new MediaAccessFilter { AllowedBookRatings = ["All Ages"] } };

        (await ManageAsync(m => m.GetPlaylistDetailsAsync(id, _other, child)))?.Items.Select(i => i.MediaItemId).Should().Equal(gentle.Id);
        (await ManageAsync(m => m.GetSharedByOthersAsync(_other, child))).Single(p => p.Id == id).ItemCount.Should().Be(1);
        (await ManageAsync(m => m.AddToPlaylistAsync(id, _reader, grim.Id, child))).Should().BeFalse();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Smart_rules_find_books_by_who_wrote_them_what_they_are_about_and_how_far_they_are()
    {
        var series = new BookSeries { Name = "Harbor " + _tag, MatchKey = "harbor " + _tag };
        var two = Book("Alpha", change: b => { b.Series = series; b.SeriesPosition = 2; b.Authors = "Ann Example, Bo Sample"; b.GenreNames = ["Mystery", "Sea Stories"]; b.ReleaseDate = new DateOnly(1994, 1, 1); });
        var one = Book("Zulu", change: b => { b.Series = series; b.SeriesPosition = 1; b.Authors = "Ann Example"; b.PageCount = 320; });
        var loose = Book("Middle", change: b => b.Language = "fr");
        Read(one, 1, finished: true);
        Read(two, 0.3);
        _rows.Add(new ProfileFavorite { ProfileId = _reader, MediaItem = two });
        await SaveAsync();

        var library = Rule(SmartPlaylistField.LibraryId, SmartPlaylistOperator.Equals, _ebooks.Id.ToString());
        Task<List<Guid>> Find(params SmartPlaylistRule[] rules) => SmartAsync(PlaylistMediaType.Books, SmartPlaylistSortBy.Series, [library, .. rules]);

        (await Find(Rule(SmartPlaylistField.Series, SmartPlaylistOperator.Equals, "harbor " + _tag))).Should().Equal(one.Id, two.Id);
        (await Find(Rule(SmartPlaylistField.Author, SmartPlaylistOperator.Contains, "bo sample"))).Should().Equal(two.Id);
        (await Find(Rule(SmartPlaylistField.Genre, SmartPlaylistOperator.Equals, "mystery"))).Should().Equal(two.Id);
        (await Find(Rule(SmartPlaylistField.Genre, SmartPlaylistOperator.NotContains, "mystery"))).Should().BeEquivalentTo([one.Id, loose.Id]);
        (await Find(Rule(SmartPlaylistField.Year, SmartPlaylistOperator.Between, "1990", "1999"))).Should().Equal(two.Id);
        (await Find(Rule(SmartPlaylistField.IsFinished, SmartPlaylistOperator.Equals, "false"))).Should().BeEquivalentTo([two.Id, loose.Id]);
        (await Find(Rule(SmartPlaylistField.InProgress, SmartPlaylistOperator.Equals, "true"))).Should().Equal(two.Id);
        (await Find(Rule(SmartPlaylistField.IsFavorite, SmartPlaylistOperator.Equals, "true"))).Should().Equal(two.Id);
        (await Find(Rule(SmartPlaylistField.SeriesNumber, SmartPlaylistOperator.GreaterThan, "1"))).Should().Equal(two.Id);
        (await Find(Rule(SmartPlaylistField.PageCount, SmartPlaylistOperator.GreaterThan, "300"))).Should().Equal(one.Id);
        (await Find(Rule(SmartPlaylistField.Language, SmartPlaylistOperator.Equals, "FR"))).Should().Equal(loose.Id);
        (await Find(Rule(SmartPlaylistField.LastPlayedAt, SmartPlaylistOperator.InLastDays, "7"))).Should().Equal(one.Id, two.Id);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Smart_rules_find_comics_by_story_arc_and_read_them_in_order()
    {
        var issues = Comic("Tide " + _tag, 11);
        var arc = new ComicTopic { Name = "Low Water", MatchKey = "low water " + _tag, Kind = ComicTopicKind.StoryArc };
        foreach (var issue in new[] { issues[10], issues[1] }) issue.Topics.Add(new ComicIssueTopic { ComicIssue = issue, ComicTopic = arc });
        issues[1].Writers = "Cy Example";
        await SaveAsync();

        (await SmartAsync(PlaylistMediaType.Comics, SmartPlaylistSortBy.Series, Rule(SmartPlaylistField.Series, SmartPlaylistOperator.Equals, "tide " + _tag))).Should().Equal(issues.Select(i => i.Id));
        (await SmartAsync(PlaylistMediaType.Comics, SmartPlaylistSortBy.Series, Rule(SmartPlaylistField.Series, SmartPlaylistOperator.Contains, _tag), Rule(SmartPlaylistField.StoryArc, SmartPlaylistOperator.Equals, "Low Water"))).Should().Equal(issues[1].Id, issues[10].Id);
        (await SmartAsync(PlaylistMediaType.Comics, SmartPlaylistSortBy.Title, Rule(SmartPlaylistField.Series, SmartPlaylistOperator.Contains, _tag), Rule(SmartPlaylistField.Author, SmartPlaylistOperator.Contains, "cy"))).Should().Equal(issues[1].Id);
    }

    [Theory(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    [InlineData(PlaylistMediaType.Books)]
    [InlineData(PlaylistMediaType.Audiobooks)]
    [InlineData(PlaylistMediaType.Comics)]
    public async Task Every_order_can_be_asked_for(PlaylistMediaType type)
    {
        Book("Book");
        Book("Heard", BookFormat.Audiobook, b => b.LengthSeconds = 60);
        Comic("Comic", 1);
        await SaveAsync();

        foreach (var sort in Enum.GetValues<SmartPlaylistSortBy>()) (await SmartAsync(type, sort)).Should().NotBeEmpty();
    }
}
