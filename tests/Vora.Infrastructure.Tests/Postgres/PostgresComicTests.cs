using Vora.Application.Tasks;
using Vora.Application.Books.Reading;
using Vora.Application.Books;
using Microsoft.Extensions.Caching.Memory;
using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Media;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Analysis;
using Vora.Application.Books.Import;
using Vora.Application.Books.Details;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Comics.Details;
using Vora.Application.Comics.Panels;
using Vora.Application.Comics.Pdf;
using Vora.Application.Comics.Scanning;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Net;
using Vora.Application.Posters;
using Vora.Application.Requests;
using Vora.Application.ReaderApps;
using Vora.Application.ReaderApps.Opds;
using Vora.Application.Settings;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Backups;
using Vora.Infrastructure.Backups.Sections;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Infrastructure.Tests.Backups;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using CatalogIssueQuery = Vora.Plugins.Dtos.ComicIssueQuery;
using CatalogSeriesQuery = Vora.Plugins.Dtos.ComicSeriesQuery;
using ComicIssueQuery = Vora.Application.Comics.ComicIssueQuery;
using ComicSeriesQuery = Vora.Application.Comics.ComicSeriesQuery;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresComicTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private static readonly byte[] Page = Png();

    private readonly string _root = Directory.CreateTempSubdirectory("vora-comics-").FullName;
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly IBookArrivals _arrivals = Substitute.For<IBookArrivals>();
    private readonly MediaAccessFilter _everything = MediaAccessFilter.Everything;

    private string Shelf => Path.Combine(_root, "comics");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static byte[] Png()
    {
        using var image = new Image<Rgb24>(40, 60);
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    private string Add(string relative, int pages = 3, string? info = null)
    {
        var path = Path.Combine(Shelf, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Shelf);
        using var output = File.Create(path);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        for (var i = 0; i < pages; i++)
        {
            using var entry = zip.CreateEntry($"{i:D3}.png").Open();
            entry.Write(Page);
        }
        if (info != null)
        {
            using var entry = zip.CreateEntry("ComicInfo.xml").Open();
            entry.Write(Encoding.UTF8.GetBytes($"<ComicInfo>{info}</ComicInfo>"));
        }
        return path;
    }

    private string AddIssue(int number, int volume = 1, int year = 2016, string copy = "", string? info = null) =>
        Add($"Harbor Watch/Volume {volume} ({year})/Harbor Watch ({year}) Volume {volume} Issue {number:D3}{copy}.cbz", info: info);

    private async Task SeedAsync(string? defaultRating = null)
    {
        Directory.CreateDirectory(Shelf);
        await using var db = database.NewContext();
        var account = new User { Email = _tag + "@example.com", DisplayName = "Reader " + _tag };
        db.AddRange(
            new MediaLibrary { Id = _libraryId, Name = "Comics " + _tag, Type = LibraryType.Comic, FolderPaths = [Shelf], DefaultAgeRating = defaultRating },
            account,
            new UserProfile { Id = _profileId, Name = "Sam", UserId = account.Id });
        await db.SaveChangesAsync(Token);
    }

    private async Task<BookScanResult> ScanAsync(string? only = null)
    {
        await using var db = database.NewContext();
        var media = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var gate = new ReferenceWriteGate();
        var cache = new ComicPageCache(Path.Combine(_root, "pages"), 100_000_000, NullLogger<ComicPageCache>.Instance);
        var covers = new BookCoverStore(Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, "artwork") }), NullLogger<BookCoverStore>.Instance);
        var reader = new ComicReader(cache, Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>());
        var comics = new ComicScanRepository(db, media, gate);
        var rules = Substitute.For<IReadingRulesHistory>();
        rules.InUseSinceAsync(ReadingRules.Comics).Returns(new DateTime(2026, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        var manager = new ComicScanManager(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), new SystemSettingsRepository(db), comics, new BookScanRepository(db, media, gate),
            media, NoSeriesCanvases.Instance, new ComicFileReader(reader, covers), new ComicTwins(comics, new ComicComparer(reader)), cache, _notifier, _arrivals, new FileGenreFiller(new FileGenreRepository(db), NullLogger<FileGenreFiller>.Instance), rules, NullLogger<ComicScanManager>.Instance);
        return only == null
            ? await manager.ScanLibraryAsync(_libraryId, false, Substitute.For<ITaskProgressReporter>(), Token)
            : await manager.ScanFolderOfAsync(_libraryId, only, Token);
    }

    private async Task<List<ComicIssue>> IssuesAsync()
    {
        await using var db = database.NewContext();
        return await db.ComicIssues.AsNoTracking().AsSplitQuery().Include(i => i.MediaParts).Include(i => i.ComicRun).Include(i => i.ComicSeries)
            .Where(i => i.LibraryId == _libraryId).OrderBy(i => i.ReadingOrder).ToListAsync(Token);
    }

    private async Task<T> UseAsync<T>(Func<ComicRepository, ComicReadingManager, Task<T>> act)
    {
        await using var db = database.NewContext();
        var comics = new ComicRepository(db, new CatalogCredits([], []));
        return await act(comics, new ComicReadingManager(comics, new ReadingStateRepository(db), Watchlist(db), _notifier));
    }

    private ReadingWatchlist Watchlist(VoraDbContext db)
    {
        var requests = Substitute.For<IRequestRepository>();
        requests.GetRequestsAsync(Arg.Any<IEnumerable<string>>(), Arg.Any<string>()).Returns([]);
        return new ReadingWatchlist(
            new ReadingWatchlistRepository(db), new ReadingImportRepository(db), new MediaRepository(NullLogger<MediaRepository>.Instance, db),
            requests, new SpoilerGuard(db), _notifier, NullLogger<ReadingWatchlist>.Instance);
    }

    private async Task<T> WatchlistAsync<T>(Func<ReadingWatchlist, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(Watchlist(db));
    }

    private async Task<List<Application.Watchlist.ViewModels.WatchlistItemVM>> WantedAsync(MediaAccessFilter? access = null)
    {
        await using var db = database.NewContext();
        var entries = await new ReadingWatchlistRepository(db).GetEntriesAsync(_profileId, Token);
        return await Watchlist(db).DescribeAsync(entries, MediaViewer.Everyone with { Access = access ?? new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_libraryId] } }, Token);
    }

    private Task<bool> WantAsync(WatchlistRequest title) => WatchlistAsync(list => list.ToggleAsync(_profileId, title, Token));

    private Task<bool> WantAsync(Guid id) => WatchlistAsync(async list =>
        await list.ToggleAsync(_profileId, await list.GetTitleAsync(id, Token) ?? throw new InvalidOperationException("No such series."), Token));

    private static WatchlistRequest Run(string title, int? year, string id = "1", string provider = "kapowarr_requester") =>
        new() { Type = "Comic", ExternalId = id, ProviderId = provider, Title = title, Year = year };

    private static byte[] Drawn(int story, int page)
    {
        var random = new Random(story * 1000 + page);
        using var image = new Image<Rgb24>(240, 360);
        for (var row = 0; row < 6; row++)
        {
            for (var column = 0; column < 4; column++)
            {
                var shade = (byte)random.Next(256);
                for (var y = 0; y < 60; y++)
                {
                    for (var x = 0; x < 60; x++) image[column * 60 + x, row * 60 + y] = new Rgb24(shade, shade, shade);
                }
            }
        }
        using var output = new MemoryStream();
        image.SaveAsPng(output);
        return output.ToArray();
    }

    private string Draw(string relative, int story, int pages = 8, int skipped = 0, string name = "{0}.png", bool advertisements = false)
    {
        var path = Path.Combine(Shelf, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? Shelf);
        using var output = File.Create(path);
        using var zip = new ZipArchive(output, ZipArchiveMode.Create);
        for (var i = skipped; i < pages; i++)
        {
            using var entry = zip.CreateEntry(string.Format(name, i.ToString("D3"))).Open();
            entry.Write(advertisements && i < 12 ? Drawn(story + 500, i) : Drawn(story, advertisements ? i - 12 : i));
        }
        return path;
    }

    private async Task ReadAgainAsync()
    {
        foreach (var file in Directory.EnumerateFiles(Shelf, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(file, new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        await using (var db = database.NewContext())
        {
            await db.MediaParts.Where(p => p.FilePath.StartsWith(Shelf)).ExecuteUpdateAsync(set => set.SetProperty(p => p.LastAnalyzedAt, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc)), Token);
        }
        await ScanAsync();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Different_comics_with_one_number_each_get_their_own_place_and_keep_it()
    {
        await SeedAsync();
        const string folder = "Harbor Watch/Volume 1 (2016)/Harbor Watch (2016) Volume 1 Issue 001";
        Draw($"{folder}.cbz", story: 1);
        Draw($"{folder} (1).cbz", story: 1, skipped: 1);
        Draw($"{folder} (2).cbz", story: 2, name: "Harbor Watch - The Short Winter 01/page {0}.png");
        Draw($"{folder} (3).cbz", story: 3);
        Draw($"{folder} (4).cbz", story: 1, pages: 20, advertisements: true);
        await ScanAsync();

        var issues = await IssuesAsync();
        issues.Select(i => (i.Title, i.MediaParts.Count)).Should().BeEquivalentTo([
            ("Harbor Watch #1", 3), ("Harbor Watch #1: Harbor Watch - The Short Winter", 1), ("Harbor Watch #1", 1)]);
        issues[0].MediaParts.Should().HaveCount(3);

        await ReadAgainAsync();
        (await IssuesAsync()).Select(i => (i.Id, i.IssueKey, i.MediaParts.Count)).Should().Equal(issues.Select(i => (i.Id, i.IssueKey, i.MediaParts.Count)));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Reading_a_library_again_leaves_the_covers_alone_and_lists_what_is_misnamed()
    {
        await SeedAsync();
        const string folder = "Harbor Watch/Volume 1 (2016)/Harbor Watch (2016) Volume 1 Issue";
        Draw($"{folder} 001.cbz", story: 1);
        var extra = Draw($"{folder} 001 (1).cbz", story: 2);
        var annual = Draw($"{folder} 002 - 700.5.cbz", story: 3, name: "Harbor Watch Annual 002/{0}.png");
        await ScanAsync();
        await using var db = database.NewContext();
        await db.ComicIssues.Where(i => i.LibraryId == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(i => i.PosterUrl, "/kept.jpg"), Token);
        var readAgainAt = DateTime.UtcNow;

        await ReadAgainAsync();

        (await IssuesAsync()).Should().HaveCount(3).And.OnlyContain(i => i.PosterUrl == "/kept.jpg");
        var comics = new ComicScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate());
        var listed = await new ComicMisnamedFiles(new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), comics).ListAsync(_libraryId, Token);
        listed.Select(file => (file.FilePath, file.SharesItsNumber)).Should().BeEquivalentTo([(extra, true), (annual, false)]);
        (await comics.GetLibrariesReadBeforeAsync(readAgainAt, Token)).Should().NotContain(_libraryId);
        (await comics.GetLibrariesReadBeforeAsync(DateTime.UtcNow.AddHours(1), Token)).Should().Contain(_libraryId);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task When_the_first_file_leaves_the_comic_shows_the_cover_and_pages_of_the_next()
    {
        await SeedAsync();
        const string folder = "Harbor Watch/Volume 1 (2016)/Harbor Watch (2016) Volume 1 Issue 001";
        var right = Draw($"{folder}.cbz", story: 1);
        var wrong = Draw($"{folder} (1).cbz", story: 1, skipped: 1);
        await ScanAsync();
        var before = (await IssuesAsync()).Should().ContainSingle().Which;
        await using (var db = database.NewContext())
        {
            await db.MediaParts.Where(p => p.FilePath == right).ExecuteUpdateAsync(set => set.SetProperty(p => p.PartNumber, 5), Token);
            await db.ComicIssues.Where(i => i.Id == before.Id).ExecuteUpdateAsync(set => set.SetProperty(i => i.PosterUrl, "/wrong.jpg").SetProperty(i => i.PageCount, 7), Token);
        }

        File.Delete(wrong);
        Draw($"{folder} (1).cbz", story: 2);
        await ReadAgainAsync();

        var issues = await IssuesAsync();
        issues.Should().HaveCount(2);
        (issues[0].Id, issues[0].PosterUrl, issues[0].PageCount, issues[0].ComicSeries.PosterUrl).Should().Be((before.Id, before.PosterUrl, 8, before.PosterUrl));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_file_with_only_a_cover_never_opens_before_the_comic()
    {
        await SeedAsync();
        const string folder = "Harbor Watch/Volume 1 (2016)/Harbor Watch (2016) Volume 1 Issue 004";
        Draw($"{folder}.cbz", story: 1, pages: 1);
        var whole = Draw($"{folder} (1).cbz", story: 2);
        Draw($"{folder} (2).cbz", story: 3, pages: 1);
        await ScanAsync();

        for (var round = 0; round < 2; round++)
        {
            var issue = (await IssuesAsync()).Should().ContainSingle().Which;
            issue.PageCount.Should().Be(8);
            issue.MediaParts.Should().HaveCount(3);
            issue.MediaParts.MinBy(p => p.PartNumber)?.FilePath.Should().Be(whole);
            await ReadAgainAsync();
        }
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_starts_at_number_one_and_the_numbers_below_it_come_after_the_last()
    {
        await SeedAsync();
        const string folder = "Harbor Watch/Volume 1 (2016)/Harbor Watch (2016) Volume 1 Issue";
        foreach (var number in new[] { "-1", "000", "001", "002" }) Draw($"{folder} {number}.cbz", story: number.GetHashCode() % 1000);
        Draw($"{folder} 001 - 700.5.cbz", story: 77, name: "Harbor Watch Annual 001/{0}.png");
        await ScanAsync();

        var issues = await IssuesAsync();
        issues.Select(i => i.Title).Should().Equal("Harbor Watch #1", "Harbor Watch #2", "Harbor Watch #-1", "Harbor Watch #0", "Harbor Watch Annual #1");
        issues[0].ComicSeries.PosterUrl.Should().Be(issues[0].PosterUrl).And.NotBeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_file_filed_in_the_wrong_volume_moves_with_its_place_favorite_and_edits()
    {
        await SeedAsync();
        Draw("Harbor Watch/Volume 2 (1999)/Harbor Watch (1999) Volume 2 Issue 003.cbz", story: 5, name: "Harbor Watch v2 003/{0}.png");
        var misfiled = Draw("Harbor Watch/Volume 1 (1963)/Harbor Watch (1963) Volume 1 Issue 003.cbz", story: 6);
        await ScanAsync();
        var before = (await IssuesAsync()).Single(i => i.ComicRun.VolumeNumber == 1);
        await using (var db = database.NewContext())
        {
            db.Add(new UserReadingState { ProfileId = _profileId, MediaItemId = before.Id, PageIndex = 4, Progress = 0.5, LastReadAt = DateTime.UtcNow });
            db.Add(new ProfileFavorite { ProfileId = _profileId, MediaItemId = before.Id });
            var edited = await db.ComicIssues.SingleAsync(i => i.Id == before.Id, Token);
            (edited.StoryTitle, edited.LockedFields) = ("The Long Night", [nameof(ComicIssue.StoryTitle), nameof(ComicIssue.Cast)]);
            db.Add(new MediaCastMember { MediaItemId = before.Id, Roles = MediaCastRole.Writer, Actor = new Actor { Name = "Writer " + _tag } });
            await db.SaveChangesAsync(Token);
        }

        File.Delete(misfiled);
        Draw("Harbor Watch/Volume 1 (1963)/Harbor Watch (1963) Volume 1 Issue 003.cbz", story: 5, name: "Harbor Watch v2 003/{0}.png");
        await ReadAgainAsync();

        var after = (await IssuesAsync()).Should().ContainSingle().Which;
        (after.ComicRun.VolumeNumber, after.MediaParts.Count, after.StoryTitle).Should().Be((2, 2, "The Long Night"));
        await using var check = database.NewContext();
        (await check.MediaCastMembers.Include(c => c.Actor).SingleAsync(c => c.MediaItemId == after.Id, Token)).Actor.Name.Should().Be("Writer " + _tag);
        (await check.UserReadingStates.SingleAsync(s => s.ProfileId == _profileId, Token)).MediaItemId.Should().Be(after.Id);
        (await check.ProfileFavorites.SingleAsync(f => f.ProfileId == _profileId, Token)).MediaItemId.Should().Be(after.Id);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Genres_in_ComicInfo_are_kept_and_a_normal_scan_fills_in_comics_scanned_before()
    {
        await SeedAsync();
        AddIssue(1, info: "<Genre>superhero, Space Opera</Genre>");
        AddIssue(2);
        await ScanAsync();
        (await IssuesAsync()).Select(i => string.Join("|", i.Keywords ?? ["?"])).Should().Equal("Superhero|Space Opera", "");

        await using (var db = database.NewContext())
        {
            await db.ComicIssues.Where(i => i.LibraryId == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(i => i.Keywords, (List<string>?)null), Token);
        }
        var again = await ScanAsync();

        again.ChangedAnything.Should().BeFalse();
        (await IssuesAsync()).Select(i => string.Join("|", i.Keywords ?? ["?"])).Should().Equal("Superhero|Space Opera", "");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Another_servers_history_finds_issues_by_file_and_by_number_once()
    {
        await SeedAsync();
        var file = AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var issues = await IssuesAsync();
        await WantAsync(issues[0].Id);
        var history = new ReadingHistory([
            new ReadTitle { Kind = ReadTitleKind.Comic, Title = "Renamed", Path = "/elsewhere/" + Path.GetFileName(file), Size = new FileInfo(file).Length, IsFinished = true, FinishedAt = new DateTime(2024, 1, 5, 9, 0, 0, DateTimeKind.Utc) },
            new ReadTitle { Kind = ReadTitleKind.Comic, Title = "Two", Series = "Harbor Watch (2016)", Number = "2", PageIndex = 1, Progress = 0.5, LastReadAt = new DateTime(2024, 1, 6, 9, 0, 0, DateTimeKind.Utc) }]);

        var mine = new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_libraryId] };
        var hidden = await ImportAsync(history, new MediaAccessFilter { HasAllLibraryAccess = false });
        var first = await ImportAsync(history, mine);
        var second = await ImportAsync(history, mine);

        hidden.InLibrary.Should().Be(0);
        first.Should().BeEquivalentTo(new { Comics = 2, InLibrary = 2, NewlyRead = 1, DatesAdded = 1, Started = 1, PlacesAdded = 1 });
        second.Should().BeEquivalentTo(new { NewlyRead = 0, AlreadyRead = 1, DatesAdded = 0, Started = 0 });
        (await WantedAsync()).Should().BeEmpty("the series was started");
        await using var db = database.NewContext();
        var states = await db.UserReadingStates.Where(state => state.ProfileId == _profileId).ToDictionaryAsync(state => state.MediaItemId, Token);
        states[issues[0].Id].IsFinished.Should().BeTrue();
        states[issues[1].Id].Should().BeEquivalentTo(new { PageIndex = (int?)1, Progress = 0.5 });
    }

    private async Task<ReadingImportVM> ImportAsync(ReadingHistory history, MediaAccessFilter access)
    {
        await using var db = database.NewContext();
        return await new ReadingImportManager(new ReadingImportRepository(db), Substitute.For<Application.Books.Reading.IEbookPlaces>(), Watchlist(db), _notifier, NullLogger<ReadingImportManager>.Instance)
            .RunAsync(_profileId, "Made-up server", history, false, true, access, Token);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_wanted_series_is_on_the_list_until_an_issue_of_it_is_started_or_read()
    {
        await SeedAsync();
        AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var issues = await IssuesAsync();
        var series = issues[0].ComicSeriesId;

        (await WantAsync(issues[1].Id)).Should().BeTrue("an issue stands for its series");
        (await WantedAsync()).Should().ContainSingle().Which.Should().BeEquivalentTo(new { MediaItemId = (Guid?)series, Type = "Comic", Title = "Harbor Watch" });
        (await WantedAsync(new MediaAccessFilter { HasAllLibraryAccess = false })).Should().BeEmpty();
        (await WantAsync(series)).Should().BeFalse();

        await WantAsync(series);
        await ReadAsync(issues[0].Id, 1);
        (await WantedAsync()).Should().BeEmpty();

        await WantAsync(series);
        await ReadAsync(issues[0].Id, 2);
        (await WantedAsync()).Should().ContainSingle("going on with an issue leaves the list alone");

        await UseAsync((_, reading) => reading.SetSeriesFinishedAsync(_profileId, series, true, null, _everything, Token));
        (await WantedAsync()).Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_wanted_run_lights_up_only_when_that_run_arrives()
    {
        await SeedAsync();
        await WantAsync(Run("The Harbor Watch", 2020, "20"));
        await WantAsync(Run("Paper Lanterns", null, "77", "anilist_discovery"));
        AddIssue(1);
        await ScanAsync();
        (await WantedAsync()).Should().HaveCount(2).And.OnlyContain(row => row.MediaItemId == null);

        AddIssue(1, volume: 2, year: 2020);
        Add("Paper Lanterns/Paper Lanterns v01.cbz");
        await ScanAsync();
        var series = (await IssuesAsync()).Select(issue => issue.ComicSeriesId).Distinct().ToList();

        (await WantedAsync()).Select(row => row.MediaItemId).Should().BeEquivalentTo(series.Cast<Guid?>());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Asking_for_a_wanted_series_keeps_one_entry_and_another_run_gets_its_own()
    {
        await SeedAsync();
        await WantAsync(Run("Harbor Watch", null, "77", "anilist_discovery"));
        await WatchlistAsync(async list => { await list.AddAsync(_profileId, Run("Harbor Watch", 2016, "16"), Token); return true; });
        await WatchlistAsync(async list => { await list.AddAsync(_profileId, Run("Harbor Watch", 2020, "20"), Token); return true; });
        await WatchlistAsync(async list => { await list.AddAsync(_profileId, Run("Harbor Watch", 2020, "20"), Token); return true; });

        (await WantedAsync()).Select(row => (row.ExternalId, row.ReleaseDate?.Year)).Should().BeEquivalentTo([("16", (int?)2016), ("20", (int?)2020)]);
    }

    private Task<ComicReadingStateVM?> ReadAsync(Guid issue, int page) =>
        UseAsync((_, reading) => reading.SavePlaceAsync(_profileId, issue, new ComicPlaceUpdate(page, "Tablet"), _everything, Token));

    private Task<ComicSeriesDetailsVM?> SeriesAsync(Guid id) => UseAsync((comics, _) => comics.GetSeriesAsync(id, _profileId, _everything, Token));

    private Task<List<ContinueReadingComicVM>> ContinueAsync() => UseAsync((comics, _) => comics.GetContinueReadingAsync(_profileId, _everything, 10, Token));

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_reading_app_browses_comics_page_by_page_and_shares_the_page_you_are_on()
    {
        await SeedAsync();
        var path = AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var issue = (await IssuesAsync())[0];
        var document = await ReaderAppFiles.FingerprintAsync(path, Token);

        await using var db = database.NewContext();
        var repository = new ReaderAppRepository(db);
        var comics = new ComicRepository(db, new CatalogCredits([], []));
        var files = new ReaderAppFiles(repository, Substitute.For<ITaskQueueManager>(), new MemoryCache(new MemoryCacheOptions()), NullLogger<ReaderAppFiles>.Instance);
        async Task<T?> SyncAsync<T>(Func<KoreaderSyncManager, Task<T>> act)
        {
            await using var own = database.NewContext();
            return await act(new KoreaderSyncManager(
                repository, files, Substitute.For<IReadingManager>(), new ComicReadingManager(new ComicRepository(own, new CatalogCredits([], [])), new ReadingStateRepository(own), Watchlist(own), _notifier),
                Substitute.For<IEbookShelf>(), Options.Create(new StoragePathsOptions()), TimeProvider.System, Substitute.For<Vora.Application.Books.Activity.IReadingActivity>(), NullLogger<KoreaderSyncManager>.Instance));
        }
        await files.RecogniseAsync(issue.MediaParts.Single().Id, path, Token);

        await SyncAsync(sync => sync.SavePlaceAsync(_profileId, new KoreaderPlaceDto { Document = document, Progress = "2", Percentage = 0.66, Device = "Kobo" }, _everything, Token));
        (await UseAsync((_, reading) => reading.GetStateAsync(_profileId, issue.Id, _everything, Token)))?.PageIndex.Should().Be(1);
        await ReadAsync(issue.Id, 0);
        (await SyncAsync(sync => sync.GetPlaceAsync(_profileId, document, _everything, Token)))?.Progress.Should().Be("1");
        await ReadAsync(issue.Id, 1);

        var catalog = new OpdsCatalog(Substitute.For<IBookRepository>(), comics, repository, TimeProvider.System);
        var streamOnly = new OpdsReader(_profileId, new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [_libraryId] }, CanDownload: false);
        var series = (await catalog.ComicsAsync(streamOnly, false, 1, Token)).Doors.Should().ContainSingle().Which;
        var shelf = await catalog.ComicSeriesAsync(streamOnly, Guid.Parse(series.Path["comics/".Length..]), 1, Token);
        shelf?.Publications.Select(p => p.Title).Should().Equal("Harbor Watch #1", "Harbor Watch #2");
        shelf?.Publications[0].Stream.Should().Be(new OpdsStream($"pages/{issue.Id}/{issue.MediaParts.Single().Id}/{{pageNumber}}?width={{maxWidth}}", 3, 2));
        shelf?.Publications.Should().OnlyContain(p => p.Files.Count == 0);
        (await catalog.ContinueAsync(streamOnly, Token)).Publications.Should().ContainSingle().Which.Id.Should().Be(issue.Id);
        (await catalog.ComicsAsync(streamOnly with { Access = new MediaAccessFilter { AllowedComicRatings = ["Everyone"], BlockUnratedContent = true } }, false, 1, Token)).Doors.Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Files_become_series_runs_and_issues_and_a_second_scan_changes_nothing()
    {
        await SeedAsync();
        AddIssue(10);
        AddIssue(2);
        AddIssue(1, volume: 2, year: 2020);
        AddIssue(2, copy: " (1)");
        Add("Paper Lanterns/Paper Lanterns v01.cbz");

        var first = await ScanAsync();
        var second = await ScanAsync();

        first.Failed.Should().Be(0);
        second.ChangedAnything.Should().BeFalse();
        var issues = (await IssuesAsync()).Where(i => i.ComicSeries.Title == "Harbor Watch").ToList();
        issues.Select(i => i.Title).Should().Equal("Harbor Watch #2", "Harbor Watch #10", "Harbor Watch #1");
        issues[0].MediaParts.Should().HaveCount(2);
        issues.Should().OnlyContain(i => i.PageCount == 3 && i.PosterUrl != null);

        var page = await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId }, _profileId, _everything, Token));
        page.Items.Select(s => (s.Title, s.Issues, s.Unread)).Should().Equal(("Harbor Watch", 3, 3), ("Paper Lanterns", 1, 1));
        var series = await SeriesAsync(page.Items[0].Id);
        series?.Runs.Select(r => (r.StartYear, r.Issues)).Should().Equal((2016, 2), (2020, 1));
        series?.UpNext?.Kind.Should().Be(ComicUpNextKind.Start);
        series?.UpNext?.Issue.Title.Should().Be("Harbor Watch #2");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_requested_run_is_found_by_its_id_or_else_by_name_and_year()
    {
        await SeedAsync();
        var (name, known) = ("Quiet Harbor h" + _tag, "cv" + _tag);
        Add($"{name}/Volume 1 (2016)/{name} (2016) Volume 1 Issue 001.cbz");
        Add($"{name}/Volume 2 (2020)/{name} (2020) Volume 2 Issue 001.cbz");
        await ScanAsync();
        await using var db = database.NewContext();
        var series = await db.ComicSeries.SingleAsync(s => s.Title == name, Token);
        await db.ComicRuns.Where(r => r.ComicSeriesId == series.Id && r.StartYear == 2020).ExecuteUpdateAsync(set => set.SetProperty(r => r.ComicVineId, known), Token);
        var shelf = new RequestedBookRepository(db);

        (await shelf.FindComicSeriesAsync(RequestedComic.Of(known, "Another name", null), Token)).Should().Be(series.Id);
        (await shelf.FindComicSeriesAsync(RequestedComic.Of("1", "The " + name, 2016), Token)).Should().Be(series.Id);
        (await shelf.FindComicSeriesAsync(RequestedComic.Of("1", name, 2020), Token)).Should().BeNull();
        (await shelf.FindComicSeriesAsync(RequestedComic.Of("1", name, 2017), Token)).Should().BeNull();
        (await shelf.FindComicSeriesAsync(RequestedComic.Of(known + "#1", name + " #1", 2020), Token)).Should().Be(series.Id);
        (await shelf.FindComicSeriesAsync(RequestedComic.Of(known + "#2", name + " #2", 2020), Token)).Should().BeNull();
        (await shelf.FindComicSeriesAsync(RequestedComic.Of("1#1", name + " #1", 2016), Token)).Should().Be(series.Id);
        var runId = await db.ComicRuns.Where(r => r.ComicSeriesId == series.Id && r.StartYear == 2020).Select(r => r.Id).SingleAsync(Token);
        (await shelf.GetComicRunAsync(runId, Token)).Should().BeEquivalentTo(new { SeriesTitle = name, ComicVineId = known, Year = 2020, Issues = new[] { new { Number = "1" } } });
        (await shelf.FindComicSeriesAsync(RequestedComic.Of("1", name, null), Token)).Should().BeNull();
        (await new ReadingApprovalRepository(db).GetComicSeriesNameAsync(RequestedComic.Of("1", name, null).SeriesKey, Token)).Should().Be(name);
        await _arrivals.Received(1).ArrivedAsync(_libraryId, Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 2), Arg.Any<CancellationToken>());

        await db.ComicIssues.Where(i => i.ComicSeriesId == series.Id).ExecuteUpdateAsync(set => set.SetProperty(i => i.MissingSince, DateTime.UtcNow), Token);
        (await shelf.FindComicSeriesAsync(RequestedComic.Of(known, name, 2020), Token)).Should().BeNull();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task The_details_in_a_file_fill_people_arcs_and_rating()
    {
        await SeedAsync();
        AddIssue(1, info: $"<Series>Harbor Watch</Series><Number>1</Number><Title>Low Tide</Title><Writer>Ada {_tag}</Writer><Penciller>Ben {_tag}</Penciller><StoryArc>Storm {_tag}</StoryArc><StoryArcNumber>1</StoryArcNumber><Characters>Keeper {_tag}</Characters><AgeRating>Teen</AgeRating><Publisher>Tidewater {_tag}</Publisher><Year>2016</Year><Month>4</Month>");

        await ScanAsync();

        var id = (await IssuesAsync()).Single().Id;
        var issue = await UseAsync((comics, _) => comics.GetIssueAsync(id, _profileId, _everything, Token));
        issue?.StoryTitle.Should().Be("Low Tide");
        issue?.People.Select(p => p.Name).Should().BeEquivalentTo("Ada " + _tag, "Ben " + _tag);
        issue?.Topics.Select(t => t.Kind).Should().BeEquivalentTo([ComicTopicKind.StoryArc, ComicTopicKind.Character]);
        issue?.AgeRating.Should().NotBeNullOrEmpty();
        issue?.ReleaseDate.Should().Be(new DateOnly(2016, 4, 1));

        var arcs = await UseAsync((comics, _) => comics.ListTopicsAsync(ComicTopicKind.StoryArc, _libraryId, _profileId, _everything, Token));
        var arc = arcs.Should().ContainSingle().Subject;
        (await UseAsync((comics, _) => comics.ListIssuesAsync(new ComicIssueQuery { TopicId = arc.Id }, _profileId, _everything, Token))).Total.Should().Be(1);
        (await UseAsync((comics, _) => comics.ListPeopleAsync(_libraryId, _profileId, _everything, cancellationToken: Token))).Should().HaveCount(2);
        (await UseAsync((comics, _) => comics.ListPublishersAsync(_libraryId, _everything, Token))).Should().ContainSingle().Which.Series.Should().Be(1);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task People_and_topics_are_shared_between_issues_however_their_names_are_written()
    {
        await SeedAsync();
        await EditAsync(async db =>
        {
            db.Actors.AddRange(new Actor { Name = $"Cleo_ {_tag}" }, new Actor { Name = $"Twin {_tag}" }, new Actor { Name = $"Twin {_tag}" }, new Actor { Name = $"CleoX {_tag}" });
            return await db.SaveChangesAsync(Token);
        });
        AddIssue(1, info: $"<Writer>Ada {_tag}, ADA {_tag}, Cleo_ {_tag}, Twin {_tag}</Writer><Penciller>ada {_tag}</Penciller><Characters>The Keeper {_tag}, the keeper {_tag}, Mole {_tag}</Characters><Teams>Mole {_tag}</Teams>");
        AddIssue(2, info: $"<Writer>ada {_tag}</Writer><Inker>cleo_ {_tag}</Inker><Editor>Twin {_tag}</Editor><Characters>THE KEEPER {_tag}</Characters>");
        AddIssue(1, 2, 2020, info: $"<Characters>Mole {_tag}</Characters>");

        await ScanAsync();

        var people = await UseAsync((comics, _) => comics.ListPeopleAsync(_libraryId, _profileId, _everything, null, Token));
        people.Select(p => (p.Name.ToLowerInvariant(), p.Issues)).Should().BeEquivalentTo([($"ada {_tag}", 2), ($"cleo_ {_tag}", 2), ($"twin {_tag}", 2)]);
        people.Single(p => p.Name.StartsWith("Ada", StringComparison.OrdinalIgnoreCase)).Roles.Should().Equal("Writer", "Penciller");
        (await EditAsync(db => db.Actors.CountAsync(a => a.Name.EndsWith(_tag), Token))).Should().Be(6);

        var characters = await UseAsync((comics, _) => comics.ListTopicsAsync(ComicTopicKind.Character, _libraryId, _profileId, _everything, Token));
        characters.Select(t => (t.Name.ToLowerInvariant(), t.Issues, t.Series)).Should().Equal(($"mole {_tag}", 2, 1), ($"the keeper {_tag}", 2, 1));
        (await UseAsync((comics, _) => comics.ListTopicsAsync(ComicTopicKind.Team, _libraryId, _profileId, _everything, Token))).Should().ContainSingle().Which.Issues.Should().Be(1);
    }

    private async Task<T> EditAsync<T>(Func<VoraDbContext, Task<T>> act)
    {
        await using var db = database.NewContext();
        return await act(db);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Panels_set_by_hand_stay_through_a_scan_and_come_back_from_a_backup()
    {
        await SeedAsync();
        AddIssue(1);
        await ScanAsync();
        var issue = (await IssuesAsync()).Single().Id;
        var page = new ComicPage(1, "001.png", 40, 60, false);
        Task<List<ComicPageEdit>> KeptAsync() => EditAsync(db => new ComicPageEditRepository(db).ListAsync(issue, Token));
        Task<bool> SaveAsync(List<ComicPanel>? panels, bool? credits) => EditAsync(async db =>
        {
            var edits = new ComicPageEditRepository(db);
            await edits.SavePanelsAsync(issue, page, panels, Token);
            await edits.SaveCreditsAsync(issue, page, credits, Token);
            return true;
        });

        await SaveAsync([new ComicPanel(0, 0, 1, 1)], null);
        await SaveAsync([new ComicPanel(0.5, 0, 0.5, 1), new ComicPanel(0, 0, 0.5, 1)], true);
        await ScanAsync();

        var kept = (await KeptAsync()).Should().ContainSingle().Subject;
        kept.Panels.Should().Equal(new ComicPanel(0.5, 0, 0.5, 1), new ComicPanel(0, 0, 0.5, 1));
        kept.IsCredits.Should().BeTrue();

        var archive = new MemoryBackupArchive();
        await EditAsync(async db =>
        {
            await new ComicPageEditsBackupSection(db, new BackupReferenceMapper(db)).WriteAsync(archive, Token);
            return true;
        });
        await SaveAsync(null, null);
        (await KeptAsync()).Should().BeEmpty();

        var restored = await EditAsync(db => new ComicPageEditsBackupSection(db, new BackupReferenceMapper(db)).ReadAsync(archive, Token));
        restored.RowsImported.Should().BeGreaterThan(0);
        (await KeptAsync()).Should().ContainSingle().Which.Panels.Should().HaveCount(2);

        await SaveAsync([], null);
        (await KeptAsync()).Should().ContainSingle().Which.Panels.Should().BeEmpty();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task An_issue_and_its_series_show_the_viewers_own_rating()
    {
        await SeedAsync();
        AddIssue(1);
        await ScanAsync();
        var issue = (await IssuesAsync()).Single();
        await using (var db = database.NewContext())
        {
            var ratings = new UserMediaStateRepository(db);
            await ratings.SetMediaRatingAsync(_profileId, issue.Id, 7m, isAdmin: false);
            await ratings.SetMediaRatingAsync(_profileId, issue.ComicSeriesId, 8m, isAdmin: false);
        }

        var shownIssue = await UseAsync((comics, _) => comics.GetIssueAsync(issue.Id, _profileId, _everything, Token));
        var shownSeries = await UseAsync((comics, _) => comics.GetSeriesAsync(issue.ComicSeriesId, _profileId, _everything, Token));

        (shownIssue?.MyRating, shownIssue?.ServerAdminRating).Should().Be((7m, null));
        (shownSeries?.MyRating, shownSeries?.ServerAdminRating).Should().Be((8m, null));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Details_come_from_the_copy_that_has_them()
    {
        await SeedAsync();
        AddIssue(1, copy: " (1)");
        await ScanAsync();
        AddIssue(1, info: $"<Series>Harbor Watch</Series><Number>1</Number><Title>Low Tide</Title><Writer>Ada {_tag}</Writer><Year>2016</Year><Month>4</Month>");
        await ScanAsync();

        var id = (await IssuesAsync()).Single().Id;
        var issue = await UseAsync((comics, _) => comics.GetIssueAsync(id, _profileId, _everything, Token));
        issue?.Versions.Should().HaveCount(2);
        issue?.StoryTitle.Should().Be("Low Tide");
        issue?.People.Should().ContainSingle();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_moved_file_keeps_its_issue_and_a_deleted_one_goes_to_the_trash()
    {
        await SeedAsync();
        var path = AddIssue(1);
        await ScanAsync();
        var id = (await IssuesAsync()).Single().Id;

        var moved = Path.Combine(Shelf, "Elsewhere", "Volume 1 (2016)", Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(moved) ?? Shelf);
        File.Move(path, moved);
        await ScanAsync();
        var issue = (await IssuesAsync()).Single();
        (issue.Id, issue.MissingSince).Should().Be((id, null));

        File.Delete(moved);
        await ScanAsync(moved);
        (await IssuesAsync()).Single().MissingSince.Should().NotBeNull();
        (await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId }, _profileId, _everything, Token))).Total.Should().Be(0);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_damaged_file_is_listed_once_and_taken_off_when_it_is_replaced()
    {
        await SeedAsync();
        var path = AddIssue(1);
        await File.WriteAllTextAsync(path, "not a comic", Token);

        (await ScanAsync()).Failed.Should().Be(1);
        (await ScanAsync()).Failed.Should().Be(0);

        AddIssue(1);
        await ScanAsync(path);
        (await IssuesAsync()).Should().ContainSingle();
        await using var db = database.NewContext();
        (await db.UnreadableLibraryFiles.AnyAsync(f => f.LibraryId == _libraryId, Token)).Should().BeFalse();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Continue_reading_moves_from_the_open_issue_to_the_next_one()
    {
        await SeedAsync();
        AddIssue(1);
        AddIssue(2);
        AddIssue(3);
        await ScanAsync();
        var issues = await IssuesAsync();

        (await ReadAsync(issues[0].Id, 0))?.PageIndex.Should().Be(0);
        (await ContinueAsync()).Should().BeEmpty();

        (await ReadAsync(issues[0].Id, 1))?.Progress.Should().Be(0.5);
        var open = (await ContinueAsync()).Should().ContainSingle().Subject;
        (open.Kind, open.Issue.Id).Should().Be((ComicUpNextKind.Continue, issues[0].Id));

        (await ReadAsync(issues[0].Id, 2))?.IsFinished.Should().BeTrue();
        var next = (await ContinueAsync()).Should().ContainSingle().Subject;
        (next.Kind, next.Issue.Id).Should().Be((ComicUpNextKind.Next, issues[1].Id));
        (await SeriesAsync(issues[0].ComicSeriesId))?.Unread.Should().Be(2);

        await UseAsync((_, reading) => reading.HideFromContinueReadingAsync(_profileId, issues[1].Id, _everything, Token));
        (await ContinueAsync()).Should().BeEmpty();

        await ReadAsync(issues[1].Id, 1);
        (await ContinueAsync()).Should().ContainSingle().Which.Issue.Id.Should().Be(issues[1].Id);

        var history = await UseAsync((comics, _) => comics.GetHistoryAsync(_profileId, _everything, 0, 50, Token));
        history.Items.Select(h => (h.IssueId, h.FinishedAt != null)).Should().BeEquivalentTo([(issues[0].Id, true), (issues[1].Id, false)]);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task An_issue_that_comes_back_after_it_was_removed_keeps_its_place_and_history()
    {
        await SeedAsync();
        AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var gone = (await IssuesAsync())[0].Id;
        await ReadAsync(gone, 1);

        await using (var db = database.NewContext())
        {
            await new MediaRepository(NullLogger<MediaRepository>.Instance, db).DeleteMediaItemAsync(gone, NoSeriesCanvases.Instance);
        }
        (await IssuesAsync()).Should().ContainSingle();
        await ScanAsync();

        var back = (await IssuesAsync())[0];
        back.Id.Should().NotBe(gone);
        (await ContinueAsync()).Should().ContainSingle().Which.Issue.Should().BeEquivalentTo(new { back.Id, PageIndex = 1, Progress = 0.5 });
        (await UseAsync((comics, _) => comics.GetHistoryAsync(_profileId, _everything, 0, 50, Token))).Items.Should().ContainSingle().Which.IssueId.Should().Be(back.Id);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Looking_back_at_a_finished_issue_keeps_it_finished()
    {
        await SeedAsync();
        AddIssue(1);
        await ScanAsync();
        var id = (await IssuesAsync()).Single().Id;

        (await ReadAsync(id, 2))?.IsFinished.Should().BeTrue();
        (await ReadAsync(id, 1))?.IsFinished.Should().BeTrue();
        (await ReadAsync(id, 0))?.IsFinished.Should().BeTrue();
        (await ContinueAsync()).Should().BeEmpty();
        (await SeriesAsync((await IssuesAsync()).Single().ComicSeriesId))?.UpNext?.Kind.Should().Be(ComicUpNextKind.ReadAgain);

        var over = await UseAsync((_, reading) => reading.StartOverAsync(_profileId, id, _everything, Token));
        (over?.PageIndex, over?.IsFinished, over?.TimesFinished).Should().Be((0, false, 1));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Everything_up_to_an_issue_can_be_marked_as_read()
    {
        await SeedAsync();
        for (var number = 1; number <= 4; number++) AddIssue(number);
        await ScanAsync();
        var issues = await IssuesAsync();
        var series = issues[0].ComicSeriesId;

        (await UseAsync((_, reading) => reading.SetSeriesFinishedAsync(_profileId, series, true, issues[2].Id, _everything, Token))).Should().BeTrue();
        var after = await SeriesAsync(series);
        after?.Unread.Should().Be(1);
        after?.UpNext?.Issue.Id.Should().Be(issues[3].Id);

        await UseAsync((_, reading) => reading.SetSeriesFinishedAsync(_profileId, series, false, null, _everything, Token));
        (await SeriesAsync(series))?.Unread.Should().Be(4);
        (await UseAsync((_, reading) => reading.SetSeriesFinishedAsync(_profileId, Guid.NewGuid(), true, null, _everything, Token))).Should().BeFalse();
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Every_sort_and_filter_answers()
    {
        await SeedAsync();
        AddIssue(1);
        Add("Paper Lanterns/Paper Lanterns v01.cbz");
        await ScanAsync();
        var harbor = (await IssuesAsync()).Single(i => i.ComicSeries.Title == "Harbor Watch");
        await ReadAsync(harbor.Id, 1);

        foreach (var sort in Enum.GetValues<ComicSeriesSort>())
        {
            foreach (var descending in new[] { false, true })
            {
                var page = await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId, Sort = sort, Descending = descending }, _profileId, _everything, Token));
                page.Total.Should().Be(2);
                page.Items.Should().HaveCount(2);
            }
        }
        foreach (var status in Enum.GetValues<Application.Books.ReadingStatus>())
        {
            await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId, Status = status }, _profileId, _everything, Token));
        }
        (await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId, Status = Application.Books.ReadingStatus.InProgress }, _profileId, _everything, Token)))
            .Items.Should().ContainSingle().Which.Title.Should().Be("Harbor Watch");
        (await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId, Search = "lant" }, _profileId, _everything, Token))).Total.Should().Be(1);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_profile_without_the_library_or_the_rating_sees_nothing()
    {
        await SeedAsync(defaultRating: "Mature");
        AddIssue(1);
        await ScanAsync();
        var issue = (await IssuesAsync()).Single();

        foreach (var access in new[]
        {
            new MediaAccessFilter { AllowedComicRatings = ["Everyone"] },
            new MediaAccessFilter { HasAllLibraryAccess = false, AllowedLibraryIds = [Guid.NewGuid()] }
        })
        {
            (await UseAsync((comics, _) => comics.GetIssueAsync(issue.Id, _profileId, access, Token))).Should().BeNull();
            (await UseAsync((comics, _) => comics.GetSeriesAsync(issue.ComicSeriesId, _profileId, access, Token))).Should().BeNull();
            (await UseAsync((comics, _) => comics.ListSeriesAsync(new ComicSeriesQuery(), _profileId, access, Token))).Total.Should().Be(0);
            (await UseAsync((_, reading) => reading.SavePlaceAsync(_profileId, issue.Id, new ComicPlaceUpdate(1, null), access, Token))).Should().BeNull();
        }
    }

    private readonly ICatalogRetries _retries = new CatalogRetries();
    private readonly ISafeImageDownloader _images = Substitute.For<ISafeImageDownloader>();
    private readonly IBookCoverStore _pictures = Substitute.For<IBookCoverStore>();
    private DateTime _namesKeptSince = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private static IComicMetadataProvider Catalog(string id, int[] issues, string series = "500")
    {
        var catalog = Substitute.For<IComicMetadataProvider>();
        catalog.Id.Returns(id);
        catalog.Name.Returns(id);
        catalog.Credit.Returns(new CatalogCredit("Data from " + id, "https://example.org/" + id));
        catalog.IsConfiguredAsync(Arg.Any<CancellationToken>()).Returns(true);
        catalog.FindSeriesAsync(Arg.Any<CatalogSeriesQuery>(), Arg.Any<CancellationToken>()).Returns(call => CatalogAnswer<ComicSeriesMetadata>.Found(new ComicSeriesMetadata
        {
            ProviderId = call.Arg<CatalogSeriesQuery>().ProviderId ?? series, Name = "Harbor Watch", Description = "A harbor at night, says " + id, Publisher = "Example Press", PageUrl = "https://example.org/series"
        }));
        catalog.GetSeriesIssuesAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<IReadOnlyList<ComicIssueSummary>>.Found(
            issues.Select(n => new ComicIssueSummary { ProviderId = $"{id}-{n}", Number = $"{n}" }).ToList()));
        catalog.FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>()).Returns(call => CatalogAnswer<ComicIssueMetadata>.Found(new ComicIssueMetadata
        {
            ProviderId = call.Arg<CatalogIssueQuery>().ProviderId ?? "?", Number = "1", Title = "Low Tide", Description = "From " + id, AgeRating = "Teen", CoverDate = new DateOnly(2016, 5, 1),
            Credits = [new ComicCredit("Ada Example", "1", ["Writer"]), new ComicCredit("Bo Example", "2", ["Artist", "Cover"])],
            Characters = [new ComicReference("9", "The Lamplighter")],
            TextSources = [new CatalogCredit("Example Wiki", "https://example.org/wiki")]
        }));
        catalog.GetPicturesAsync(Arg.Any<ComicPictureKind>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<IReadOnlyList<ComicPicture>>.NotFound());
        return catalog;
    }

    private async Task<T> DetailsAsync<T>(IComicMetadataProvider[] catalogs, Func<ComicDetailsManager, Task<T>> act)
    {
        await using var db = database.NewContext();
        var media = new MediaRepository(NullLogger<MediaRepository>.Instance, db);
        var gate = new ReferenceWriteGate();
        var rules = Substitute.For<IReadingRulesHistory>();
        rules.InUseSinceAsync(ReadingRules.Pictures).Returns(_namesKeptSince);
        return await act(new ComicDetailsManager(new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), new ComicDetailsRepository(db, gate), new ComicScanRepository(db, media, gate), catalogs, _retries, _notifier, _images, _pictures, rules, NullLogger<ComicDetailsManager>.Instance));
    }

    private Task<bool> LookUpAsync(params IComicMetadataProvider[] catalogs) => DetailsAsync(catalogs, async details =>
    {
        await details.LookUpLibraryAsync(_libraryId, null, Substitute.For<ITaskProgressReporter>(), Token);
        return await details.HasWorkAsync(_libraryId, Token);
    });

    private async Task<ComicIssueDetailsVM> DetailsOfAsync(Guid issue, params IComicMetadataProvider[] catalogs)
    {
        await using var db = database.NewContext();
        return Assert.IsType<ComicIssueDetailsVM>(await new ComicRepository(db, new CatalogCredits([], catalogs)).GetIssueAsync(issue, _profileId, _everything, Token));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Details_fill_what_the_files_lack_from_one_source_and_are_asked_for_once()
    {
        await SeedAsync();
        await ForgetPicturesAsync();
        AddIssue(1, info: "<Summary>From the file.</Summary>");
        AddIssue(2);
        AddIssue(7);
        await ScanAsync();
        var first = Catalog("metron_comics", [1, 2, 3]);
        var second = Catalog("comicvine_comics", [1, 2, 3]);

        Assert.False(await LookUpAsync(second, first));
        await LookUpAsync(second, first);

        await first.Received(1).FindSeriesAsync(Arg.Any<CatalogSeriesQuery>(), Arg.Any<CancellationToken>());
        await first.Received(2).FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>());
        await second.DidNotReceive().FindSeriesAsync(Arg.Any<CatalogSeriesQuery>(), Arg.Any<CancellationToken>());
        var issues = await IssuesAsync();
        Assert.Equal(["From the file.", "From metron_comics", null], issues.Select(i => i.Overview));
        Assert.Equal(["Teen 13+", "Teen 13+", null], issues.Select(i => i.ContentRating));
        Assert.Equal(("A harbor at night, says metron_comics", "Example Press"), (issues[0].ComicSeries.Overview, issues[0].ComicSeries.Publisher));

        var shown = await DetailsOfAsync(issues[1].Id, first, second);
        Assert.Equal(["Ada Example", "Bo Example"], shown.People.Select(p => p.Name).Order());
        Assert.Equal("The Lamplighter", Assert.Single(shown.Topics).Name);
        Assert.Equal(new DateOnly(2016, 5, 1), shown.ReleaseDate);
        Assert.Equal(["Data from metron_comics", "Example Wiki"], shown.Credits.Select(c => c.Text));
        Assert.Empty((await DetailsOfAsync(issues[2].Id, first, second)).Credits);
    }

    private async Task ForgetPicturesAsync()
    {
        await using var db = database.NewContext();
        await db.CatalogLinks.ExecuteDeleteAsync(Token);
        await db.ComicTopics.ExecuteDeleteAsync(Token);
        await db.Actors.ExecuteUpdateAsync(set => set.SetProperty(a => a.ProfileImageUrl, (string?)null), Token);
    }

    private static void HasPictures(IComicMetadataProvider catalog)
    {
        catalog.PicturesPerRequest.Returns(1);
        catalog.GetPicturesAsync(Arg.Any<ComicPictureKind>(), Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>()).Returns(call =>
            CatalogAnswer<IReadOnlyList<ComicPicture>>.Found(call.Arg<IReadOnlyList<string>>()
                .Select(id => new ComicPicture(id, id == "2" ? null : "https://example.org/" + id + ".png", "https://example.org/about/" + id)).ToList()));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Characters_and_creators_get_the_sources_picture_once_and_its_credit()
    {
        await SeedAsync();
        await ForgetPicturesAsync();
        AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var catalog = Catalog("metron_comics", [1, 2]);
        HasPictures(catalog);
        _images.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Png());
        _pictures.Save(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>()).Returns(call => "/api/artwork/custom/" + call.ArgAt<string>(2).Replace(' ', '_') + ".png");

        Assert.False(await LookUpAsync(catalog));
        await LookUpAsync(catalog);

        await catalog.Received(1).GetPicturesAsync(ComicPictureKind.Character, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        await catalog.Received(2).GetPicturesAsync(ComicPictureKind.Creator, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        await using var db = database.NewContext();
        var comics = new ComicRepository(db, new CatalogCredits([], [catalog]));
        Assert.Equal("/api/artwork/custom/The_Lamplighter.png", Assert.Single(await comics.ListTopicsAsync(ComicTopicKind.Character, _libraryId, _profileId, _everything, Token)).ImageUrl);
        Assert.Equal(["/api/artwork/custom/Ada_Example.png"], await db.Actors.Where(a => a.ProfileImageUrl != null).Select(a => a.ProfileImageUrl).ToListAsync(Token));

        var credits = await comics.GetPictureCreditsAsync(_libraryId, _everything, Token);
        Assert.Equal("Data from metron_comics", Assert.Single(credits.Characters).Text);
        Assert.Equal("Data from metron_comics", Assert.Single(credits.Creators).Text);
        Assert.Empty(credits.StoryArcs);
        Assert.Empty((await comics.GetPictureCreditsAsync(_libraryId, new MediaAccessFilter { HasAllLibraryAccess = false }, Token)).Characters);
    }

    private async Task ComicsFilledInBeforeAsync(IComicMetadataProvider by, int issues)
    {
        await SeedAsync();
        await ForgetPicturesAsync();
        for (var number = 1; number <= issues; number++) AddIssue(number);
        await ScanAsync();
        await LookUpAsync(by);
        await using var db = database.NewContext();
        await db.CatalogLinks.Where(l => l.ComicTopicId != null || l.ActorId != null).ExecuteDeleteAsync(Token);
        _namesKeptSince = DateTime.UtcNow;
        _images.DownloadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(Png());
        _pictures.Save(Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<string>()).Returns("/api/artwork/custom/picture.png");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Comics_filled_in_earlier_get_their_pictures_by_themselves_with_one_question()
    {
        var catalog = Catalog("comicvine_comics", [1, 2, 3]);
        await ComicsFilledInBeforeAsync(catalog, 3);
        catalog.ClearReceivedCalls();
        HasPictures(catalog);

        Assert.Equal([_libraryId], (await DetailsAsync([catalog], details => details.GetLibrariesWithWorkAsync(Token))).Where(id => id == _libraryId));
        Assert.False(await LookUpAsync(catalog));
        await LookUpAsync(catalog);

        await catalog.Received(1).FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>());
        await using var db = database.NewContext();
        Assert.Equal("/api/artwork/custom/picture.png", (await db.ComicTopics.SingleAsync(t => t.Name == "The Lamplighter", Token)).ImageUrl);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Comics_another_source_filled_in_are_found_by_their_id_and_keep_its_details()
    {
        var metron = Catalog("metron_comics", [1, 2]);
        await ComicsFilledInBeforeAsync(metron, 2);
        var vine = Catalog("comicvine_comics", [1, 2]);
        HasPictures(vine);
        Assert.False(await LookUpAsync(metron, vine));
        await vine.DidNotReceive().FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>());
        await using var db = database.NewContext();
        await db.ComicIssues.Where(i => i.LibraryId == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(i => i.ComicVineId, "4000"), Token);

        Assert.True(await DetailsAsync([metron, vine], details => details.HasWorkAsync(_libraryId, Token)));
        Assert.False(await LookUpAsync(metron, vine));

        await vine.Received(1).FindIssueAsync(Arg.Is<CatalogIssueQuery>(q => q.ComicVineId == "4000"), Arg.Any<CancellationToken>());
        Assert.Equal("/api/artwork/custom/picture.png", (await db.ComicTopics.AsNoTracking().SingleAsync(t => t.Name == "The Lamplighter", Token)).ImageUrl);
        Assert.All(await IssuesAsync(), issue => Assert.Equal("From metron_comics", issue.Overview));
        Assert.DoesNotContain("Example Wiki", (await DetailsOfAsync((await IssuesAsync())[0].Id, vine)).Credits.Select(c => c.Text));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_name_the_source_does_not_list_is_not_asked_about_in_every_comic()
    {
        var catalog = Catalog("comicvine_comics", [1, 2, 3]);
        await ComicsFilledInBeforeAsync(catalog, 3);
        catalog.ClearReceivedCalls();
        HasPictures(catalog);
        catalog.FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<ComicIssueMetadata>.Found(new ComicIssueMetadata
        {
            ProviderId = "1", Number = "1", Credits = [new ComicCredit("Cy Example", "3", ["Writer"])], Characters = [new ComicReference("10", "Somebody Else")]
        }));

        Assert.False(await LookUpAsync(catalog));

        await catalog.Received(1).FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_spent_limit_leaves_the_other_names_for_later()
    {
        var catalog = Catalog("comicvine_comics", [1, 2]);
        await ComicsFilledInBeforeAsync(catalog, 2);
        HasPictures(catalog);
        var found = await catalog.FindIssueAsync(new CatalogIssueQuery { ProviderId = "1" }, Token);
        var later = DateTime.UtcNow.AddHours(1);
        catalog.FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>()).Returns(CatalogAnswer<ComicIssueMetadata>.Unavailable(CatalogProblem.RateLimited, later));

        Assert.True(await LookUpAsync(catalog));
        Assert.Equal([_libraryId], _retries.TakeDue(later));

        catalog.FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>()).Returns(found);
        Assert.False(await LookUpAsync(catalog));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_picture_that_is_there_stays()
    {
        await SeedAsync();
        await ForgetPicturesAsync();
        AddIssue(1);
        await ScanAsync();
        var catalog = Catalog("metron_comics", [1]);
        await using (var db = database.NewContext())
        {
            db.ComicTopics.Add(new ComicTopic { Kind = ComicTopicKind.Character, Name = "The Lamplighter", MatchKey = BookNames.Key("The Lamplighter"), ImageUrl = "/api/artwork/custom/mine.png" });
            await db.SaveChangesAsync(Token);
        }
        HasPictures(catalog);

        await LookUpAsync(catalog);

        await catalog.DidNotReceive().GetPicturesAsync(ComicPictureKind.Character, Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>());
        await using var after = database.NewContext();
        Assert.Equal("/api/artwork/custom/mine.png", (await after.ComicTopics.SingleAsync(t => t.Name == "The Lamplighter", Token)).ImageUrl);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_spent_limit_keeps_what_was_found_and_goes_on_later()
    {
        await SeedAsync();
        AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var catalog = Catalog("metron_comics", [1, 2]);
        var found = await catalog.FindIssueAsync(new CatalogIssueQuery { ProviderId = "metron_comics-1" }, Token);
        var later = DateTime.UtcNow.AddHours(3);
        catalog.FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>()).Returns(found, CatalogAnswer<ComicIssueMetadata>.Unavailable(CatalogProblem.RateLimited, later));

        Assert.True(await LookUpAsync(catalog));
        Assert.Equal(["From metron_comics", null], (await IssuesAsync()).Select(i => i.Overview));
        Assert.Empty(_retries.TakeDue(DateTime.UtcNow));
        Assert.Equal([_libraryId], _retries.TakeDue(later));

        catalog.FindIssueAsync(Arg.Any<CatalogIssueQuery>(), Arg.Any<CancellationToken>()).Returns(found);
        Assert.False(await LookUpAsync(catalog));
        Assert.DoesNotContain(null, (await IssuesAsync()).Select(i => i.Overview));
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_picked_by_hand_replaces_everything_the_wrong_one_gave()
    {
        await SeedAsync();
        AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var wrong = Catalog("metron_comics", [1, 2]);
        var right = Catalog("comicvine_comics", [1]);
        await LookUpAsync(wrong);
        var run = (await IssuesAsync())[0].ComicRunId;

        var chosen = await DetailsAsync([wrong, right], details => details.ChooseAsync(run, "comicvine_comics", "77", Token));

        Assert.Equal(new ComicLookup(CatalogLookupOutcome.Done, _libraryId), chosen);
        Assert.Equal([null, null], (await IssuesAsync()).Select(i => i.Overview));
        Assert.False(await LookUpAsync(wrong, right));
        var issues = await IssuesAsync();
        Assert.Equal(["From comicvine_comics", null], issues.Select(i => i.Overview));
        Assert.Equal((null, null), (issues[1].ContentRating, issues[1].StoryTitle));
        Assert.Empty((await DetailsOfAsync(issues[1].Id)).People);
        await right.Received().GetSeriesIssuesAsync("77", Arg.Any<CancellationToken>());
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_changed_file_gets_its_say_and_keeps_the_rest()
    {
        await SeedAsync();
        var path = AddIssue(1);
        AddIssue(2);
        await ScanAsync();
        var catalog = Catalog("metron_comics", [1, 2]);
        await LookUpAsync(catalog);

        File.Delete(path);
        AddIssue(1, info: "<Summary>Now in the file, at last.</Summary><Web>https://comicvine.gamespot.com/harbor-watch-1/4000-12345/</Web>");
        await ScanAsync();

        var issue = (await IssuesAsync())[0];
        Assert.Equal(("Now in the file, at last.", "Low Tide", "12345"), (issue.Overview, issue.StoryTitle, issue.ComicVineId));
        Assert.Equal(new DateOnly(2016, 5, 1), issue.ReleaseDate);
        Assert.Equal(2, (await DetailsOfAsync(issue.Id)).People.Count);
        Assert.False(await LookUpAsync(catalog));
        Assert.Equal("Now in the file, at last.", (await IssuesAsync())[0].Overview);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_librarys_own_pattern_names_its_comics()
    {
        await SeedAsync();
        Add("Harbor Watch/2016 no 007.cbz");
        await using (var db = database.NewContext())
        {
            await db.MediaLibraries.Where(l => l.Id == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(l => l.ScannerRegex, @"^(?<Series>[^/]+)/(?<Year>\d{4}) no (?<Issue>\d+)$"), Token);
        }

        await ScanAsync();

        (await IssuesAsync()).Single().Title.Should().Be("Harbor Watch #7");
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_librarys_own_pattern_goes_with_what_the_pages_say_and_left_out_folders_stay_out()
    {
        await SeedAsync();
        const string shelf = "Harbor Watch/volume ";
        var wrong = Draw($"{shelf}1 (2016) no 007.cbz", story: 1, name: "Harbor Watch v2 007/{0}.png");
        Draw($"{shelf}2 (2020) no 001.cbz", story: 2);
        Draw($"{shelf}2 (2020) no 007.cbz", story: 3);
        Draw("Kept away/Harbor Watch/volume 3 (2022) no 001.cbz", story: 4);
        await using var db = database.NewContext();
        await db.MediaLibraries.Where(l => l.Id == _libraryId).ExecuteUpdateAsync(set => set
            .SetProperty(l => l.ScannerRegex, @"^(?<Series>[^/]+)/volume (?<Volume>\d+) \((?<VolumeYear>\d{4})\) no (?<Issue>\d+)$")
            .SetProperty(l => l.ExcludeFilters, new List<string> { Path.Combine(Shelf, "Kept away") }), Token);

        await ScanAsync();

        var issues = await IssuesAsync();
        issues.Should().HaveCount(3).And.OnlyContain(i => i.ComicRun.VolumeNumber == 2 && i.ComicRun.StartYear == 2020);
        issues.Select(i => i.Number).Should().BeEquivalentTo("1", "7", "7");
        var comics = new ComicScanRepository(db, new MediaRepository(NullLogger<MediaRepository>.Instance, db), new ReferenceWriteGate());
        var listed = await new ComicMisnamedFiles(new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), comics).ListAsync(_libraryId, Token);
        listed.Select(file => file.FilePath).Should().Contain(wrong);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_series_is_unmatched_until_every_run_has_a_match()
    {
        await SeedAsync();
        AddIssue(1);
        AddIssue(1, volume: 2, year: 2020);
        await ScanAsync();
        var runs = (await IssuesAsync()).Select(i => i.ComicRunId).Distinct().ToList();
        runs.Should().HaveCount(2);
        Task<int> UnmatchedAsync() => UseAsync(async (comics, _) =>
            (await comics.ListSeriesAsync(new ComicSeriesQuery { LibraryId = _libraryId, UnmatchedOnly = true }, _profileId, MediaAccessFilter.Everything, Token)).Total);

        foreach (var run in runs)
        {
            (await UnmatchedAsync()).Should().Be(1);
            await using var db = database.NewContext();
            db.CatalogLinks.Add(new CatalogLink { ComicRunId = run, ProviderId = "one", ExternalId = run.ToString("N") });
            await db.SaveChangesAsync(Token);
        }

        (await UnmatchedAsync()).Should().Be(0);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Taking_a_folder_off_a_library_takes_its_comics_and_empty_series_with_it()
    {
        await SeedAsync();
        AddIssue(1);
        await ScanAsync();
        await using var db = database.NewContext();
        await db.MediaLibraries.Where(l => l.Id == _libraryId).ExecuteUpdateAsync(set => set.SetProperty(l => l.FolderPaths, new List<string> { Path.Combine(_root, "elsewhere") }), Token);

        await new LibraryRepository(db, Substitute.For<IOverlaySweepService>()).CleanUpOrphanedMediaAsync(_libraryId);

        (await IssuesAsync()).Should().BeEmpty();
        (await db.ComicSeries.AnyAsync(s => s.LibraryId == _libraryId, Token)).Should().BeFalse();
    }
}
