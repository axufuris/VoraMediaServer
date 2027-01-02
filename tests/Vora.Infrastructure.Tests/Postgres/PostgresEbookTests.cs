using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Media;
using Vora.Application.Libraries;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Books.Import;
using Vora.Application.Books.Joining;
using Vora.Application.Books.Reading;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics.Pdf;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.ReaderApps;
using Vora.Application.ReaderApps.Opds;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresEbookTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private const string Place = """{"href":"content/one.xhtml","locations":{"progression":0.5}}""";

    private readonly string _root = Directory.CreateTempSubdirectory("vora-ebooks-").FullName;
    private readonly Guid _libraryId = Guid.NewGuid();
    private DateTime _readAgainBefore = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IBookArrivals _arrivals = Substitute.For<IBookArrivals>();
    private static readonly IPdfPages Pdf = FakePdf();
    private readonly MediaAccessFilter _everything = MediaAccessFilter.Everything;

    private string Shelf => Path.Combine(_root, "books");
    private string Author => "Ada Example " + _tag;
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Write(string relative, byte[] content)
    {
        var path = Path.Combine(Shelf, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Shelf);
        File.WriteAllBytes(path, content);
        return path;
    }

    private string AddEpub(string relative, string title, string extra = "", bool isProtected = false) => Write(relative, Epub(title, Author, extra, isProtected));

    private static byte[] Epub(string title, string author, string extra, bool isProtected)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(text));
            }

            Add("mimetype", "application/epub+zip");
            Add("META-INF/container.xml", """<container xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="book.opf" media-type="application/oebps-package+xml"/></rootfiles></container>""");
            if (isProtected)
            {
                Add("META-INF/encryption.xml", """<encryption xmlns="urn:oasis:names:tc:opendocument:xmlns:container" xmlns:e="http://www.w3.org/2001/04/xmlenc#"><e:EncryptedData><e:EncryptionMethod Algorithm="http://www.w3.org/2001/04/xmlenc#aes128-cbc"/><e:CipherData><e:CipherReference URI="one.xhtml"/></e:CipherData></e:EncryptedData></encryption>""");
            }
            Add("book.opf", $"""
                <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="id"><metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="id">{title}</dc:identifier><dc:title>{title}</dc:title><dc:creator>{author}</dc:creator><dc:language>en</dc:language>{extra}</metadata>
                <manifest><item id="one" href="one.xhtml" media-type="application/xhtml+xml"/></manifest><spine><itemref idref="one"/></spine></package>
                """);
            Add("one.xhtml", """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>x</title></head><body><p>Words</p></body></html>""");
        }
        return output.ToArray();
    }

    private static IPdfPages FakePdf()
    {
        var pdf = Substitute.For<IPdfPages>();
        pdf.GetFactsAsync(default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new PdfFacts("Microsoft Word - draft", "office", 11, []));
        using var page = new SixLabors.ImageSharp.Image<SixLabors.ImageSharp.PixelFormats.Rgb24>(60, 80);
        using var output = new MemoryStream();
        SixLabors.ImageSharp.ImageExtensions.SaveAsPng(page, output);
        pdf.DrawAsync(default!, default, default, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(output.ToArray());
        return pdf;
    }

    private async Task SeedAsync()
    {
        Directory.CreateDirectory(Shelf);
        await using var db = database.NewContext();
        var account = new User { Email = _tag + "@example.com", DisplayName = "Reader " + _tag };
        db.AddRange(
            new MediaLibrary { Id = _libraryId, Name = "Ebooks " + _tag, Type = LibraryType.EBook, FolderPaths = [Shelf] },
            account,
            new UserProfile { Id = _profileId, Name = "Sam", UserId = account.Id });
        await db.SaveChangesAsync(Token);
    }

    private async Task<BookScanResult> ScanAsync(string? only = null, ILogger<EbookScanManager>? logger = null)
    {
        var rules = Substitute.For<IReadingRulesHistory>();
        rules.InUseSinceAsync(ReadingRules.Books).Returns(_readAgainBefore);
        await using var db = database.NewContext();
        var media = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var covers = new BookCoverStore(Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "artwork") }), NullLogger<BookCoverStore>.Instance);
        var manager = new EbookScanManager(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), new SystemSettingsRepository(db), new BookScanRepository(db, media, new ReferenceWriteGate()),
            media, NoSeriesCanvases.Instance, new EbookReader(covers, Pdf), _notifier, _arrivals, new FileGenreFiller(new FileGenreRepository(db), NullLogger<FileGenreFiller>.Instance), rules, logger ?? NullLogger<EbookScanManager>.Instance);
        return only == null
            ? await manager.ScanLibraryAsync(_libraryId, false, Substitute.For<ITaskProgressReporter>(), Token)
            : await manager.ScanFolderOfAsync(_libraryId, only, Token);
    }

    private async Task<List<Book>> BooksAsync()
    {
        await using var db = database.NewContext();
        return await db.Books.AsNoTracking().AsSplitQuery().Include(b => b.MediaParts).Include(b => b.Series)
            .Where(b => b.LibraryId == _libraryId).OrderBy(b => b.Title).ToListAsync(Token);
    }

    private async Task<T> UseAsync<T>(Func<BookRepository, ReadingManager, Task<T>> act)
    {
        await using var db = database.NewContext();
        var books = new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], []));
        return await act(books, new ReadingManager(books, new ReadingStateRepository(db), Watchlist(db), _notifier));
    }

    private ReadingWatchlist Watchlist(VoraDbContext db)
    {
        var requests = Substitute.For<IRequestRepository>();
        requests.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>()).Returns([]);
        return new ReadingWatchlist(
            new ReadingWatchlistRepository(db), new ReadingImportRepository(db), new MediaRepository(NullLogger<MediaRepository>.Instance, db),
            requests, new SpoilerGuard(db), _notifier, NullLogger<ReadingWatchlist>.Instance);
    }

    private async Task<T> ListAsync<T>(Func<ReadingWatchlist, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(Watchlist(db));
    }

    private Task<List<Application.Watchlist.ViewModels.WatchlistItemVM>> WantedAsync(MediaAccessFilter? access = null) => ListAsync(async list =>
    {
        await using var db = database.NewContext();
        return await list.DescribeAsync(await new ReadingWatchlistRepository(db).GetEntriesAsync(_profileId, Token), MediaViewer.Everyone with { Access = access ?? _everything }, Token);
    });

    private async Task<bool> ToggleAsync(Guid bookId) => await ListAsync(async list =>
        await list.ToggleAsync(_profileId, await list.GetTitleAsync(bookId, Token) ?? throw new InvalidOperationException("No such book."), Token));

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Files_read_before_the_rules_changed_are_read_once_more_by_an_ordinary_scan()
    {
        await SeedAsync();
        AddEpub("one/first.epub", "The Harbour");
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
    public async Task A_person_split_by_an_older_scan_becomes_one_when_either_book_is_read_again()
    {
        await SeedAsync();
        var family = "Example" + _tag;
        var (one, two) = (Write("one/first.epub", Epub("The Harbour", "A.B. " + family, "", false)), Write("two/second.epub", Epub("The Pier", "C. D. " + family, "", false)));
        await ScanAsync();
        await using (var db = database.NewContext())
        {
            await db.Actors.Where(a => a.Name == "C.D. " + family).ExecuteUpdateAsync(set => set.SetProperty(a => a.Name, "A. B. " + family), Token);
        }
        File.WriteAllBytes(one, Epub("The Harbour", "A.B. " + family, "<dc:publisher>Lamp House</dc:publisher>", false));
        File.WriteAllBytes(two, Epub("The Pier", "A. B. " + family, "<dc:publisher>Lamp House</dc:publisher>", false));

        await ScanAsync();

        await using var after = database.NewContext();
        (await after.Actors.CountAsync(a => a.Name.EndsWith(family), Token)).Should().Be(1);
        var books = await after.Books.AsNoTracking().Include(b => b.Cast).Where(b => b.LibraryId == _libraryId).ToListAsync(Token);
        books.Should().HaveCount(2).And.OnlyContain(b => b.Publisher == "Lamp House" && b.Cast.Count == 1);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task One_author_spelled_several_ways_is_one_person_with_one_series_and_one_work()
    {
        await SeedAsync();
        var family = "Example" + _tag;
        Write("one/first.epub", Epub("The Harbour (Coast Stories 01)", "j.k. " + family.ToLowerInvariant(), "", false));
        await ScanAsync();
        Write("two/second.epub", Epub("The Pier (Coast Stories 02)", "J. K. " + family, "", false));
        Write("three/third.epub", Epub("The Harbour (Illustrated Edition)", "Jane K. " + family, "", false));
        await ScanAsync();

        await using var db = database.NewContext();
        var books = await db.Books.AsNoTracking().Include(b => b.Cast).ThenInclude(c => c.Actor).Where(b => b.LibraryId == _libraryId).OrderBy(b => b.AddedAt).ToListAsync(Token);
        var (first, second, third) = (books.Single(b => b.SeriesPosition == 1 && b.Title == "The Harbour"), books.Single(b => b.Title == "The Pier"), books.Single(b => b.Title.EndsWith("Edition)", StringComparison.Ordinal)));
        second.Cast.Single().ActorId.Should().Be(first.Cast.Single().ActorId);
        first.Cast.Single().Actor?.Name.Should().Be("J.K. " + family);
        second.SeriesId.Should().Be(first.SeriesId);
        third.WorkId.Should().Be(first.WorkId);
        third.SeriesId.Should().Be(first.SeriesId);
        third.SeriesPosition.Should().Be(1m);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_a_scan_cannot_read_is_named_in_the_log()
    {
        await SeedAsync();
        Write($"{Author}/Torn.epub", [1, 2, 3]);
        var lines = new InMemoryLogBuffer();
        using var file = new LogFileSink(new LogFileSinkOptions());
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(new VoraLoggerProvider(lines, file, new LogLevelOverrideProvider())));

        await ScanAsync(logger: loggers.CreateLogger<EbookScanManager>());

        var line = lines.Snapshot().Should().ContainSingle(entry => entry.Level == VoraLogLevel.Warning).Subject;
        line.Scope.Should().BeEquivalentTo(new { Library = "Ebooks " + _tag, LibraryId = _libraryId, Item = "Torn.epub", Job = ReadingJobs.Scan });
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Who_is_reading_is_found_with_the_work_and_the_chapter()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub($"{Author}/Stone.epub", "Stone");
        await ScanAsync();
        var books = await BooksAsync();
        var work = new BookWork { Title = "Salt " + _tag, MatchKey = "salt-" + _tag };
        await using var db = database.NewContext();
        db.Add(work);
        db.AddRange(
            new MediaItemChapter { MediaItemId = books[0].Id, Title = "One", StartSeconds = 0, EndSeconds = 60 },
            new MediaItemChapter { MediaItemId = books[0].Id, Title = "Two", StartSeconds = 60, EndSeconds = 120 });
        await db.SaveChangesAsync(Token);
        await db.Books.Where(b => b.Id == books[0].Id).ExecuteUpdateAsync(set => set.SetProperty(b => b.WorkId, work.Id), Token);
        var repository = new ReadingActivityRepository(db);

        (await repository.GetProfileNamesAsync([_profileId, Guid.NewGuid()], Token)).Should().Equal(new Dictionary<Guid, string> { [_profileId] = "Sam" });
        (await repository.GetWorksAsync([books[0].Id, Guid.NewGuid()], Token)).Should().Equal(new Dictionary<Guid, Guid> { [books[0].Id] = work.Id });
        (await repository.GetChapterTitleAsync(books[0].Id, 60, Token)).Should().Be("Two");
        (await repository.GetChapterTitleAsync(books[1].Id, 60, Token)).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Subjects_in_the_file_become_genres_and_a_normal_scan_fills_in_books_scanned_before()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt", extra: "<dc:subject>FICTION / Sea Stories / General</dc:subject><dc:subject>FIC047000</dc:subject>");
        AddEpub($"{Author}/Stone.epub", "Stone");
        await ScanAsync();
        (await BooksAsync()).Select(b => b.GenreNames).Should().BeEquivalentTo([new List<string> { "Fiction", "Sea Stories" }, []], o => o.WithStrictOrdering());

        await using (var db = database.NewContext())
        {
            await db.Books.Where(b => b.LibraryId == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(b => b.GenreNames, (List<string>?)null), Token);
        }
        _arrivals.ClearReceivedCalls();
        var again = await ScanAsync();

        again.ChangedAnything.Should().BeFalse("the files themselves are not read again");
        (await BooksAsync()).Select(b => b.GenreNames?.Count).Should().Equal(2, 0);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_reading_app_and_Vora_keep_one_place()
    {
        await SeedAsync();
        var path = AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var salt = (await BooksAsync()).Single();
        var document = await ReaderAppFiles.FingerprintAsync(path, Token);
        var push = new KoreaderPlaceDto { Document = document.ToUpperInvariant(), Progress = "/body/DocFragment[1]/body/p/text().4", Percentage = 0.8, Device = "Kobo", DeviceId = "AB" };

        await SyncAsync(sync => sync.SavePlaceAsync(_profileId, push, _everything, Token));
        (await StateAsync(salt.Id))?.Locator.Should().BeNull("the file isn't recognized yet");
        (await SyncAsync(sync => sync.GetPlaceAsync(_profileId, document, _everything, Token))).Progress.Should().Be(push.Progress);

        await RecogniseAsync();
        await SyncAsync(sync => sync.SavePlaceAsync(_profileId, push, _everything, Token));
        var state = await StateAsync(salt.Id);
        (state?.Progress, state?.DeviceName).Should().Be((0.8, "Kobo"));
        var echoed = await SyncAsync(sync => sync.GetPlaceAsync(_profileId, document, _everything, Token));
        (echoed.Progress, echoed.DeviceId).Should().Be((push.Progress, "AB"));

        await SaveAsync(salt.Id, 0.4);
        var moved = await SyncAsync(sync => sync.GetPlaceAsync(_profileId, document, _everything, Token));
        (moved.Progress, moved.Percentage, moved.Device).Should().Be(("/body/DocFragment[1]/body/p.0", 0.4, "Tablet"));
        moved.Timestamp.Should().BeGreaterThanOrEqualTo(echoed.Timestamp ?? 0);

        var byName = await SyncAsync(sync => sync.GetPlaceAsync(_profileId, ReaderAppFiles.NameFingerprint(path), _everything, Token));
        byName.Percentage.Should().Be(0.4);
        (await SyncAsync(sync => sync.GetPlaceAsync(_profileId, ReaderAppFiles.NameFingerprint(path), new MediaAccessFilter { AllowedBookRatings = ["Kids"], BlockUnratedContent = true }, Token)))
            .Should().BeEquivalentTo(new KoreaderPlaceVM());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_pdf_is_a_book_of_pages_and_a_reading_app_names_its_page()
    {
        await SeedAsync();
        var path = Write($"{Author}/Salt/Salt.pdf", "%PDF-1.4"u8.ToArray());
        AddEpub($"{Author}/Stone/Stone.epub", "Stone");
        Write($"{Author}/Stone/Stone.pdf", "%PDF-1.5"u8.ToArray());
        await ScanAsync();
        var books = await BooksAsync();
        books.Select(b => b.Title).Should().Equal("Salt", "Stone");
        books[0].PosterUrl.Should().NotBeNullOrEmpty("the first page is the cover");

        var shown = await Task.WhenAll(books.Select(b => UseAsync((repository, _) => repository.GetDetailsAsync(b.Id, _profileId, _everything, Token))));
        shown.Select(b => b?.OpensAsPages).Should().Equal(true, false);
        shown[1]?.FileFormats.Should().Equal("epub", "pdf");

        await RecogniseAsync();
        var document = await ReaderAppFiles.FingerprintAsync(path, Token);
        await SyncAsync(sync => sync.SavePlaceAsync(_profileId, new KoreaderPlaceDto { Document = document, Progress = "5", Percentage = 0.4, Device = "Kobo", DeviceId = "AB" }, _everything, Token));
        var state = await StateAsync(books[0].Id);
        (BookPagePlaces.PageIn(state?.Locator), state?.Progress).Should().Be((4, 0.4));

        await UseAsync((_, reading) => reading.SavePlaceAsync(_profileId, books[0].Id, new ReadingUpdate(BookPagePlaces.LocatorFor(7, 0.7), 0.7, "Tablet"), _everything, Token));
        (await SyncAsync(sync => sync.GetPlaceAsync(_profileId, document, _everything, Token))).Progress.Should().Be("8");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_catalog_shows_a_profile_only_what_it_may_open()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub($"{Author}/Locked.epub", "Locked", isProtected: true);
        await ScanAsync();
        var salt = (await BooksAsync()).Single(b => b.Title == "Salt");
        await SaveAsync(salt.Id, 0.4);
        var libraryOnly = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_libraryId] };
        var kidsOnly = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_libraryId], AllowedBookRatings = ["Kids"], BlockUnratedContent = true };

        Task<T> Browse<T>(MediaAccessFilter access, Func<OpdsCatalog, OpdsReader, Task<T>> read, bool canDownload = true) =>
            ReaderAppsAsync((repository, books, db) => read(
                new OpdsCatalog(books, new ComicRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])), repository, TimeProvider.System),
                new OpdsReader(_profileId, access, canDownload)));

        var shelf = await Browse(libraryOnly, (catalog, reader) => catalog.BooksAsync(reader, false, 1, Token));
        shelf.Publications.Select(p => (p.Title, p.Files.Count)).Should().Equal(("Locked", 0), ("Salt", 1));
        shelf.Publications[1].Files[0].MediaType.Should().Be("application/epub+zip");
        (await Browse(kidsOnly, (catalog, reader) => catalog.BooksAsync(reader, false, 1, Token))).Publications.Should().BeEmpty();
        (await Browse(libraryOnly, (catalog, reader) => catalog.BooksAsync(reader, false, 1, Token), canDownload: false)).Publications.Should().BeEmpty();
        (await Browse(libraryOnly, (catalog, reader) => catalog.HomeAsync(reader, Token))).Doors.Select(d => d.Path).Should().Equal("continue", "books/new", "books", "authors", "series");
        (await Browse(libraryOnly, (catalog, reader) => catalog.ContinueAsync(reader, Token))).Publications.Should().ContainSingle().Which.Id.Should().Be(salt.Id);
        (await Browse(libraryOnly, (catalog, reader) => catalog.SearchAsync(reader, "sal", 1, Token))).Publications.Should().ContainSingle();
        var author = (await Browse(libraryOnly, (catalog, reader) => catalog.AuthorsAsync(reader, 1, Token))).Doors.Should().ContainSingle().Which;
        (await Browse(libraryOnly, (catalog, reader) => catalog.AuthorAsync(reader, Guid.Parse(author.Path["authors/".Length..]), 1, Token)))?.Publications.Should().HaveCount(2);

        var part = salt.MediaParts.Single().Id;
        (await ReaderAppsAsync((repository, _, _) => repository.GetFileAsync(salt.Id, part, libraryOnly, Token))).Should().NotBeNull();
        (await ReaderAppsAsync((repository, _, _) => repository.GetFileAsync(salt.Id, part, kidsOnly, Token))).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_key_is_found_with_its_account_and_removed_only_by_its_profile()
    {
        await SeedAsync();
        var key = new Vora.Domain.Entities.ReaderApps.ReaderAppKey { ProfileId = _profileId, Name = "Kobo", Prefix = "abcde", KeyHash = Guid.NewGuid().ToString("N") };
        await ReaderAppsAsync(async (repository, _, _) =>
        {
            await repository.AddKeyAsync(key, Token);
            await repository.MarkKeyUsedAsync(key.Id, DateTime.UtcNow, "127.0.0.1", Token);
            return true;
        });

        var found = await ReaderAppsAsync((repository, _, _) => repository.GetKeyByHashAsync(key.KeyHash, Token));
        (found?.Profile?.User?.Email, found?.LastUsedFrom).Should().Be((_tag + "@example.com", "127.0.0.1"));
        (await ReaderAppsAsync((repository, _, _) => repository.RemoveKeyAsync(Guid.NewGuid(), key.Id, Token))).Should().BeFalse();
        (await ReaderAppsAsync((repository, _, _) => repository.RemoveKeyAsync(_profileId, key.Id, Token))).Should().BeTrue();
    }

    private async Task<T> ReaderAppsAsync<T>(Func<ReaderAppRepository, BookRepository, VoraDbContext, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(new ReaderAppRepository(db), new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])), db);
    }

    private ReaderAppFiles FilesOf(ReaderAppRepository repository) =>
        new(repository, Substitute.For<Application.Tasks.ITaskQueueManager>(), new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()), NullLogger<ReaderAppFiles>.Instance);

    private Task<bool> RecogniseAsync() => ReaderAppsAsync(async (repository, _, _) =>
    {
        var files = FilesOf(repository);
        foreach (var file in (await repository.GetFilesToRecogniseAsync(Token)).Where(f => f.Path.StartsWith(Shelf, StringComparison.Ordinal))) await files.RecogniseAsync(file.FileId, file.Path, Token);
        (await repository.GetFilesToRecogniseAsync(Token)).Should().NotContain(f => f.Path.StartsWith(Shelf));
        return true;
    });

    private Task<Application.Books.ViewModels.ReadingStateVM?> StateAsync(Guid book) => UseAsync((_, reading) => reading.GetStateAsync(_profileId, book, _everything, Token));

    private Task<T> SyncAsync<T>(Func<KoreaderSyncManager, Task<T>> act) => ReaderAppsAsync((repository, books, db) =>
    {
        var states = new ReadingStateRepository(db);
        var comics = new ComicRepository(db, new Vora.Application.Books.Details.CatalogCredits([], []));
        return act(new KoreaderSyncManager(
            repository, FilesOf(repository), new ReadingManager(books, states, Watchlist(db), _notifier), new Application.Comics.ComicReadingManager(comics, states, Watchlist(db), _notifier),
            new EbookShelf(), Options.Create(new StoragePathsOptions { ConvertedBooks = Path.Combine(_root, "converted") }), TimeProvider.System, Substitute.For<Vora.Application.Books.Activity.IReadingActivity>(), NullLogger<KoreaderSyncManager>.Instance));
    });

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Want_to_Read_holds_several_library_books_and_starting_one_takes_it_off()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub($"{Author}/Stone.epub", "Stone");
        await ScanAsync();
        var books = await BooksAsync();

        (await ToggleAsync(books[0].Id)).Should().BeTrue();
        (await ToggleAsync(books[1].Id)).Should().BeTrue();
        (await WantedAsync()).Select(row => (row.MediaItemId, row.Type, row.Author)).Should().BeEquivalentTo(books.Select(b => ((Guid?)b.Id, "EBook", (string?)Author)));
        (await WantedAsync(new MediaAccessFilter { HasAllLibraryAccess = false })).Should().BeEmpty();

        await SaveAsync(books[0].Id, 0.2);
        (await WantedAsync()).Should().ContainSingle().Which.MediaItemId.Should().Be(books[1].Id);
        (await ToggleAsync(books[0].Id)).Should().BeTrue();
        await SaveAsync(books[0].Id, 0.3);
        (await WantedAsync()).Should().HaveCount(2, "going on with a book that was started before leaves the list alone");

        await UseAsync((_, reading) => reading.SetFinishedAsync(_profileId, books[1].Id, true, _everything, Token));
        (await ToggleAsync(books[0].Id)).Should().BeFalse();
        (await WantedAsync()).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_wanted_book_lights_up_when_it_arrives_and_asking_for_it_keeps_one_entry()
    {
        await SeedAsync();
        await ImportAsync($"Title,Authors,Read Status\nSalt,{Author},to-read\nStone,{Author},to-read\n", save: true);
        (await WantedAsync()).Should().HaveCount(2).And.OnlyContain(row => row.MediaItemId == null);

        await ListAsync(async list =>
        {
            await list.AddAsync(_profileId, new WatchlistRequest { ExternalId = "hc:7", ProviderId = "made_up_books", Type = "EBook", Title = "Salt", Author = Author }, Token);
            return true;
        });
        (await WantedAsync()).Select(row => row.ExternalId).Should().HaveCount(2).And.Contain("hc:7");

        AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var salt = (await BooksAsync()).Single();
        (await WantedAsync()).Should().ContainSingle(row => row.MediaItemId == salt.Id).Which.Title.Should().Be("Salt");
        (await ListAsync(async list => await list.HoldsAsync(_profileId, await list.GetTitleAsync(salt.Id, Token) ?? throw new InvalidOperationException("No such book."), Token))).Should().BeTrue();

        await SaveAsync(salt.Id, 0.2);
        (await WantedAsync()).Should().ContainSingle().Which.Title.Should().Be("Stone");
    }

    private Task<Application.Books.ViewModels.ReadingStateVM?> SaveAsync(Guid book, double progress, double? secondsAgo = null, string device = "Tablet") =>
        UseAsync((_, reading) => reading.SavePlaceAsync(_profileId, book, new ReadingUpdate(Place, progress, device, secondsAgo), _everything, Token));

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Each_file_becomes_a_book_and_a_second_scan_changes_nothing()
    {
        await SeedAsync();
        AddEpub($"{Author}/The Paper Lighthouse/The Paper Lighthouse.epub", "The Paper Lighthouse",
            """<meta property="belongs-to-collection" id="c">Harbour Lights</meta><meta refines="#c" property="collection-type">series</meta><meta refines="#c" property="group-position">2</meta>""");
        AddEpub($"{Author}/Everything/Salt.epub", "Salt");
        AddEpub($"{Author}/Everything/Stone.epub", "Stone");

        var first = await ScanAsync();
        var second = await ScanAsync();

        first.Added.Should().Be(3);
        second.ChangedAnything.Should().BeFalse();
        var books = await BooksAsync();
        books.Select(b => b.Title).Should().Equal("Salt", "Stone", "The Paper Lighthouse");
        books.Should().OnlyContain(b => b.Format == BookFormat.EBook && b.Authors == Author && b.IsProtected != true);
        books[2].Series?.Name.Should().Be("Harbour Lights");
        books[2].SeriesPosition.Should().Be(2);
        await _arrivals.Received(1).ArrivedAsync(_libraryId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.ToHashSet().SetEquals(books.Select(b => b.Id))), Arg.Any<CancellationToken>());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_is_marked_up_to_a_book_or_whole_in_one_go()
    {
        await SeedAsync();
        foreach (var number in new[] { 1, 2, 3 })
        {
            AddEpub($"{Author}/Part {number}.epub", "Part " + number,
                $"""<meta property="belongs-to-collection" id="c">Harbour Lights {_tag}</meta><meta refines="#c" property="collection-type">series</meta><meta refines="#c" property="group-position">{number}</meta>""");
        }
        await ScanAsync();
        var books = await BooksAsync();
        var seriesId = books[0].SeriesId ?? throw new InvalidOperationException("The books have no series.");
        async Task<List<bool>> ReadAsync() => (await UseAsync((shelf, _) => shelf.ListAsync(new BookListQuery { SeriesId = seriesId, Sort = BookSort.Series }, _profileId, _everything, Token))).Items.ConvertAll(b => b.IsFinished);
        Task<bool> MarkAsync(bool finished, Guid? through, MediaAccessFilter? access = null) =>
            UseAsync((_, reading) => reading.SetSeriesFinishedAsync(_profileId, seriesId, finished, BookFormat.EBook, through, access ?? _everything, Token));

        (await MarkAsync(true, books[1].Id, new MediaAccessFilter { HasAllLibraryAccess = false })).Should().BeFalse();
        _notifier.ClearReceivedCalls();
        (await MarkAsync(true, books[1].Id)).Should().BeTrue();

        (await ReadAsync()).Should().Equal(true, true, false);
        await _notifier.Received(1).NotifyReadingStateChangedAsync(_profileId, books[1].Id);

        (await MarkAsync(true, null)).Should().BeTrue();
        (await ReadAsync()).Should().Equal(true, true, true);
        var first = await UseAsync((_, reading) => reading.GetStateAsync(_profileId, books[0].Id, _everything, Token));
        first?.TimesFinished.Should().Be(1, "a book already read is left as it was");

        (await MarkAsync(false, null)).Should().BeTrue();
        (await ReadAsync()).Should().Equal(false, false, false);
        (await UseAsync((_, reading) => reading.SetSeriesFinishedAsync(_profileId, Guid.NewGuid(), true, null, null, _everything, Token))).Should().BeFalse();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_shows_the_viewers_own_rating_and_the_admins()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;
        await using (var db = database.NewContext())
        {
            (await new UserMediaStateRepository(db).SetMediaRatingAsync(_profileId, id, 9m, isAdmin: true)).Found.Should().BeTrue();
        }

        var mine = await UseAsync((shelf, _) => shelf.GetDetailsAsync(id, _profileId, _everything, Token));
        var theirs = await UseAsync((shelf, _) => shelf.GetDetailsAsync(id, Guid.NewGuid(), _everything, Token));

        (mine?.MyRating, mine?.ServerAdminRating).Should().Be((9m, 9m));
        (theirs?.MyRating, theirs?.ServerAdminRating).Should().Be((null, 9m));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_moved_file_keeps_its_book_and_a_deleted_one_goes_to_the_trash()
    {
        await SeedAsync();
        var path = AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;

        var moved = Path.Combine(Shelf, Author, "New", "Salt.epub");
        Directory.CreateDirectory(Path.GetDirectoryName(moved) ?? Shelf);
        File.Move(path, moved);
        await ScanAsync();

        var book = (await BooksAsync()).Single();
        book.Id.Should().Be(id);
        book.MissingSince.Should().BeNull();

        File.Delete(moved);
        await ScanAsync(moved);
        (await BooksAsync()).Single().MissingSince.Should().NotBeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_damaged_file_is_listed_once_and_taken_off_when_it_is_replaced()
    {
        await SeedAsync();
        var path = Write($"{Author}/Salt.epub", "not a book at all"u8.ToArray());

        (await ScanAsync()).Failed.Should().Be(1);
        (await ScanAsync()).Failed.Should().Be(0);
        await using (var db = database.NewContext())
        {
            (await db.UnreadableLibraryFiles.AsNoTracking().SingleAsync(f => f.LibraryId == _libraryId, Token)).Reason.Should().NotBeEmpty();
        }

        AddEpub($"{Author}/Salt.epub", "Salt");
        (await ScanAsync(path)).Added.Should().Be(1);
        await using (var db = database.NewContext())
        {
            (await db.UnreadableLibraryFiles.AnyAsync(f => f.LibraryId == _libraryId, Token)).Should().BeFalse();
        }
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_protected_book_is_shown_but_never_opened()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt", isProtected: true);
        await ScanAsync();
        var book = (await BooksAsync()).Single();
        book.IsProtected.Should().BeTrue();

        await using var db = database.NewContext();
        var listed = await new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])).ListAsync(new BookListQuery { LibraryId = _libraryId }, null, _everything, Token);
        listed.Items.Single().IsProtected.Should().BeTrue();

        var opener = new EbookOpener(new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])), new EbookShelf(), Options.Create(new StoragePathsOptions { ConvertedBooks = Path.Combine(_root, "converted") }), NullLogger<EbookOpener>.Instance);
        var opening = await opener.FindReadableFileAsync(book.Id, Token);

        opening.FileId.Should().BeNull();
        opening.WhyNot.Should().NotBeNullOrEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_tv_reads_a_page_as_a_document()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;

        await using var db = database.NewContext();
        var opener = new EbookOpener(new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])), new EbookShelf(), Options.Create(new StoragePathsOptions { ConvertedBooks = Path.Combine(_root, "converted") }), NullLogger<EbookOpener>.Instance);
        var book = await opener.OpenAsync(id, (await opener.FindReadableFileAsync(id, Token)).FileId ?? Guid.Empty, Token) ?? throw new InvalidOperationException("The book did not open.");

        var document = await opener.ReadDocumentAsync(book, "one.xhtml", cancellationToken: Token);
        document?.ContentType.Should().Be(Application.Books.Reading.Documents.ReadingDocument.MediaType);
        Encoding.UTF8.GetString(document?.Content ?? []).Should().Contain("Words");
        (await opener.ReadDocumentAsync(book, "two.xhtml", cancellationToken: Token)).Should().BeNull();
        (await opener.ReadTvPictureAsync(book, "one.xhtml", null, Token)).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_latest_reading_wins_and_a_late_save_never_moves_it_back()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;

        (await SaveAsync(id, 0.0001))?.Locator.Should().BeNull();
        (await SaveAsync(id, 0.6, device: "TV"))?.Progress.Should().Be(0.6);
        var refused = await SaveAsync(id, 0.9, secondsAgo: 3600);
        refused?.Progress.Should().Be(0.6);
        refused?.DeviceName.Should().Be("TV");
        (await SaveAsync(id, 0.3))?.Progress.Should().Be(0.3);

        var unread = (await UseAsync((books, _) => books.GetUnreadAsync(_profileId, _everything, 10, Token))).Should().ContainSingle().Subject;
        unread.Title.Should().Be("Salt");
        unread.Progress.Should().Be(0.3);
        (await UseAsync((books, _) => books.GetUnfinishedAsync(_profileId, _everything, 10, Token))).Should().BeEmpty();
        await _notifier.Received(1).NotifyReadingStateChangedAsync(_profileId, id);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Finishing_reading_again_and_starting_over_keep_the_marks_right()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;

        (await SaveAsync(id, 0.98))?.IsFinished.Should().BeTrue();
        (await UseAsync((books, _) => books.GetUnreadAsync(_profileId, _everything, 10, Token))).Should().BeEmpty();
        (await SaveAsync(id, 0.01))?.IsFinished.Should().BeTrue();
        var again = await SaveAsync(id, 0.1);
        again?.IsFinished.Should().BeFalse();
        again?.TimesFinished.Should().Be(1);

        var over = await UseAsync((_, reading) => reading.StartOverAsync(_profileId, id, _everything, Token));
        over?.Locator.Should().BeNull();
        over?.Progress.Should().Be(0);

        var history = await UseAsync((_, reading) => reading.GetHistoryAsync(_profileId, BookFormat.EBook, _everything, true, 0, 50, Token));
        history.Items.Should().HaveCount(2).And.OnlyContain(h => h.Format == BookFormat.EBook && h.DeviceName == "Tablet");
        (await UseAsync((_, reading) => reading.GetHistoryAsync(_profileId, BookFormat.Audiobook, _everything, true, 0, 50, Token))).Total.Should().Be(0);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task An_imported_history_is_kept_once_and_a_started_book_joins_Continue_Reading()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub($"{Author}/Stone.epub", "Stone");
        await ScanAsync();
        var books = await BooksAsync();
        var file = "Title,Authors,Read Status,Dates Read,Star Rating\n"
            + $"Salt,{Author},read,\"2022/01/01-2022/01/10, 2023/05/08\",4.25\n"
            + $"Stone,{Author},currently-reading,,\n";

        (await ImportAsync(file, save: false)).NewlyRead.Should().Be(1);
        (await UseAsync((_, reading) => reading.GetHistoryAsync(_profileId, null, _everything, true, 0, 50, Token))).Total.Should().Be(0);

        var saved = await ImportAsync(file, save: true);
        var again = await ImportAsync(file, save: true);

        saved.Should().BeEquivalentTo(new { NewlyRead = 1, DatesAdded = 2, RatingsAdded = 1, Started = 1 });
        again.Should().BeEquivalentTo(new { NewlyRead = 0, AlreadyRead = 1, DatesAdded = 0, RatingsAdded = 0, Started = 0 });
        var history = await UseAsync((_, reading) => reading.GetHistoryAsync(_profileId, null, _everything, true, 0, 50, Token));
        history.Items.Should().HaveCount(2).And.OnlyContain(h => h.BookId == books[0].Id && h.FinishedAt != null);
        (await UseAsync((rows, _) => rows.GetUnreadAsync(_profileId, _everything, 10, Token))).Should().ContainSingle().Which.Id.Should().Be(books[1].Id);

        await UseAsync((_, reading) => reading.HideFromContinueListeningAsync(_profileId, books[1].Id, _everything, Token));
        (await UseAsync((rows, _) => rows.GetUnreadAsync(_profileId, _everything, 10, Token))).Should().BeEmpty();
    }

    private async Task<ReadingImportVM> ImportAsync(string file, bool save)
    {
        await using var db = database.NewContext();
        var manager = new ReadingImportManager(new ReadingImportRepository(db), Substitute.For<Application.Books.Reading.IEbookPlaces>(), Watchlist(db), _notifier, NullLogger<ReadingImportManager>.Instance);
        return await manager.RunAsync(_profileId, file, false, save, _everything, Token) ?? throw new InvalidOperationException("The file was refused.");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Highlights_belong_to_the_profile_that_made_them()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        await ScanAsync();
        var id = (await BooksAsync()).Single().Id;
        await using var db = database.NewContext();
        var manager = new AnnotationManager(new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])), new AnnotationRepository(db));

        var made = await manager.AddAsync(_profileId, id, new NewAnnotation(AnnotationKind.Highlight, Place, " Words ", null, null), _everything, Token);

        made?.Color.Should().Be("Yellow");
        made?.QuotedText.Should().Be("Words");
        var madeId = made?.Id ?? Guid.Empty;
        (await manager.UpdateAsync(Guid.NewGuid(), id, madeId, "mine", "Blue", Token)).Should().BeFalse();
        (await manager.UpdateAsync(_profileId, id, madeId, "mine", "Blue", Token)).Should().BeTrue();
        (await manager.ListAsync(_profileId, id, _everything, Token)).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Note = "mine", Color = "Blue", Locator = Place });
        (await manager.RemoveAsync(Guid.NewGuid(), id, madeId, Token)).Should().BeFalse();
        (await manager.RemoveAsync(_profileId, id, madeId, Token)).Should().BeTrue();
        (await manager.ListAsync(_profileId, Guid.NewGuid(), _everything, Token)).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_library_can_hide_protected_books_from_everyone_but_admins()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub($"{Author}/Locked.epub", "Locked", isProtected: true);
        await ScanAsync();
        var viewer = new MediaAccessFilter { HidesProtectedBooks = true, CollectedReading = [LibraryType.EBook] };
        Task<List<string>> ShelfAsync(MediaAccessFilter access) => UseAsync(async (books, _) =>
            (await books.ListAsync(new BookListQuery { LibraryId = _libraryId }, _profileId, access, Token)).Items.Select(b => b.Title).ToList());

        (await ShelfAsync(viewer)).Should().Equal("Locked", "Salt");

        await using var db = database.NewContext();
        await db.MediaLibraries.Where(l => l.Id == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(l => l.HideProtectedBooks, true), Token);

        (await ShelfAsync(viewer)).Should().Equal("Salt");
        (await ShelfAsync(_everything)).Should().Equal("Locked", "Salt");
        (await db.MediaItems.Where(m => m.LibraryId == _libraryId).Where(MediaAccessRules.InCollections(viewer)).Select(m => m.Title).ToListAsync(Token)).Should().Equal("Salt");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Unmatched_books_are_those_no_online_source_knows()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub($"{Author}/Ferry.epub", "Ferry");
        AddEpub($"{Author}/Tide.epub", "Tide");
        await ScanAsync();
        var books = await BooksAsync();
        await using var db = database.NewContext();
        db.CatalogLinks.AddRange(
            new CatalogLink { MediaItemId = books.Single(b => b.Title == "Salt").Id, ProviderId = "one", ExternalId = "1" },
            new CatalogLink { MediaItemId = books.Single(b => b.Title == "Tide").Id, ProviderId = "one" },
            new CatalogLink { MediaItemId = books.Single(b => b.Title == "Ferry").Id, ProviderId = WorkIdSources.WikidataPlugin, ExternalId = "Q1" });
        await db.SaveChangesAsync(Token);

        var page = await UseAsync((repository, _) => repository.ListAsync(new BookListQuery { LibraryId = _libraryId, UnmatchedOnly = true }, _profileId, _everything, Token));

        page.Items.Select(b => b.Title).Should().Equal("Ferry", "Tide");
        page.Total.Should().Be(2);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Leaving_a_folder_out_removes_its_books_and_the_next_scan_keeps_them_out()
    {
        await SeedAsync();
        AddEpub($"{Author}/Salt.epub", "Salt");
        AddEpub("Comics, old/Ferry.epub", "Ferry");
        await ScanAsync();

        await using var db = database.NewContext();
        var manager = new LibraryManager(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), Substitute.For<IServiceProvider>(), Substitute.For<Vora.Application.Watchers.IFolderWatcherService>(),
            Substitute.For<Vora.Application.Tasks.ITaskQueueManager>(), _notifier, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        var outside = () => manager.LeaveOutFolderAsync(_libraryId, _root);
        await outside.Should().ThrowAsync<ArgumentException>();

        (await manager.LeaveOutFolderAsync(_libraryId, Path.Combine(Shelf, "Comics, old"))).Should().BeTrue();

        (await BooksAsync()).Select(b => b.Title).Should().Equal("Salt");
        (await ScanAsync()).Added.Should().Be(0);
        (await BooksAsync()).Select(b => b.Title).Should().Equal("Salt");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_folder_another_library_reads_too_is_found_unless_it_is_left_out()
    {
        await SeedAsync();
        await using var db = database.NewContext();
        var inner = Path.Combine(Shelf, "Spoken");
        var music = new MediaLibrary { Name = "Music " + _tag, Type = LibraryType.Music, FolderPaths = [Shelf] };
        db.MediaLibraries.Add(music);
        await db.SaveChangesAsync(Token);
        var manager = new LibraryManager(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), Substitute.For<IServiceProvider>(), Substitute.For<Vora.Application.Watchers.IFolderWatcherService>(),
            Substitute.For<Vora.Application.Tasks.ITaskQueueManager>(), _notifier, new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
        async Task<List<Vora.Application.Libraries.ViewModels.SharedFolderVM>> SharedAsync(LibraryType type, string folder, Guid? id = null) =>
            (await manager.FindSharedFoldersAsync(new Vora.Application.Libraries.Requests.FindSharedFoldersRequest { Type = type, FolderPaths = [folder], LibraryId = id })).Where(s => s.LibraryName.EndsWith(_tag, StringComparison.Ordinal)).ToList();

        (await SharedAsync(LibraryType.Audiobook, inner)).Should().ContainSingle().Which.Should().BeEquivalentTo(new { LibraryId = music.Id, Overlap = FolderOverlap.Inside });
        (await SharedAsync(LibraryType.Audiobook, Shelf)).Should().ContainSingle().Which.Overlap.Should().Be(FolderOverlap.Same);
        (await SharedAsync(LibraryType.Audiobook, _root)).Should().ContainSingle().Which.Overlap.Should().Be(FolderOverlap.Around);
        (await SharedAsync(LibraryType.Music, Shelf, music.Id)).Should().BeEmpty();
        (await SharedAsync(LibraryType.Movie, inner)).Should().BeEmpty();

        (await manager.LeaveOutFolderAsync(music.Id, inner)).Should().BeTrue();
        (await SharedAsync(LibraryType.Audiobook, inner)).Should().BeEmpty();
    }
}
