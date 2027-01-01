using Vora.Application.Media;
using Vora.Application.Recommendations.Reading;
using Vora.Application.SmartLists;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Ai;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadingTasteTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IAsyncLifetime
{
    private static readonly DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Guid _reader = Guid.NewGuid();
    private readonly MediaLibrary _ebooks = new() { Id = Guid.NewGuid(), Name = "E", Type = LibraryType.EBook, FolderPaths = ["/e"] };
    private readonly MediaLibrary _audiobooks = new() { Id = Guid.NewGuid(), Name = "A", Type = LibraryType.Audiobook, FolderPaths = ["/a"] };
    private readonly MediaLibrary _comics = new() { Id = Guid.NewGuid(), Name = "C", Type = LibraryType.Comic, FolderPaths = ["/c"] };
    private readonly List<object> _rows = [];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        if (!PostgresDatabase.IsConfigured) return;
        await using var db = database.NewContext();
        db.AddRange(_ebooks, _audiobooks, _comics, new UserProfile { Id = _reader, Name = "R", User = new User { DisplayName = _tag, Email = _tag + "@example.com", PasswordHash = "x" } });
        await db.SaveChangesAsync(Token);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Actor Person(string name) => new() { Name = $"{name} {_tag}" };

    private Book Book(string title, BookFormat format = BookFormat.EBook, Actor? author = null, List<string>? genres = null)
    {
        var book = new Book { Id = Guid.NewGuid(), Title = title, Format = format, LibraryId = format == BookFormat.EBook ? _ebooks.Id : _audiobooks.Id, GenreNames = genres };
        if (author != null) book.Cast.Add(new MediaCastMember { Actor = author, Roles = MediaCastRole.Author, MediaItem = book });
        _rows.Add(book);
        return book;
    }

    private (ComicSeries Series, List<ComicIssue> Issues) Comic(string title, int issues)
    {
        var series = new ComicSeries { Id = Guid.NewGuid(), Title = title, SeriesKey = title + _tag, LibraryId = _comics.Id };
        var run = new ComicRun { ComicSeries = series };
        var made = Enumerable.Range(1, issues).Select(i => new ComicIssue
        {
            Id = Guid.NewGuid(), Title = $"{title} #{i}", IssueKey = $"{i}", Number = $"{i}", ReadingOrder = i, LibraryId = _comics.Id, ComicSeries = series, ComicRun = run
        }).ToList();
        _rows.Add(series);
        _rows.AddRange(made);
        return (series, made);
    }

    private async Task SaveAsync()
    {
        await using var db = database.NewContext();
        db.AddRange(_rows);
        await db.SaveChangesAsync(Token);
    }

    private async Task<T> AskAsync<T>(Func<ReadingTasteRepository, Task<T>> ask)
    {
        await using var db = database.NewContext();
        return await ask(new ReadingTasteRepository(db));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Books_come_with_their_people_genres_and_what_the_profile_did_with_them()
    {
        var author = Person("Ada");
        var read = Book("Harbor Lights", author: author, genres: ["Mystery"]);
        var heard = Book("Salt Road", BookFormat.Audiobook);
        var liked = Book("Home");
        Book("Gone").MissingSince = Now;
        _rows.Add(new UserReadingState { ProfileId = _reader, MediaItemId = read.Id, IsFinished = true, Progress = 1, LastReadAt = Now.AddDays(-2), StartedAt = Now.AddDays(-3), UpdatedAt = Now.AddDays(-2) });
        _rows.Add(new UserMediaRating { ProfileId = _reader, MediaItemId = heard.Id, Rating = 9, RatedAt = Now.AddDays(-1) });
        _rows.Add(new ProfileFavorite { ProfileId = _reader, MediaItemId = liked.Id, AddedAt = Now.AddDays(-5) });
        _rows.Add(new ProfileFavorite { ProfileId = _reader, Actor = author, AddedAt = Now.AddDays(-5) });
        await SaveAsync();

        var facts = await AskAsync(r => r.GetFactsAsync(_reader, ReadingShelfKind.Book, Token));
        var mine = facts.Titles.Where(t => t.LibraryId == _ebooks.Id || t.LibraryId == _audiobooks.Id).ToList();

        mine.Select(t => (t.Title, t.Kind)).Should().BeEquivalentTo([("Harbor Lights", ReadingShelfKind.Book), ("Salt Road", ReadingShelfKind.Audiobook), ("Home", ReadingShelfKind.Book)]);
        var known = mine.Single(t => t.Id == read.Id);
        known.Topics.Should().Equal("Mystery");
        known.People.Should().Equal(author.Id);
        facts.FavoritePeople.Should().Equal(author.Id);
        facts.Marks.Should().BeEquivalentTo([
            new ReadingMark(read.Id, true, Now.AddDays(-2), null, null, false),
            new ReadingMark(heard.Id, false, null, 9, Now.AddDays(-1), false),
            new ReadingMark(liked.Id, false, null, null, null, true)
        ]);
        (await AskAsync(r => r.GetLastActivityAsync(_reader, Token))).Should().Be(Now.AddDays(-1));
        (await AskAsync(r => r.GetLastActivityAsync(Guid.NewGuid(), Token))).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_comic_series_takes_its_people_characters_and_progress_from_its_issues()
    {
        var writer = Person("Cy");
        var (series, issues) = Comic("Harbor Watch", 2);
        issues[0].Keywords = ["Mystery"];
        issues[1].Keywords = ["Mystery", "Sea Stories"];
        issues[1].Cast.Add(new MediaCastMember { Actor = writer, Roles = MediaCastRole.Writer, MediaItem = issues[1] });
        issues[0].Topics.Add(new ComicIssueTopic { ComicIssue = issues[0], ComicTopic = new ComicTopic { Name = "The Lamplighter", MatchKey = "lamplighter " + _tag, Kind = ComicTopicKind.Character } });
        issues[0].Topics.Add(new ComicIssueTopic { ComicIssue = issues[0], ComicTopic = new ComicTopic { Name = "Long Night", MatchKey = "long night " + _tag, Kind = ComicTopicKind.StoryArc } });
        _rows.Add(new UserReadingState { ProfileId = _reader, MediaItemId = issues[0].Id, PageIndex = 3, LastReadAt = Now });
        await SaveAsync();

        var facts = await AskAsync(r => r.GetFactsAsync(_reader, ReadingShelfKind.ComicSeries, Token));

        var known = facts.Titles.Single(t => t.Id == series.Id);
        known.Topics.Should().BeEquivalentTo("Mystery", "Sea Stories", "The Lamplighter");
        known.People.Should().Equal(writer.Id);
        facts.Marks.Should().Equal(new ReadingMark(series.Id, true, Now, null, null, false));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_nearest_titles_are_of_the_kind_and_library_asked_for_and_read_by_the_same_model()
    {
        var model = "model-" + _tag;
        var seed = Book("Seed");
        var near = Book("Near");
        var nearer = Book("Nearer");
        var heard = Book("Heard", BookFormat.Audiobook);
        var far = Book("Far");
        var stale = Book("Stale");
        void Embed(Book book, float x, float y, string by) => _rows.Add(new MediaItemEmbedding { MediaItemId = book.Id, Model = by, Embedding = new Pgvector.Vector(Vector(x, y)) });
        Embed(seed, 1, 0, model);
        Embed(near, 1, 0.5f, model);
        Embed(nearer, 1, 0.1f, model);
        Embed(heard, 1, 0.2f, model);
        Embed(far, -1, 0, model);
        Embed(stale, 1, 0, "other-" + _tag);
        await SaveAsync();

        (await AskAsync(r => r.GetNearestAsync(seed.Id, ReadingShelfKind.Book, _ebooks.Id, 10, Token))).Should().Equal(seed.Id, nearer.Id, near.Id);
        (await AskAsync(r => r.GetNearestAsync(Vector(1, 0), model, ReadingShelfKind.Audiobook, null, 10, Token))).Should().Equal(heard.Id);
        (await AskAsync(r => r.GetNearestAsync(Guid.NewGuid(), ReadingShelfKind.Book, null, 10, Token))).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Only_titles_the_viewer_may_open_outside_the_libraries_left_out_are_shown()
    {
        var (book, heard) = (Book("Book"), Book("Heard", BookFormat.Audiobook));
        await SaveAsync();
        Guid[] both = [book.Id, heard.Id];
        var limited = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_audiobooks.Id] };

        (await AskAsync(r => r.GetOpenableAsync(both, MediaAccessFilter.Everything, [], [], Token))).Should().BeEquivalentTo(both);
        (await AskAsync(r => r.GetOpenableAsync(both, limited, [], [], Token))).Should().Equal(heard.Id);
        (await AskAsync(r => r.GetOpenableAsync(both, MediaAccessFilter.Everything, [], [_audiobooks.Id], Token))).Should().Equal(book.Id);
        (await AskAsync(r => r.GetOpenableAsync(both, MediaAccessFilter.Everything, [_ebooks.Id], [], Token))).Should().Equal(book.Id);
        (await AskAsync(r => r.GetLibraryKindAsync(_comics.Id, Token))).Should().Be(ReadingShelfKind.ComicSeries);
        (await AskAsync(r => r.GetLibraryKindAsync(Guid.NewGuid(), Token))).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Books_and_comic_series_are_described_to_the_embedding_model_and_issues_are_not()
    {
        var book = Book("Harbor Lights", genres: ["Mystery"]);
        var (series, issues) = Comic("Harbor Watch", 2);
        issues[0].Overview = "A light goes out.";
        issues[0].Writers = "Cy Example";
        issues[1].Overview = "It comes back.";
        issues[1].Keywords = ["Sea Stories"];
        issues[1].Topics.Add(new ComicIssueTopic { ComicIssue = issues[1], ComicTopic = new ComicTopic { Name = "The Lamplighter", MatchKey = "lamplighter " + _tag, Kind = ComicTopicKind.Character } });
        await SaveAsync();

        await using var db = database.NewContext();
        var items = (await new OpenAiRecommendationRepository(db).GetMediaItemsMissingEmbeddingsAsync(1000, "model-" + _tag)).ToDictionary(i => i.Id);

        items[book.Id].Genres.Should().Equal("Mystery");
        items[series.Id].Genres.Should().Equal("Sea Stories", "The Lamplighter");
        items[series.Id].Overview.Should().Be("A light goes out.");
        items[series.Id].Cast.Should().Equal("Cy Example");
        items.Should().NotContainKeys(issues.Select(i => i.Id));
    }

    private static float[] Vector(float x, float y)
    {
        var vector = new float[1536];
        vector[0] = x;
        vector[1] = y;
        return vector;
    }
}
