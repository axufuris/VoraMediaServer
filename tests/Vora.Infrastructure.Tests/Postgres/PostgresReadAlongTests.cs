using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Books.Reading;
using Vora.Application.Books.ReadAlong;
using Vora.Application.ModelFiles;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Application.Updates;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresReadAlongTests : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly PostgresDatabase _database;
    private readonly string _root = Directory.CreateTempSubdirectory("vora-read-along-").FullName;
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly IServerActivity _activity = Substitute.For<IServerActivity>();
    private readonly IAdminNotificationManager _notices = Substitute.For<IAdminNotificationManager>();
    private readonly IEbookOpener _opener = Substitute.For<IEbookOpener>();
    private readonly ISpeechReader _speech = Substitute.For<ISpeechReader>();
    private readonly ReadAlongStore _store = new();
    private readonly Maker _maker;
    private MediaLibrary _ebooks = new() { Name = string.Empty };
    private MediaLibrary _audiobooks = new() { Name = string.Empty };
    private Guid _ebook;
    private Guid _audiobook;
    private Guid _file;

    public PostgresReadAlongTests(PostgresDatabase database)
    {
        _database = database;
        _maker = new Maker(_store);
        _speech.IsAvailable.Returns(true);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private string EbookPath => Path.Combine(_root, "Tides.epub");
    private string AudioPath => Path.Combine(_root, "Tides.m4b");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private async Task SeedAsync(bool isOn = true, bool saveBeside = false, bool isAbridged = false)
    {
        await File.WriteAllTextAsync(EbookPath, "a book " + _tag, Token);
        await File.WriteAllTextAsync(AudioPath, "a voice " + _tag, Token);
        await using var db = _database.NewContext();
        _ebooks = new MediaLibrary { Name = "E " + _tag, Type = LibraryType.EBook, FolderPaths = [_root], SaveReadAlongBesideBooks = saveBeside };
        _audiobooks = new MediaLibrary { Name = "A " + _tag, Type = LibraryType.Audiobook, FolderPaths = [_root] };
        var work = new BookWork { Title = "Tides", MatchKey = "tides|" + _tag };
        var ebook = Book(_ebooks, BookFormat.EBook, work, EbookPath);
        var audiobook = Book(_audiobooks, BookFormat.Audiobook, work, AudioPath);
        audiobook.IsAbridged = isAbridged;
        db.AddRange(_ebooks, _audiobooks, work, ebook, audiobook);
        await db.SaveChangesAsync(Token);
        (_ebook, _audiobook, _file) = (ebook.Id, audiobook.Id, ebook.MediaParts.Single().Id);
        _opener.FindReadableFileAsync(_ebook, Arg.Any<CancellationToken>()).Returns(new EbookOpening(_file, null));
        await SwitchAsync(isOn);
    }

    private static Book Book(MediaLibrary library, BookFormat format, BookWork? work, string path) => new()
    {
        LibraryId = library.Id,
        Title = "Tides",
        SortTitle = "Tides",
        Format = format,
        WorkId = work?.Id,
        MediaParts = [new MediaPart { FilePath = path, FileSizeBytes = new FileInfo(path).Length }],
        LengthSeconds = 60
    };

    private async Task SwitchAsync(bool isOn)
    {
        await using var db = _database.NewContext();
        await new SystemSettingsRepository(db).GetSettingsForUpdateAsync();
        await db.ServerSettings.ExecuteUpdateAsync(set => set.SetProperty(s => s.EnableReadAlong, isOn), Token);
    }

    private async Task<T> With<T>(Func<IReadAlongManager, VoraDbContext, Task<T>> use)
    {
        await using var db = _database.NewContext();
        var manager = new ReadAlongManager(
            new ReadAlongRepository(db), new BookRepository(db, new Vora.Application.Books.Details.CatalogCredits([], [])), _opener, _maker, _store, _speech, Substitute.For<IModelFileStore>(), new ReadAlongMeter(), _tasks, _activity,
            new SystemSettingsRepository(db), _notices, Substitute.For<IClientNotifier>(), Options.Create(new StoragePathsOptions { ReadAlong = Path.Combine(_root, "kept") }),
            TimeProvider.System, NullLogger<ReadAlongManager>.Instance);
        return await use(manager, db);
    }

    private Task<int> QueueAsync() => With((manager, _) => manager.QueueMissingAsync(Token));

    private async Task<bool> IsQueuedAsync()
    {
        _tasks.ClearReceivedCalls();
        await QueueAsync();
        return _tasks.ReceivedCalls().Any(call => call.GetArguments() is [Guid ebook, Guid audiobook, ..] && ebook == _ebook && audiobook == _audiobook);
    }

    private Task<ReadAlongAsset?> MakeAsync() => With(async (manager, db) =>
    {
        await manager.MakeAsync(_ebook, _audiobook, Substitute.For<ITaskProgressReporter>(), Token);
        return await db.ReadAlongAssets.AsNoTracking().FirstOrDefaultAsync(a => a.EbookId == _ebook, Token);
    });

    private Task<BookReadAlongVM?> DescribeAsync(bool isAdmin) => With(async (manager, _) =>
    {
        var book = new BookDetailsVM { Id = _ebook, Format = BookFormat.EBook, OtherEditions = [new BookEditionVM { Id = _audiobook, Format = BookFormat.Audiobook }] };
        await manager.DescribeAsync(book, isAdmin, Token);
        return book.OtherEditions[0].ReadAlong;
    });

    [Fact]
    public async Task A_book_in_both_formats_is_made_once_and_again_when_a_file_changes()
    {
        await SeedAsync();
        (await IsQueuedAsync()).Should().BeTrue();

        var made = await MakeAsync();

        made.Should().BeEquivalentTo(new { Status = ReadAlongStatus.Ready, Coverage = 0.95, Attempts = 0, LastError = (string?)null }, o => o.ExcludingMissingMembers());
        (await IsQueuedAsync()).Should().BeFalse();
        (await With((manager, _) => manager.FindMapAsync(_ebook, _file, _audiobook, Token))).Should().NotBeNull();

        await using (var db = _database.NewContext())
        {
            await db.MediaParts.Where(p => p.Id == _file).ExecuteUpdateAsync(set => set.SetProperty(p => p.FileSizeBytes, 999L), Token);
        }
        (await IsQueuedAsync()).Should().BeTrue();
        (await With((manager, _) => manager.FindMapAsync(_ebook, _file, _audiobook, Token))).Should().BeNull();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Nothing_is_made_by_itself_when_it_is_off_or_the_audiobook_is_abridged(bool isOn, bool isAbridged)
    {
        await SeedAsync(isOn, isAbridged: isAbridged);

        (await IsQueuedAsync()).Should().BeFalse();
        (await With((manager, _) => manager.RequestAsync(_ebook, _audiobook, Token))).Should().Be(isOn ? ReadAlongRequestOutcome.Queued : ReadAlongRequestOutcome.TurnedOff);
    }

    [Fact]
    public async Task A_library_can_be_left_out()
    {
        await SeedAsync();
        await using (var db = _database.NewContext())
        {
            await db.MediaLibraries.Where(l => l.Id == _audiobooks.Id).ExecuteUpdateAsync(set => set.SetProperty(l => l.EnableReadAlong, false), Token);
        }

        (await IsQueuedAsync()).Should().BeFalse();
        (await With((manager, _) => manager.RequestAsync(_ebook, _audiobook, Token))).Should().Be(ReadAlongRequestOutcome.TurnedOffForLibrary);
        (await MakeAsync()).Should().BeNull();
    }

    [Fact]
    public async Task A_low_match_is_offered_with_a_warning_and_no_match_is_not_offered()
    {
        await SeedAsync();
        _maker.Coverage = 0.72;
        await MakeAsync();
        (await DescribeAsync(isAdmin: false)).Should().BeEquivalentTo(new { Status = ReadAlongStatus.Ready, Coverage = 0.72, MayBeAnotherEdition = true }, o => o.ExcludingMissingMembers());

        _maker.Coverage = 0.1;
        (await MakeAsync())!.Status.Should().Be(ReadAlongStatus.NoMatch);
        (await DescribeAsync(isAdmin: false)).Should().BeNull();
        (await DescribeAsync(isAdmin: true))!.Status.Should().Be(ReadAlongStatus.NoMatch);
        (await IsQueuedAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task A_book_that_keeps_failing_is_given_up_until_an_admin_tries_again()
    {
        await SeedAsync();
        _maker.Failure = new SpeechReaderException("The audio could not be understood.");

        for (var attempt = 0; attempt < ReadAlongManager.MostAttempts; attempt++)
        {
            (await IsQueuedAsync()).Should().BeTrue();
            (await MakeAsync())!.LastError.Should().Be("The audio could not be understood.");
        }

        (await IsQueuedAsync()).Should().BeFalse();
        (await DescribeAsync(isAdmin: true))!.Error.Should().Be("The audio could not be understood.");
        await With((manager, _) => manager.RetryFailedAsync(Token));
        _tasks.Received().QueueMakeReadAlong(_ebook, _audiobook, Arg.Any<string?>());
    }

    [Fact]
    public async Task A_model_that_cannot_be_downloaded_tells_the_admin_and_is_tried_again_later()
    {
        await SeedAsync();
        _maker.Failure = new ModelFileException("The speech model could not be downloaded.");

        for (var attempt = 0; attempt <= ReadAlongManager.MostAttempts; attempt++) await MakeAsync();

        (await IsQueuedAsync()).Should().BeTrue();
        await _notices.Received().RaiseAsync(AdminNotificationSeverity.Warning, Arg.Any<string>(), "The speech model could not be downloaded.", Arg.Any<string>(), true);
    }

    [Fact]
    public async Task Turning_it_off_stops_a_book_that_is_being_made()
    {
        await SeedAsync();
        _maker.Before = () => SwitchAsync(false);

        (await MakeAsync())!.Status.Should().Be(ReadAlongStatus.NotMade);

        _maker.Before = null;
        await SwitchAsync(true);
        (await IsQueuedAsync()).Should().BeTrue();
    }

    [Fact]
    public async Task The_timings_are_kept_beside_the_book_when_the_library_asks_and_can_be_removed()
    {
        await SeedAsync(saveBeside: true);

        (await MakeAsync())!.IsBesideBook.Should().BeTrue();
        File.Exists(ReadAlongStore.BesidePath(EbookPath)).Should().BeTrue();
        (await IsQueuedAsync()).Should().BeFalse();

        (await With((manager, _) => manager.RemoveFilesBesideBooksAsync(_ebooks.Id, Token))).Should().Be(1);
        (await With((manager, _) => manager.RemoveFilesBesideBooksAsync(_audiobooks.Id, Token))).Should().BeNull();
        File.Exists(ReadAlongStore.BesidePath(EbookPath)).Should().BeFalse();
        File.Exists(EbookPath).Should().BeTrue();
    }

    [Fact]
    public async Task Books_can_be_linked_and_unlinked_by_hand()
    {
        await SeedAsync();
        await using var db = _database.NewContext();
        var editions = new EditionRepository(db);

        (await editions.UnlinkAsync(_audiobook, Token)).Should().BeTrue();
        db.ChangeTracker.Clear();
        (await new ReadAlongRepository(db).FindAsync(_ebook, _audiobook, Token)).Should().BeNull();

        (await editions.LinkAsync(_audiobook, _ebook, Token)).Should().BeTrue();
        db.ChangeTracker.Clear();
        (await new ReadAlongRepository(db).FindAsync(_ebook, _audiobook, Token)).Should().NotBeNull();
        (await editions.LinkAsync(_audiobook, Guid.NewGuid(), Token)).Should().BeFalse();
    }

    [Fact]
    public async Task Without_timings_the_place_is_carried_over_by_percentage()
    {
        await SeedAsync();
        var account = new User { Email = _tag + "@example.com", DisplayName = "Reader" };
        var profile = new UserProfile { Name = "Sam", UserId = account.Id };
        await using var db = _database.NewContext();
        db.AddRange(account, profile, new UserReadingState { ProfileId = profile.Id, MediaItemId = _ebook, Progress = 0.5, Locator = """{"href":"content/one.xhtml"}""", LastReadAt = DateTime.UtcNow });
        await db.SaveChangesAsync(Token);

        var place = await With((manager, other) => new EditionManager(
            new EditionRepository(other), new BookRepository(other, new Vora.Application.Books.Details.CatalogCredits([], [])), new ReadingStateRepository(other), manager, _opener, _tasks, NullLogger<EditionManager>.Instance)
            .FindPlaceAsync(profile.Id, _audiobook, _ebook, MediaAccessFilter.Everything, Token));

        place.Should().BeEquivalentTo(new { PositionSeconds = 30d, Progress = 0.5, IsExact = false }, o => o.ExcludingMissingMembers());
        (await new ReadingStateRepository(db).CountReadersSinceAsync(DateTime.UtcNow.AddMinutes(-2), Token)).Should().BeGreaterThan(0);
    }

    private sealed class Maker(ReadAlongStore store) : IReadAlongMaker
    {
        public double Coverage { get; set; } = 0.95;
        public Exception? Failure { get; set; }
        public Func<Task>? Before { get; set; }

        public async Task<ReadAlongMap> MakeAsync(ReadAlongRequest request, IProgress<ReadAlongProgress>? progress = null, CancellationToken cancellationToken = default)
        {
            if (Before is { } before) await before();
            if (request.BeforeListening is { } wait) await wait();
            cancellationToken.ThrowIfCancellationRequested();
            if (Failure is { } failure) throw failure;
            var map = new ReadAlongMap(ReadAlongMap.CurrentVersion, BookFingerprint.Of(request.BookPath), BookFingerprint.Of(request.Audio), "base", Coverage, 1,
                [new EbookNarrationPart("content/one.xhtml", "audiobook", [new EbookNarrationItem("vora-s1", 0, 2)])]);
            store.Save(map, request.ReadAlongFolder);
            return map;
        }
    }
}
