using System.IO.Compression;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using Vora.Application.Analysis;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Comics.Panels;
using Vora.Application.Comics.Pdf;
using Vora.Application.Comics.Scanning;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Posters;
using Vora.Application.Settings;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Backups;
using Vora.Infrastructure.Backups.Sections;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Infrastructure.Tests.Backups;
using Vora.Plugins.Interfaces;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresComicTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private static readonly byte[] Page = Png();

    private readonly string _root = Directory.CreateTempSubdirectory("vora-comics-").FullName;
    private readonly Guid _libraryId = Guid.NewGuid();
    private readonly Guid _profileId = Guid.NewGuid();
    private readonly string _tag = Guid.NewGuid().ToString("N")[..8];
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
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
        var manager = new ComicScanManager(
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()), new SystemSettingsRepository(db), new ComicScanRepository(db, media, gate), new BookScanRepository(db, media, gate),
            media, NoSeriesCanvases.Instance, new ComicFileReader(new ComicReader(cache, Substitute.For<IPdfPages>(), Substitute.For<IAvifDecoder>()), covers), cache, _notifier, NullLogger<ComicScanManager>.Instance);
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
        var comics = new ComicRepository(db);
        return await act(comics, new ComicReadingManager(comics, new ReadingStateRepository(db), _notifier));
    }

    private Task<ComicReadingStateVM?> ReadAsync(Guid issue, int page) =>
        UseAsync((_, reading) => reading.SavePlaceAsync(_profileId, issue, new ComicPlaceUpdate(page, "Tablet"), _everything, Token));

    private Task<ComicSeriesDetailsVM?> SeriesAsync(Guid id) => UseAsync((comics, _) => comics.GetSeriesAsync(id, _profileId, _everything, Token));

    private Task<List<ContinueReadingComicVM>> ContinueAsync() => UseAsync((comics, _) => comics.GetContinueReadingAsync(_profileId, _everything, 10, Token));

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

        var arcs = await UseAsync((comics, _) => comics.ListTopicsAsync(ComicTopicKind.StoryArc, _libraryId, _everything, Token));
        var arc = arcs.Should().ContainSingle().Subject;
        (await UseAsync((comics, _) => comics.ListIssuesAsync(new ComicIssueQuery { TopicId = arc.Id }, _profileId, _everything, Token))).Total.Should().Be(1);
        (await UseAsync((comics, _) => comics.ListPeopleAsync(_libraryId, _everything, Token))).Should().HaveCount(2);
        (await UseAsync((comics, _) => comics.ListPublishersAsync(_libraryId, _everything, Token))).Should().ContainSingle().Which.Series.Should().Be(1);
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
}
