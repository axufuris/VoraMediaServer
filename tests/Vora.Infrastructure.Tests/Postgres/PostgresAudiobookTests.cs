using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Books.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresAudiobookTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("vora-audiobooks-").FullName;
    private readonly Guid _libraryId = Guid.NewGuid();
    private DateTime _readAgainBefore = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly Files _files = new();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IBookArrivals _arrivals = Substitute.For<IBookArrivals>();

    private string Shelf => Path.Combine(_root, "books");
    private string Author => "Ada Example " + _tag;

    private sealed class Files : IAudiobookProbe, IAudiobookTagReader
    {
        public Dictionary<string, AudiobookTags> Tags { get; } = [];
        public Dictionary<string, List<AudioChapter>> Chapters { get; } = [];
        public int Reads;

        public Task<AudiobookFileFacts?> ReadAsync(string filePath, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Reads);
            var size = new FileInfo(filePath).Length;
            return Task.FromResult(size == 0 ? null : new AudiobookFileFacts(size, filePath.EndsWith(".mp3") ? "mp3" : "aac", 2, 64000, Chapters.GetValueOrDefault(filePath) ?? []));
        }

        public AudiobookTags Read(string filePath) => Tags.GetValueOrDefault(filePath) ?? AudiobookTags.None;
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Add(string relative, int seconds = 3600)
    {
        var path = Path.Combine(Shelf, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Shelf);
        File.WriteAllBytes(path, new byte[seconds]);
        return path;
    }

    private async Task SeedAsync(string? defaultAgeRating = null)
    {
        Directory.CreateDirectory(Shelf);
        await using var db = database.NewContext();
        var account = new User { Email = _tag + "@example.com", DisplayName = "Andy " + _tag };
        db.AddRange(
            new MediaLibrary { Id = _libraryId, Name = "Audiobooks " + _tag, Type = LibraryType.Audiobook, FolderPaths = [Shelf], DefaultAgeRating = defaultAgeRating },
            account,
            new UserProfile { Id = _profileId, Name = "Sam", UserId = account.Id });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private async Task<BookScanResult> ScanAsync(string? only = null)
    {
        var rules = Substitute.For<IReadingRulesHistory>();
        rules.InUseSinceAsync(ReadingRules.Books).Returns(_readAgainBefore);
        await using var db = database.NewContext();
        var media = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var reader = new AudiobookReader(_files, _files, new BookCoverStore(Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "artwork") }), NullLogger<BookCoverStore>.Instance), NullLogger<AudiobookReader>.Instance);
        var manager = new AudiobookScanManager(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), new SystemSettingsRepository(db), new BookScanRepository(db, media, new ReferenceWriteGate()),
            media, NoSeriesCanvases.Instance, reader, _notifier, _arrivals, new FileGenreFiller(new FileGenreRepository(db), NullLogger<FileGenreFiller>.Instance), rules, NullLogger<AudiobookScanManager>.Instance);
        return only == null
            ? await manager.ScanLibraryAsync(_libraryId, false, Substitute.For<ITaskProgressReporter>(), TestContext.Current.CancellationToken)
            : await manager.ScanFolderOfAsync(_libraryId, only, TestContext.Current.CancellationToken);
    }

    private async Task<List<Book>> BooksAsync()
    {
        await using var db = database.NewContext();
        return await db.Books.AsNoTracking().AsSplitQuery()
            .Include(b => b.MediaParts).Include(b => b.Series).Include(b => b.Cast).ThenInclude(c => c.Actor)
            .Where(b => b.LibraryId == _libraryId).OrderBy(b => b.Title).ToListAsync(TestContext.Current.CancellationToken);
    }

    private async Task<T> ReadAsync<T>(Func<BookRepository, ReadingManager, Task<T>> act)
    {
        await using var db = database.NewContext();
        var books = new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], []));
        return await act(books, new ReadingManager(books, new ReadingStateRepository(db), Substitute.For<Vora.Application.Watchlist.IReadingWatchlist>(), _notifier));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Files_read_before_the_rules_changed_are_read_once_more_by_an_ordinary_scan()
    {
        await SeedAsync();
        Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        (await ScanAsync()).Updated.Should().Be(0);

        _readAgainBefore = DateTime.UtcNow;
        await using var db = database.NewContext();
        var books = new BookScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate());
        (await books.GetLibrariesReadBeforeAsync(_readAgainBefore, TestContext.Current.CancellationToken)).Should().Contain(_libraryId);
        (await ScanAsync()).Updated.Should().Be(1);
        (await ScanAsync()).Updated.Should().Be(0);
        (await books.GetLibrariesReadBeforeAsync(_readAgainBefore, TestContext.Current.CancellationToken)).Should().NotContain(_libraryId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_file_in_a_hidden_working_folder_is_not_a_book()
    {
        await SeedAsync();
        var working = Add($"{Author}/The Long Road/.convert-work/5f0c/9d1e/01-converting.m4b");

        (await ScanAsync()).Added.Should().Be(0);
        (await ScanAsync(working)).Added.Should().Be(0);

        (await BooksAsync()).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_read_from_a_hidden_folder_before_moves_to_the_finished_file_with_its_place_and_loses_the_odd_series()
    {
        await SeedAsync();
        var finished = Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        var before = (await BooksAsync()).Single();
        await ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, before.Id, new ListeningUpdate(1200, 1.25, "Web"), MediaAccessFilter.Everything));
        var working = Add($"{Author}/The Long Road/.convert-work/5f0c/9d1e/01-converting.m4b");
        await using (var db = database.NewContext())
        {
            var series = new BookSeries { Name = "5f0c" + _tag, MatchKey = "5f0c" + _tag };
            db.Add(series);
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
            await db.Books.Where(b => b.Id == before.Id).ExecuteUpdateAsync(set => set.SetProperty(b => b.SeriesId, series.Id).SetProperty(b => b.IsSeriesFromFile, false), TestContext.Current.CancellationToken);
            await db.MediaParts.Where(p => p.FilePath == finished).ExecuteUpdateAsync(set => set.SetProperty(p => p.FilePath, working), TestContext.Current.CancellationToken);
        }

        await ScanAsync();

        var after = (await BooksAsync()).Should().ContainSingle().Subject;
        after.Id.Should().Be(before.Id);
        after.MissingSince.Should().BeNull();
        after.SeriesId.Should().BeNull();
        after.MediaParts.Single().FilePath.Should().Be(finished);
        var details = await ReadAsync((books, _) => books.GetDetailsAsync(after.Id, _profileId, MediaAccessFilter.Everything));
        details?.State.PositionSeconds.Should().Be(1200);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_no_file_source_or_admin_stands_behind_leaves_every_edition_whichever_is_read_first()
    {
        await SeedAsync();
        _files.Tags[Add($"{Author}/The Long Road - Nia Reader/a.m4b")] = new AudiobookTags { Album = "The Long Road", Authors = [Author], Narrators = ["Nia Reader"] };
        _files.Tags[Add($"{Author}/The Long Road - Oto Reader/b.m4b")] = new AudiobookTags { Album = "The Long Road", Authors = [Author], Narrators = ["Oto Reader"] };
        await ScanAsync();
        await GiveSeriesAsync();

        _readAgainBefore = DateTime.UtcNow;
        await ScanAsync();

        (await BooksAsync()).Should().HaveCount(2).And.OnlyContain(b => b.SeriesId == null);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_an_online_source_or_an_admin_gave_stays_and_the_other_edition_keeps_it_too()
    {
        await SeedAsync();
        _files.Tags[Add($"{Author}/The Long Road - Nia Reader/a.m4b")] = new AudiobookTags { Album = "The Long Road", Authors = [Author], Narrators = ["Nia Reader"] };
        _files.Tags[Add($"{Author}/The Long Road - Oto Reader/b.m4b")] = new AudiobookTags { Album = "The Long Road", Authors = [Author], Narrators = ["Oto Reader"] };
        _files.Tags[Add($"{Author}/Another Road/c.m4b")] = new AudiobookTags { Album = "Another Road", Authors = [Author] };
        await ScanAsync();
        await GiveSeriesAsync();
        await using (var db = database.NewContext())
        {
            var books = await db.Books.Where(b => b.LibraryId == _libraryId).ToListAsync(TestContext.Current.CancellationToken);
            db.CatalogLinks.Add(new CatalogLink { MediaItemId = books.Single(b => b.Narrators == "Nia Reader").Id, ProviderId = "test", ExternalId = "1", Supplied = [Vora.Application.Books.Details.BookDetail.Series], CheckedAt = DateTime.UtcNow });
            books.Single(b => b.Title == "Another Road").LockField(nameof(Book.Series));
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        _readAgainBefore = DateTime.UtcNow;
        await ScanAsync();

        (await BooksAsync()).Should().HaveCount(3).And.OnlyContain(b => b.SeriesId != null);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task An_online_source_is_asked_again_once_an_odd_series_is_gone()
    {
        await SeedAsync();
        Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        await GiveSeriesAsync();
        var id = (await BooksAsync()).Single().Id;
        await using var db = database.NewContext();
        db.CatalogLinks.Add(new CatalogLink { MediaItemId = id, ProviderId = "test", ExternalId = "1", CheckedAt = DateTime.UtcNow });
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        Task<List<Guid>> Due() => new BookDetailsRepository(db, new ReferenceWriteGate()).GetDueAsync(_libraryId, ["test"], DateTime.UtcNow.AddDays(-30), null, TestContext.Current.CancellationToken);
        (await Due()).Should().BeEmpty();

        _readAgainBefore = DateTime.UtcNow;
        await ScanAsync();

        (await Due()).Should().Equal(id);
    }

    private async Task GiveSeriesAsync()
    {
        await using var db = database.NewContext();
        var series = new BookSeries { Name = "5f0c" + _tag, MatchKey = "5f0c" + _tag };
        db.Add(series);
        foreach (var book in await db.Books.Where(b => b.LibraryId == _libraryId).ToListAsync(TestContext.Current.CancellationToken)) (book.SeriesId, book.IsSeriesFromFile) = (series.Id, false);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_description_the_file_no_longer_gives_is_taken_away()
    {
        await SeedAsync();
        var file = Add($"{Author}/The Long Road/book.m4b");
        _files.Tags[file] = AudiobookTags.None with { Description = "Track 1" };
        await ScanAsync();
        (await BooksAsync()).Single().Overview.Should().Be("Track 1");

        _files.Tags[file] = AudiobookTags.None;
        Add($"{Author}/The Long Road/book.m4b", 3700);
        await ScanAsync();

        (await BooksAsync()).Single().Overview.Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_genre_tag_is_kept_and_a_normal_scan_fills_in_books_scanned_before_without_probing_them()
    {
        await SeedAsync();
        _files.Tags[Add($"{Author}/The Long Road/book.m4b")] = AudiobookTags.None with { Genres = ["Audiobook", "Sea Stories"] };
        await ScanAsync();
        (await BooksAsync()).Single().GenreNames.Should().Equal("Sea Stories");

        await using (var db = database.NewContext())
        {
            await db.Books.Where(b => b.LibraryId == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(b => b.GenreNames, (List<string>?)null), TestContext.Current.CancellationToken);
        }
        var reads = _files.Reads;
        (await ScanAsync()).ChangedAnything.Should().BeFalse();

        _files.Reads.Should().Be(reads);
        (await BooksAsync()).Single().GenreNames.Should().Equal("Sea Stories");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_folder_of_parts_becomes_one_book_and_a_second_scan_changes_nothing()
    {
        await SeedAsync();
        Add($"{Author}/The Long Road/02 - Two.mp3", 200);
        Add($"{Author}/The Long Road/01 - One.mp3", 100);
        Add($"{Author}/The Long Road/10 - Ten.mp3", 300);

        var first = await ScanAsync();
        var reads = _files.Reads;
        var second = await ScanAsync();

        first.Added.Should().Be(1);
        second.ChangedAnything.Should().BeFalse();
        _files.Reads.Should().Be(reads);
        var book = (await BooksAsync()).Should().ContainSingle().Subject;
        book.Title.Should().Be("The Long Road");
        book.SortTitle.Should().Be("Long Road");
        book.LengthSeconds.Should().Be(600);
        book.Cast.Single().Actor.Name.Should().Be(Author);
        book.MediaParts.OrderBy(p => p.PartNumber).Select(p => Path.GetFileName(p.FilePath)).Should().Equal("01 - One.mp3", "02 - Two.mp3", "10 - Ten.mp3");
        var details = await ReadAsync((books, _) => books.GetDetailsAsync(book.Id, _profileId, MediaAccessFilter.Everything));
        details?.Chapters.Select(c => c.StartSeconds).Should().Equal(0, 100, 300);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_renamed_folder_keeps_the_book_and_the_place_in_it()
    {
        await SeedAsync();
        Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        var before = (await BooksAsync()).Single();
        await ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, before.Id, new ListeningUpdate(1200, 1.25, "Web"), MediaAccessFilter.Everything));

        Directory.Move(Path.Combine(Shelf, Author), Path.Combine(Shelf, "moved"));
        Directory.CreateDirectory(Path.Combine(Shelf, Author));
        Directory.Move(Path.Combine(Shelf, "moved", "The Long Road"), Path.Combine(Shelf, Author, "The Long Road (Unabridged)"));
        await ScanAsync();

        var after = (await BooksAsync()).Should().ContainSingle().Subject;
        after.Id.Should().Be(before.Id);
        after.MissingSince.Should().BeNull();
        after.MediaParts.Single().FilePath.Should().Contain("Unabridged");
        var details = await ReadAsync((books, _) => books.GetDetailsAsync(after.Id, _profileId, MediaAccessFilter.Everything));
        details?.State.PositionSeconds.Should().Be(1200);
        details?.State.PlaybackSpeed.Should().Be(1.25);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_taken_off_disk_goes_to_the_trash_and_one_file_rescans_only_its_folder()
    {
        await SeedAsync();
        var gone = Add($"{Author}/Gone/gone.m4b");
        var other = Add($"{Author}/Kept/kept.m4b");
        await ScanAsync();

        File.Delete(gone);
        File.WriteAllBytes(other, new byte[50]);
        var result = await ScanAsync(gone);

        result.Missing.Should().Be(1);
        result.Updated.Should().Be(0);
        (await BooksAsync()).Single(b => b.Title == "Gone").MissingSince.Should().NotBeNull();
        (await BooksAsync()).Single(b => b.Title == "Kept").LengthSeconds.Should().Be(3600);
        (await ScanAsync()).Updated.Should().Be(1);
        (await BooksAsync()).Single(b => b.Title == "Kept").LengthSeconds.Should().Be(50);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Two_narrations_are_one_entry_and_share_the_finished_mark()
    {
        await SeedAsync();
        _files.Tags[Add($"{Author}/The Long Road - Nia Reader/a.m4b")] = new AudiobookTags { Album = "The Long Road", Authors = [Author], Narrators = ["Nia Reader"] };
        _files.Tags[Add($"{Author}/The Long Road - Oto Reader/b.m4b")] = new AudiobookTags { Album = "The Long Road", Authors = [Author], Narrators = ["Oto Reader"] };
        await ScanAsync();

        var page = await ReadAsync((books, _) => books.ListAsync(new BookListQuery { LibraryId = _libraryId }, _profileId, MediaAccessFilter.Everything));
        var entry = page.Items.Should().ContainSingle().Subject;
        entry.Editions.Should().Be(2);
        var all = await BooksAsync();
        all.Should().HaveCount(2);

        await ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, all[0].Id, new ListeningUpdate(3590, null, null), MediaAccessFilter.Everything));
        var other = await ReadAsync((books, _) => books.GetDetailsAsync(all[1].Id, _profileId, MediaAccessFilter.Everything));
        other?.State.IsFinished.Should().BeTrue();
        other?.OtherEditions.Single().Id.Should().Be(all[0].Id);

        foreach (var role in new[] { BookPersonRole.Author, BookPersonRole.Narrator })
        {
            var people = await ReadAsync((books, _) => books.ListPeopleAsync(_libraryId, role, null, MediaAccessFilter.Everything));
            people.Should().HaveCount(role == BookPersonRole.Author ? 1 : 2);
        }
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Listening_records_one_history_entry_per_run_and_fills_continue_listening()
    {
        await SeedAsync();
        var path = Add($"{Author}/The Long Road/book.m4b");
        _files.Chapters[path] = [new AudioChapter(0, 1800, "Start"), new AudioChapter(1800, 3500, "Middle"), new AudioChapter(3500, 3600, "Closing Credits")];
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;
        Task<Vora.Application.Books.ViewModels.ReadingStateVM?> At(double seconds) =>
            ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, id, new ListeningUpdate(seconds, null, "Web"), MediaAccessFilter.Everything));
        Task<List<Vora.Application.Books.ViewModels.ContinueListeningBookVM>> Row() => ReadAsync((books, _) => books.GetUnfinishedAsync(_profileId, MediaAccessFilter.Everything, 10));

        await At(12);
        (await Row()).Should().BeEmpty();
        await At(900);
        await At(2000);
        (await Row()).Should().ContainSingle().Which.Should().Match<Vora.Application.Books.ViewModels.ContinueListeningBookVM>(r => r.ChapterTitle == "Middle" && r.SecondsLeft == 1600);
        await ReadAsync((_, reading) => reading.HideFromContinueListeningAsync(_profileId, id, MediaAccessFilter.Everything));
        (await Row()).Should().BeEmpty();
        (await At(3510))?.IsFinished.Should().BeTrue();
        await At(3550);
        (await Row()).Should().BeEmpty();

        (await At(5))?.IsFinished.Should().BeTrue();
        var again = await At(60);
        again?.IsFinished.Should().BeFalse();
        again?.TimesFinished.Should().Be(1);

        var history = await ReadAsync((_, reading) => reading.GetHistoryAsync(_profileId, null, MediaAccessFilter.Everything, true, 0, 50));
        history.Items.Select(h => h.FinishedAt != null).Should().BeEquivalentTo([true, false]);
        var removed = await ReadAsync((_, reading) => reading.RemoveHistoryAsync(_profileId, [history.Items[0].Id]));
        removed.Removed.Should().Be(1);
        (await ReadAsync((_, reading) => reading.RemoveHistoryAsync(Guid.NewGuid(), [history.Items[1].Id]))).Removed.Should().Be(0);

        var startedOver = await ReadAsync((_, reading) => reading.StartOverAsync(_profileId, id, MediaAccessFilter.Everything));
        startedOver?.PositionSeconds.Should().Be(0);
        var bookmarks = await ReadAsync((_, reading) => reading.AddBookmarkAsync(_profileId, id, 1900, " good bit ", MediaAccessFilter.Everything));
        bookmarks.Should().ContainSingle().Which.ChapterTitle.Should().Be("Middle");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_save_that_does_not_move_the_place_keeps_when_the_listener_was_last_there()
    {
        await SeedAsync();
        Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;
        Task<Vora.Application.Books.ViewModels.ReadingStateVM?> At(double seconds, double speed) =>
            ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, id, new ListeningUpdate(seconds, speed, "Web"), MediaAccessFilter.Everything));
        await At(900, 1);
        var lastNight = new DateTime(2026, 12, 30, 22, 0, 0, DateTimeKind.Utc);
        await using (var db = database.NewContext())
        {
            await db.UserReadingStates.Where(s => s.ProfileId == _profileId).ExecuteUpdateAsync(set => set.SetProperty(s => s.LastReadAt, lastNight), TestContext.Current.CancellationToken);
        }

        (await At(900.3, 1.5)).Should().BeEquivalentTo(new { LastListenedAt = lastNight, PositionSeconds = 900.0, PlaybackSpeed = 1.5 });
        (await At(910, 1.5))?.LastListenedAt.Should().BeAfter(lastNight);
    }

    [Theory(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    [InlineData(null, false)]
    [InlineData("Teen 13+", true)]
    [InlineData("Adult 18+", false)]
    public async Task A_restricted_profile_sees_only_books_its_ratings_allow(string? libraryRating, bool visible)
    {
        await SeedAsync(libraryRating);
        Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;
        var access = new MediaAccessFilter { AllowedBookRatings = ["All Ages", "Teen 13+"] };

        (await ReadAsync((books, _) => books.ListAsync(new BookListQuery { LibraryId = _libraryId }, _profileId, access))).Total.Should().Be(visible ? 1 : 0);
        (await ReadAsync((books, _) => books.GetFactsAsync(id, access)) != null).Should().Be(visible);
        (await ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, id, new ListeningUpdate(500, null, null), access)) != null).Should().Be(visible);
    }

    [Theory(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    [MemberData(nameof(Sorts))]
    public async Task Every_sort_status_and_search_runs(BookSort sort, bool descending)
    {
        await SeedAsync();
        Add($"{Author}/Saga/1 - Alpha/a.m4b");
        Add($"{Author}/Saga/2 - Beta/b.m4b", 1000);
        await ScanAsync();

        foreach (var status in new ReadingStatus?[] { null, ReadingStatus.NotStarted, ReadingStatus.InProgress, ReadingStatus.Finished })
        {
            var page = await ReadAsync((books, _) => books.ListAsync(new BookListQuery { LibraryId = _libraryId, Sort = sort, Descending = descending, Status = status, Search = "a", Take = 1 }, _profileId, MediaAccessFilter.Everything));
            page.Total.Should().Be(status is null or ReadingStatus.NotStarted ? 2 : 0);
        }
        var series = await ReadAsync((books, _) => books.ListSeriesAsync(_libraryId, null, null, MediaAccessFilter.Everything));
        series.Should().ContainSingle().Which.Books.Should().Be(2);
    }

    public static TheoryData<BookSort, bool> Sorts()
    {
        var data = new TheoryData<BookSort, bool>();
        foreach (var sort in Enum.GetValues<BookSort>())
        {
            data.Add(sort, false);
            data.Add(sort, true);
        }
        return data;
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_purged_book_gives_its_place_history_and_bookmarks_back_when_it_returns()
    {
        await SeedAsync();
        var path = Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;
        await ReadAsync((_, reading) => reading.SaveProgressAsync(_profileId, id, new ListeningUpdate(1200, null, null), MediaAccessFilter.Everything));
        await ReadAsync((_, reading) => reading.AddBookmarkAsync(_profileId, id, 700, "here", MediaAccessFilter.Everything));

        File.Delete(path);
        await ScanAsync();
        await using (var db = database.NewContext())
        {
            await new MediaRepository(NullLogger<MediaRepository>.Instance, db).DeleteMediaItemAsync(id, NoSeriesCanvases.Instance);
        }
        (await BooksAsync()).Should().BeEmpty();

        Add($"{Author}/The Long Road/book.m4b");
        await ScanAsync();

        var back = (await BooksAsync()).Single();
        back.Id.Should().NotBe(id);
        var details = await ReadAsync((books, _) => books.GetDetailsAsync(back.Id, _profileId, MediaAccessFilter.Everything));
        details?.State.PositionSeconds.Should().Be(1200);
        (await ReadAsync((_, reading) => reading.GetBookmarksAsync(_profileId, back.Id, MediaAccessFilter.Everything))).Should().ContainSingle();
        (await ReadAsync((_, reading) => reading.GetHistoryAsync(_profileId, null, MediaAccessFilter.Everything, true, 0, 10))).Total.Should().Be(1);
    }
}
