using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Editing;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Comics.Details;
using Vora.Application.Comics.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public partial class ComicScanRepository(VoraDbContext context, IMediaRepository media, ReferenceWriteGate gate) : IComicScanRepository
{
    private const int LongestTitle = 500;
    private const int LongestKey = 300;

    private readonly ComicReferences _references = new(context);

    public Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId) =>
        context.ComicIssues
            .AsNoTracking()
            .Where(i => i.LibraryId == libraryId)
            .SelectMany(i => i.MediaParts.Select(p => new KnownBookFile(i.Id, p.FilePath, p.FileSizeBytes, p.LastAnalyzedAt)))
            .ToListAsync();

    public async Task<List<ComicTwin>> GetTwinsAsync(ComicScanRecord record, CancellationToken cancellationToken = default)
    {
        if (await KnownSeriesAsync(record, cancellationToken) is not { } series) return [];
        var runs = await context.ComicRuns.AsNoTracking().Where(r => r.ComicSeriesId == series.Id).OrderBy(r => r.StartYear).ThenBy(r => r.VolumeNumber).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        if (ComicRunChoice.From(runs, record.Identity.RunYear, record.Identity.RunNumber) is not { } run) return [];

        var key = Limit(record.Identity.IssueKey, LongestKey);
        var others = key + ComicTwins.Mark;
        return await context.ComicIssues
            .AsNoTracking()
            .Where(i => i.ComicRunId == run.Id && (i.IssueKey == key || i.IssueKey.StartsWith(others)))
            .Select(i => new ComicTwin(i.IssueKey, i.MediaParts.OrderBy(p => p.PartNumber).Select(p => p.FilePath).ToList()))
            .ToListAsync(cancellationToken);
    }

    public async Task<List<FiledComic>> GetFiledComicsAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        await (from part in context.MediaParts.AsNoTracking()
               join issue in context.ComicIssues on part.MediaItemId equals issue.Id
               join run in context.ComicRuns on issue.ComicRunId equals run.Id
               where issue.LibraryId == libraryId && issue.MissingSince == null
               select new FiledComic(issue.Id, issue.ComicSeriesId, part.FilePath, issue.Title, issue.IssueKey, issue.Kind, issue.Number, run.VolumeNumber, run.StartYear))
            .ToListAsync(cancellationToken);

    public Task<List<Guid>> GetLibrariesReadBeforeAsync(DateTime moment, CancellationToken cancellationToken = default) =>
        context.ComicIssues
            .AsNoTracking()
            .Where(i => i.MissingSince == null && i.MediaParts.Any(p => p.LastAnalyzedAt < moment))
            .Select(i => i.LibraryId)
            .Distinct()
            .ToListAsync(cancellationToken);

    public async Task<SavedComic> SaveAsync(ComicScanRecord record, CancellationToken cancellationToken = default)
    {
        SavedComic? saved = null;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
                saved = await SaveWithinGateAsync(record, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return saved ?? throw new InvalidOperationException($"The comic {record.FilePath} was not saved.");
    }

    public Task SetCoverAsync(Guid issueId, string coverUrl, CancellationToken cancellationToken = default) =>
        context.ComicIssues.Where(i => i.Id == issueId).ExecuteUpdateAsync(set => set.SetProperty(i => i.PosterUrl, coverUrl).SetProperty(i => i.OriginalPosterUrl, coverUrl), cancellationToken);

    public async Task RefreshSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        var series = await context.ComicSeries.FirstOrDefaultAsync(s => s.Id == seriesId, cancellationToken);
        if (series == null) return;

        var everything = await context.ComicIssues.Include(i => i.ComicRun).Where(i => i.ComicSeriesId == seriesId).ToListAsync(cancellationToken);
        ComicOrder.Arrange(everything);
        var issues = everything.Where(i => i.MissingSince == null).OrderBy(i => i.ReadingOrder).ToList();
        if (issues.Count == 0)
        {
            series.MissingSince ??= DateTime.UtcNow;
        }
        else
        {
            series.MissingSince = null;
            series.LastContentAddedAt = issues.Max(i => i.AddedAt);
            series.StartYear = issues.Min(i => i.ComicRun.StartYear) ?? issues.Min(i => i.ReleaseDate?.Year);
            if (!series.IsLocked(nameof(ComicSeries.ReleaseDate))) series.ReleaseDate = series.StartYear is > 0 and < 10000 and { } year ? new DateOnly(year, 1, 1) : series.ReleaseDate;
            if (!series.IsLocked(nameof(ComicSeries.Publisher))) series.Publisher = MostCommon(issues.Select(i => i.Publisher)) ?? series.Publisher;
            if (!series.IsLocked(nameof(ComicSeries.Direction))) series.Direction = issues.Select(i => i.Direction).FirstOrDefault(d => d != null) ?? series.Direction;
            if (!series.IsLocked(nameof(ComicSeries.ContentRating))) series.ContentRating = Strictest(issues.Select(i => i.ContentRating)) ?? series.ContentRating;
            if (!series.IsLocked(nameof(ComicSeries.PosterUrl)) && issues.Select(i => i.PosterUrl).FirstOrDefault(url => url != null) is { } cover)
            {
                series.PosterUrl = cover;
                series.OriginalPosterUrl = cover;
            }
        }
        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
    }

    private async Task<SavedComic> SaveWithinGateAsync(ComicScanRecord record, CancellationToken cancellationToken)
    {
        var identity = record.Identity;
        var key = Limit(identity.IssueKey, LongestKey);
        var series = await EnsureSeriesAsync(record, cancellationToken);
        var run = await EnsureRunAsync(series.Id, identity, cancellationToken);

        var owner = await FindAsync(i => i.LibraryId == record.LibraryId && i.MediaParts.Any(p => p.FilePath == record.FilePath), cancellationToken);
        var match = owner != null && owner.ComicRunId == run.Id && owner.IssueKey == key
            ? owner
            : await FindAsync(i => i.ComicRunId == run.Id && i.IssueKey == key, cancellationToken);
        var changedSeries = new HashSet<Guid> { series.Id };
        if (owner != null) changedSeries.Add(owner.ComicSeriesId);
        if (match == null && owner is { MediaParts.Count: 1 }) match = owner;

        var issue = match ?? new ComicIssue { Title = identity.Title, IssueKey = key, LibraryId = record.LibraryId, ComicSeriesId = series.Id, ComicRunId = run.Id };
        var wasOpenedFirst = match?.MediaParts.MinBy(p => p.PartNumber)?.FilePath == record.FilePath;
        var wasFirst = owner != null && owner.MediaParts.MinBy(p => p.PartNumber)?.FilePath == record.FilePath;
        var part = TakePart(record, issue, owner, isNew: match == null);
        PutFirstWhenTheOthersAreOnlyCovers(issue, part, record);

        var isAnotherIssue = issue.ComicRunId != run.Id || issue.IssueKey != key;
        issue.ComicSeriesId = series.Id;
        issue.ComicRunId = run.Id;
        issue.IssueKey = key;
        issue.MissingSince = null;
        var isPreferred = issue.MediaParts.All(p => p == part || p.PartNumber >= part.PartNumber || !File.Exists(p.FilePath));
        if (isPreferred) ApplyFile(issue, record);
        if (isPreferred || (record.Info != null && !HasDetails(issue)))
        {
            var catalogDetails = match == null ? [] : await TakeBackFromCatalogsAsync(issue, record, isAnotherIssue, cancellationToken);
            ApplyDetails(issue, record, series, catalogDetails);
            await ApplyPeopleAsync(issue, record.Info, catalogDetails, cancellationToken);
            await ApplyTopicsAsync(issue, record.Info, catalogDetails, cancellationToken);
            if (!issue.IsLocked(nameof(ComicIssue.Keywords)) && FileGenres.Clean(record.Info?.Genres ?? []) is { Count: > 0 } genres) issue.Keywords = genres;
        }
        issue.Keywords ??= [];

        if (match == null) await media.AddMediaItemAsync(issue);
        else await context.SaveChangesAsync(cancellationToken);
        if (owner != null && owner != issue && wasFirst) await FollowAsync(owner, issue, cancellationToken);
        var nowFirst = owner != null && owner != issue && wasFirst ? owner.MediaParts.OrderBy(p => p.PartNumber).FirstOrDefault(p => File.Exists(p.FilePath))?.FilePath : null;
        var needsCover = isPreferred && record.CoverUrl == null && !issue.IsLocked(nameof(ComicIssue.PosterUrl)) && (issue.PosterUrl == null || !wasOpenedFirst);
        return new SavedComic(issue.Id, match == null, changedSeries.ToList(), needsCover, nowFirst);
    }

    private Task<ComicIssue?> FindAsync(System.Linq.Expressions.Expression<Func<ComicIssue, bool>> which, CancellationToken cancellationToken) =>
        context.ComicIssues
            .AsSplitQuery()
            .Include(i => i.MediaParts)
            .Include(i => i.Cast).ThenInclude(c => c.Actor)
            .Include(i => i.Topics)
            .Where(which)
            .OrderBy(i => i.AddedAt)
            .ThenBy(i => i.Id)
            .FirstOrDefaultAsync(cancellationToken);

    private MediaPart TakePart(ComicScanRecord record, ComicIssue issue, ComicIssue? owner, bool isNew)
    {
        var part = owner?.MediaParts.FirstOrDefault(p => p.FilePath == record.FilePath);
        if (part == null)
        {
            part = new MediaPart { FilePath = record.FilePath, MediaItemId = issue.Id, PartNumber = NextPartNumber(issue) };
            if (isNew) issue.MediaParts.Add(part);
            else context.MediaParts.Add(part);
        }
        else if (owner != null && owner != issue)
        {
            owner.MediaParts.Remove(part);
            part.PartNumber = NextPartNumber(issue);
            part.MediaItemId = issue.Id;
            issue.MediaParts.Add(part);
            if (owner.MediaParts.Count == 0) owner.MissingSince ??= DateTime.UtcNow;
        }
        part.Container = record.Container;
        part.FileSizeBytes = record.SizeBytes;
        part.LastAnalyzedAt = DateTime.UtcNow;
        return part;
    }

    private static void PutFirstWhenTheOthersAreOnlyCovers(ComicIssue issue, MediaPart part, ComicScanRecord record)
    {
        if (issue.PageCount is not < ComicComparer.FewestPagesOfAComic || record.PageCount < ComicComparer.FewestPagesOfAComic) return;
        if (issue.MediaParts.All(p => p == part || p.PartNumber > part.PartNumber)) return;
        foreach (var other in issue.MediaParts.Where(p => p != part)) other.PartNumber++;
        part.PartNumber = issue.MediaParts.Where(p => p != part).Min(p => p.PartNumber) - 1;
    }

    private async Task FollowAsync(ComicIssue owner, ComicIssue issue, CancellationToken cancellationToken)
    {
        foreach (var field in owner.LockedFields.Where(field => EditableFields.ComicIssue.Contains(field) && field != nameof(ComicIssue.Cast) && !issue.IsLocked(field)).ToList())
        {
            if (typeof(ComicIssue).GetProperty(field) is not { CanWrite: true } edited) continue;
            edited.SetValue(issue, edited.GetValue(owner));
            issue.LockedFields.Add(field);
            owner.LockedFields.Remove(field);
        }
        var takesPeople = owner.IsLocked(nameof(ComicIssue.Cast)) && !issue.IsLocked(nameof(ComicIssue.Cast));
        if (takesPeople) issue.LockedFields.Add(nameof(ComicIssue.Cast));
        await ItemMerge.MoveUserDataAsync(context, owner.Id, issue.Id);
        await ItemMerge.MoveCollectionMembershipsAsync(context, owner.Id, issue.Id);
        await ItemMerge.MoveReadingDataAsync(context, owner.Id, issue.Id, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        if (takesPeople)
        {
            await context.MediaCastMembers.Where(c => c.MediaItemId == issue.Id).ExecuteDeleteAsync(cancellationToken);
            await context.MediaCastMembers.Where(c => c.MediaItemId == owner.Id).ExecuteUpdateAsync(set => set.SetProperty(c => c.MediaItemId, issue.Id), cancellationToken);
        }
        if (owner.MediaParts.Count == 0) await context.MediaItems.Where(m => m.Id == owner.Id).ExecuteDeleteAsync(cancellationToken);
    }

    private static int NextPartNumber(ComicIssue issue) => issue.MediaParts.Select(p => p.PartNumber).DefaultIfEmpty(0).Max() + 1;

    private static bool HasDetails(ComicIssue issue) =>
        issue.Overview != null || issue.Publisher != null || issue.ContentRating != null || issue.Direction != null || issue.Cast.Count > 0 || issue.Topics.Count > 0;

    private static void ApplyFile(ComicIssue issue, ComicScanRecord record)
    {
        issue.PageCount = record.PageCount;
        if (issue.IsLocked(nameof(ComicIssue.PosterUrl)) || record.CoverUrl == null) return;
        issue.PosterUrl = record.CoverUrl;
        issue.OriginalPosterUrl = record.CoverUrl;
    }

    private static void ApplyDetails(ComicIssue issue, ComicScanRecord record, ComicSeries series, List<string> catalogDetails)
    {
        var identity = record.Identity;
        var info = record.Info;
        if (!issue.IsLocked(nameof(ComicIssue.Title)))
        {
            issue.Title = Limit(ComicTitles.Under(series.Title, identity.Series, identity.Title), LongestTitle);
            if (!issue.IsLocked(nameof(ComicIssue.SortTitle))) issue.SortTitle = BookNames.SortTitle(issue.Title);
        }
        issue.ComicVineId = ComicVineIssue(info) ?? issue.ComicVineId;
        issue.Kind = identity.Kind;
        issue.Number = identity.Number;
        issue.NumberEnd = identity.NumberEnd;
        issue.VolumeNumber = identity.VolumeNumber;
        issue.VolumeNumberEnd = identity.VolumeNumberEnd;
        issue.SortNumber = Math.Round(identity.SortNumber, 3);
        if (!issue.IsLocked(nameof(ComicIssue.StoryTitle))) issue.StoryTitle = Limited(identity.StoryTitle, LongestTitle) ?? issue.StoryTitle;
        if (!issue.IsLocked(nameof(ComicIssue.Overview))) issue.Overview = BookText.Plain(info?.Summary) ?? issue.Overview;
        if (!issue.IsLocked(nameof(ComicIssue.Publisher))) issue.Publisher = Limited(info?.Publisher, 256) ?? issue.Publisher;
        if (!issue.IsLocked(nameof(ComicIssue.ContentRating))) issue.ContentRating = ComicAgeRatings.FromComicInfo(info?.AgeRating) ?? issue.ContentRating;
        if (!issue.IsLocked(nameof(ComicIssue.Direction))) issue.Direction = info?.Direction switch
        {
            ComicReadingDirection.RightToLeft => ComicDirection.RightToLeft,
            ComicReadingDirection.LeftToRight => ComicDirection.LeftToRight,
            _ => issue.Direction
        };
        if (!issue.IsLocked(nameof(ComicIssue.ReleaseDate)))
        {
            if (info?.Date is { } date) issue.ReleaseDate = date;
            else if (!catalogDetails.Contains(ComicDetail.ReleaseDate) && identity.Year is > 0 and < 10000 and { } year && issue.ReleaseDate?.Year != year) issue.ReleaseDate = new DateOnly(year, 1, 1);
        }
    }

    private async Task<ComicSeries> EnsureSeriesAsync(ComicScanRecord record, CancellationToken cancellationToken)
    {
        var key = Limit(record.Identity.SeriesKey, LongestTitle);
        if (await KnownSeriesAsync(record, cancellationToken) is { } known) return known;

        var title = Limit(record.Identity.Series, LongestTitle);
        var series = new ComicSeries { Title = title, SortTitle = BookNames.SortTitle(title), SeriesKey = key, LibraryId = record.LibraryId };
        await media.AddMediaItemAsync(series);
        return series;
    }

    private async Task<ComicSeries?> KnownSeriesAsync(ComicScanRecord record, CancellationToken cancellationToken)
    {
        var key = Limit(record.Identity.SeriesKey, LongestTitle);
        var renamed = await context.ComicSeriesNames.Where(n => n.LibraryId == record.LibraryId && n.SeriesKey == key).Select(n => n.ComicSeries).FirstOrDefaultAsync(cancellationToken);
        return renamed ?? await context.ComicSeries.FirstOrDefaultAsync(s => s.LibraryId == record.LibraryId && s.SeriesKey == key, cancellationToken);
    }

    private async Task<ComicRun> EnsureRunAsync(Guid seriesId, ComicIdentity identity, CancellationToken cancellationToken)
    {
        var runs = await context.ComicRuns.Where(r => r.ComicSeriesId == seriesId).OrderBy(r => r.StartYear).ThenBy(r => r.VolumeNumber).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        var (year, number) = (identity.RunYear, identity.RunNumber);
        var run = ComicRunChoice.From(runs, year, number);
        if (run == null)
        {
            run = new ComicRun { ComicSeriesId = seriesId };
            context.ComicRuns.Add(run);
        }
        run.StartYear ??= year;
        run.VolumeNumber ??= number;
        await context.SaveChangesAsync(cancellationToken);
        return run;
    }

    private async Task ApplyPeopleAsync(ComicIssue issue, ComicInfo? info, List<string> catalogDetails, CancellationToken cancellationToken)
    {
        if (info == null || issue.IsLocked(nameof(ComicIssue.Cast))) return;

        var credits = new (IReadOnlyList<string> Names, MediaCastRole Role)[]
        {
            (info.Writers, MediaCastRole.Writer), (info.Pencillers, MediaCastRole.Penciller), (info.Inkers, MediaCastRole.Inker), (info.Colorists, MediaCastRole.Colorist),
            (info.Letterers, MediaCastRole.Letterer), (info.CoverArtists, MediaCastRole.CoverArtist), (info.Editors, MediaCastRole.Editor), (info.Translators, MediaCastRole.Translator)
        }.SelectMany(c => c.Names.Select(name => (name, c.Role))).ToList();
        if (credits.Count > 0 || !catalogDetails.Contains(ComicDetail.People)) await _references.SetPeopleAsync(issue, credits, cancellationToken);
    }

    private async Task ApplyTopicsAsync(ComicIssue issue, ComicInfo? info, List<string> catalogDetails, CancellationToken cancellationToken)
    {
        if (info == null) return;

        var topics = info.Characters.Select(name => (ComicTopicKind.Character, name, (decimal?)null))
            .Concat(info.Teams.Select(name => (ComicTopicKind.Team, name, (decimal?)null)))
            .Concat(info.StoryArcs.Select((name, i) => (ComicTopicKind.StoryArc, name, PlaceInArc(info, i))))
            .ToList();
        if (topics.Count > 0 || !catalogDetails.Contains(ComicDetail.Topics)) await _references.SetTopicsAsync(issue, topics, cancellationToken);
    }

    private static decimal? PlaceInArc(ComicInfo info, int arc) =>
        info.StoryArcNumbers.Count == info.StoryArcs.Count
        && decimal.TryParse(info.StoryArcNumbers[arc], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var number)
        && number < 100_000
            ? Math.Round(number, 2)
            : null;

    private async Task<List<string>> TakeBackFromCatalogsAsync(ComicIssue issue, ComicScanRecord record, bool isAnotherIssue, CancellationToken cancellationToken)
    {
        var info = record.Info;
        string?[] own =
        [
            record.Identity.StoryTitle == null ? null : ComicDetail.StoryTitle,
            BookText.Plain(info?.Summary) == null ? null : ComicDetail.Overview,
            info?.Date == null ? null : ComicDetail.ReleaseDate,
            ComicAgeRatings.FromComicInfo(info?.AgeRating) == null ? null : ComicDetail.AgeRating,
            info == null || info.Writers.Count + info.Pencillers.Count + info.Inkers.Count + info.Colorists.Count + info.Letterers.Count + info.CoverArtists.Count + info.Editors.Count + info.Translators.Count == 0 ? null : ComicDetail.People,
            info == null || info.Characters.Count + info.Teams.Count + info.StoryArcs.Count == 0 ? null : ComicDetail.Topics
        ];
        var links = await context.CatalogLinks.Where(l => l.MediaItemId == issue.Id).ToListAsync(cancellationToken);
        if (isAnotherIssue) await _references.ClearAsync(issue, links.SelectMany(l => l.Supplied).Distinct().ToList(), cancellationToken);
        foreach (var link in links)
        {
            if (isAnotherIssue || link.ExternalId == null) context.CatalogLinks.Remove(link);
            else (link.Supplied, link.CheckedAt) = (link.Supplied.Where(detail => !own.Contains(detail)).ToList(), DateTime.UnixEpoch);
        }
        return isAnotherIssue ? [] : links.SelectMany(l => l.Supplied).Distinct().ToList();
    }

    private static string? ComicVineIssue(ComicInfo? info) =>
        info?.WebLinks.Select(link => ComicVineIssueLink().Match(link)).FirstOrDefault(match => match.Success)?.Groups["Id"].Value;

    [GeneratedRegex(@"comicvine\.(?:gamespot\.)?com/.*?\b4000-(?<Id>\d{1,12})\b", RegexOptions.IgnoreCase)]
    private static partial Regex ComicVineIssueLink();

    private static string? MostCommon(IEnumerable<string?> names) =>
        names.OfType<string>().GroupBy(name => name).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    private static string? Strictest(IEnumerable<string?> ratings) =>
        BookAgeRatings.All.LastOrDefault(ratings.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase).Contains);

    private static string? Limited(string? text, int length) => text == null ? null : Limit(text, length);

    private static string Limit(string text, int length) => text.Length > length ? text[..length] : text;
}
