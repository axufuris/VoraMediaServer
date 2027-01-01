using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics;
using Vora.Application.Comics.Scanning;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ComicScanRepository(VoraDbContext context, IMediaRepository media, ReferenceWriteGate gate) : IComicScanRepository
{
    private const int LongestTitle = 500;
    private const int LongestKey = 300;
    private const int LongestPeople = 1000;
    private const MediaCastRole ScannedRoles = MediaCastRole.Writer | MediaCastRole.Penciller | MediaCastRole.Inker | MediaCastRole.Colorist
        | MediaCastRole.Letterer | MediaCastRole.CoverArtist | MediaCastRole.Editor | MediaCastRole.Translator;

    public Task<List<KnownBookFile>> GetKnownFilesAsync(Guid libraryId) =>
        context.ComicIssues
            .AsNoTracking()
            .Where(i => i.LibraryId == libraryId)
            .SelectMany(i => i.MediaParts.Select(p => new KnownBookFile(i.Id, p.FilePath, p.FileSizeBytes, p.LastAnalyzedAt)))
            .ToListAsync();

    public async Task<SavedComic> SaveAsync(ComicScanRecord record, CancellationToken cancellationToken = default)
    {
        SavedComic? saved = null;
        await gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                saved = await SaveWithinGateAsync(record, cancellationToken);
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
        return saved ?? throw new InvalidOperationException($"The comic {record.FilePath} was not saved.");
    }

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
        var part = TakePart(record, issue, owner, isNew: match == null);

        issue.ComicSeriesId = series.Id;
        issue.ComicRunId = run.Id;
        issue.IssueKey = key;
        issue.MissingSince = null;
        var isPreferred = issue.MediaParts.All(p => p == part || p.PartNumber >= part.PartNumber || !File.Exists(p.FilePath));
        if (isPreferred) ApplyFile(issue, record);
        if (isPreferred || (record.Info != null && !HasDetails(issue)))
        {
            ApplyDetails(issue, record);
            await ApplyPeopleAsync(issue, record.Info, cancellationToken);
            await ApplyTopicsAsync(issue, record.Info, cancellationToken);
        }

        if (match == null) await media.AddMediaItemAsync(issue);
        else await context.SaveChangesAsync(cancellationToken);
        return new SavedComic(issue.Id, match == null, changedSeries.ToList());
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

    private static void ApplyDetails(ComicIssue issue, ComicScanRecord record)
    {
        var identity = record.Identity;
        var info = record.Info;
        if (!issue.IsLocked(nameof(ComicIssue.Title)))
        {
            issue.Title = Limit(identity.Title, LongestTitle);
            if (!issue.IsLocked(nameof(ComicIssue.SortTitle))) issue.SortTitle = BookNames.SortTitle(issue.Title);
        }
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
            else if (identity.Year is > 0 and < 10000 and { } year && issue.ReleaseDate?.Year != year) issue.ReleaseDate = new DateOnly(year, 1, 1);
        }
    }

    private async Task<ComicSeries> EnsureSeriesAsync(ComicScanRecord record, CancellationToken cancellationToken)
    {
        var key = Limit(record.Identity.SeriesKey, LongestTitle);
        if (await context.ComicSeries.FirstOrDefaultAsync(s => s.LibraryId == record.LibraryId && s.SeriesKey == key, cancellationToken) is { } known) return known;

        var title = Limit(record.Identity.Series, LongestTitle);
        var series = new ComicSeries { Title = title, SortTitle = BookNames.SortTitle(title), SeriesKey = key, LibraryId = record.LibraryId };
        await media.AddMediaItemAsync(series);
        return series;
    }

    private async Task<ComicRun> EnsureRunAsync(Guid seriesId, ComicIdentity identity, CancellationToken cancellationToken)
    {
        var runs = await context.ComicRuns.Where(r => r.ComicSeriesId == seriesId).OrderBy(r => r.StartYear).ThenBy(r => r.VolumeNumber).ThenBy(r => r.Id).ToListAsync(cancellationToken);
        var (year, number) = (identity.RunYear, identity.RunNumber);
        var run = runs.FirstOrDefault(r => year != null && r.StartYear == year && Agrees(r.VolumeNumber, number))
            ?? runs.FirstOrDefault(r => number != null && r.VolumeNumber == number && Agrees(r.StartYear, year))
            ?? runs.FirstOrDefault(r => r.StartYear == null && r.VolumeNumber == null)
            ?? (year == null && number == null && runs.Count == 1 ? runs[0] : null);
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

    private static bool Agrees(int? one, int? other) => one == null || other == null || one == other;

    private async Task ApplyPeopleAsync(ComicIssue issue, ComicInfo? info, CancellationToken cancellationToken)
    {
        if (info == null || issue.IsLocked(nameof(ComicIssue.Cast))) return;

        var credits = new (IReadOnlyList<string> Names, MediaCastRole Role)[]
        {
            (info.Writers, MediaCastRole.Writer), (info.Pencillers, MediaCastRole.Penciller), (info.Inkers, MediaCastRole.Inker), (info.Colorists, MediaCastRole.Colorist),
            (info.Letterers, MediaCastRole.Letterer), (info.CoverArtists, MediaCastRole.CoverArtist), (info.Editors, MediaCastRole.Editor), (info.Translators, MediaCastRole.Translator)
        };
        var wanted = new Dictionary<Guid, MediaCastMember>();
        foreach (var (name, role) in credits.SelectMany(c => c.Names.Select(name => (name, c.Role))))
        {
            var person = await EnsurePersonAsync(name, cancellationToken);
            if (wanted.TryGetValue(person.Id, out var known)) known.Roles |= role;
            else wanted[person.Id] = new MediaCastMember { ActorId = person.Id, MediaItemId = issue.Id, Roles = role, Order = wanted.Count };
        }

        foreach (var member in issue.Cast.ToList())
        {
            if (wanted.Remove(member.ActorId, out var match))
            {
                member.Roles = (member.Roles & ~ScannedRoles) | match.Roles;
                member.Order = match.Order;
            }
            else if ((member.Roles & ~ScannedRoles) == 0) issue.Cast.Remove(member);
            else member.Roles &= ~ScannedRoles;
        }
        foreach (var member in wanted.Values) issue.Cast.Add(member);
        issue.Writers = info.Writers.Count == 0 ? null : Limit(string.Join(", ", info.Writers), LongestPeople);
    }

    private async Task<Actor> EnsurePersonAsync(string name, CancellationToken cancellationToken)
    {
        var lowered = name.ToLowerInvariant();
        var matches = await context.Actors
            .Where(a => a.Name.ToLower() == lowered)
            .Select(a => new { Person = a, MakesComics = a.Roles.Any(r => r.MediaItem is ComicIssue) })
            .ToListAsync(cancellationToken);
        var match = matches.Count == 1 ? matches[0] : matches.FirstOrDefault(m => m.MakesComics);
        if (match != null) return match.Person;

        var person = new Actor { Name = name, IsCustom = true };
        context.Actors.Add(person);
        await context.SaveChangesAsync(cancellationToken);
        return person;
    }

    private async Task ApplyTopicsAsync(ComicIssue issue, ComicInfo? info, CancellationToken cancellationToken)
    {
        if (info == null) return;

        var wanted = new Dictionary<Guid, decimal?>();
        foreach (var name in info.Characters) wanted.TryAdd((await EnsureTopicAsync(ComicTopicKind.Character, name, cancellationToken)).Id, null);
        foreach (var name in info.Teams) wanted.TryAdd((await EnsureTopicAsync(ComicTopicKind.Team, name, cancellationToken)).Id, null);
        for (var i = 0; i < info.StoryArcs.Count; i++)
        {
            var place = info.StoryArcNumbers.Count == info.StoryArcs.Count && decimal.TryParse(info.StoryArcNumbers[i], System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var number) && number < 100_000
                ? Math.Round(number, 2)
                : (decimal?)null;
            wanted.TryAdd((await EnsureTopicAsync(ComicTopicKind.StoryArc, info.StoryArcs[i], cancellationToken)).Id, place);
        }

        foreach (var topic in issue.Topics.ToList())
        {
            if (wanted.Remove(topic.ComicTopicId, out var place)) topic.Position = place;
            else issue.Topics.Remove(topic);
        }
        foreach (var (topicId, place) in wanted) issue.Topics.Add(new ComicIssueTopic { ComicIssueId = issue.Id, ComicTopicId = topicId, Position = place });
    }

    private async Task<ComicTopic> EnsureTopicAsync(ComicTopicKind kind, string name, CancellationToken cancellationToken)
    {
        var key = BookNames.Key(name) is { Length: > 0 } letters ? letters : Limit(name.ToLowerInvariant(), LongestKey);
        if (await context.ComicTopics.FirstOrDefaultAsync(t => t.Kind == kind && t.MatchKey == key, cancellationToken) is { } known) return known;

        var topic = new ComicTopic { Kind = kind, Name = Limit(name, LongestKey), MatchKey = key };
        context.ComicTopics.Add(topic);
        await context.SaveChangesAsync(cancellationToken);
        return topic;
    }

    private static string? MostCommon(IEnumerable<string?> names) =>
        names.OfType<string>().GroupBy(name => name).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault();

    private static string? Strictest(IEnumerable<string?> ratings) =>
        BookAgeRatings.All.LastOrDefault(ratings.OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase).Contains);

    private static string? Limited(string? text, int length) => text == null ? null : Limit(text, length);

    private static string Limit(string text, int length) => text.Length > length ? text[..length] : text;
}
