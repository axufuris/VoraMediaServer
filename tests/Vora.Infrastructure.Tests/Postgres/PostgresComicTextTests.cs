using Microsoft.EntityFrameworkCore;
using Vora.Application.Comics.Text;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresComicTextTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ComicTextRead Read(Guid file, int read, int pages, int attempts = 0, string? error = null) => new()
    {
        MediaPartId = file, Fingerprint = "print-" + file.ToString("N")[..8], Version = ComicTextStore.Version, PagesRead = read, Pages = pages, Attempts = attempts, LastError = error
    };

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task Comics_are_listed_newest_first_with_what_was_read_and_the_rest_goes_with_the_file()
    {
        await using var db = database.NewContext();
        var library = new MediaLibrary { Name = "Comics " + Guid.NewGuid(), Type = LibraryType.Comic, FolderPaths = ["/comics"], ReadComicTextAhead = true };
        var other = new MediaLibrary { Name = "Films " + Guid.NewGuid(), Type = LibraryType.Movie, FolderPaths = ["/films"] };
        var series = new ComicSeries { Title = "Example", SortTitle = "Example", SeriesKey = Guid.NewGuid().ToString("N"), LibraryId = library.Id };
        var run = new ComicRun { ComicSeriesId = series.Id };
        ComicIssue Issue(string key, int daysAgo, DateTime? missing, params long?[] sizes) => new()
        {
            Title = key, SortTitle = key, IssueKey = key, ComicSeriesId = series.Id, ComicRunId = run.Id, LibraryId = library.Id, AddedAt = DateTime.UtcNow.AddDays(-daysAgo), MissingSince = missing,
            MediaParts = sizes.Select((size, i) => new MediaPart { FilePath = $"/comics/{library.Id:N}/{key}-{i}.cbz", FileSizeBytes = size, PartNumber = i }).ToList()
        };
        var (old, fresh, gone) = (Issue("1", 5, null, 100), Issue("2", 1, null, 200, null), Issue("3", 0, DateTime.UtcNow, 300));
        db.AddRange(library, other, series, run, old, fresh, gone);
        await db.SaveChangesAsync(Token);
        var texts = new ComicTextRepository(db);
        Guid first = old.MediaParts.Single().Id, second = fresh.MediaParts.Single(p => p.PartNumber == 0).Id;

        await texts.SaveAsync(Read(first, 1, 20), cancellationToken: Token);
        await texts.SaveAsync(Read(first, 20, 20), cancellationToken: Token);
        await texts.SaveAsync(Read(second, 0, 0, 3, "Damaged."), 200, Token);
        await texts.SaveAsync(Read(Guid.NewGuid(), 1, 1), cancellationToken: Token);

        var listed = await texts.ListAsync(library.Id, Token);
        listed.Select(issue => issue.Id).Should().Equal(fresh.Id, old.Id);
        listed[0].Files.Should().HaveCount(2);
        listed[0].Files[0].CanBeTried.Should().BeFalse();
        listed[0].NeedsReading.Should().BeTrue();
        listed[1].IsReady.Should().BeTrue();
        (await new StorageReferenceRepository(db).GetComicTextFingerprintsAsync(Token)).Should().Contain(Read(first, 0, 0).Fingerprint ?? "");

        await db.MediaParts.Where(p => p.Id == first).ExecuteUpdateAsync(set => set.SetProperty(p => p.FileSizeBytes, 101), Token);
        await texts.ForgetAttemptsAsync(library.Id, Token);
        listed = await texts.ListAsync(library.Id, Token);
        listed[1].IsReady.Should().BeFalse();
        listed[0].Files[0].Attempts.Should().Be(0);

        await db.MediaParts.Where(p => p.Id == first).ExecuteDeleteAsync(Token);
        (await db.ComicTextReads.CountAsync(r => r.MediaPartId == first, Token)).Should().Be(0);

        (await texts.FindLibraryAsync(library.Id, Token)).Should().Be(new ComicTextLibrary(library.Id, library.Name, true));
        (await texts.FindLibraryAsync(other.Id, Token)).Should().BeNull();
        (await texts.ListLibrariesAsync(Token)).Should().ContainSingle(l => l.Id == library.Id);
    }
}
