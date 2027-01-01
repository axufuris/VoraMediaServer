using Microsoft.EntityFrameworkCore;
using Vora.Application.Books.Details;
using Vora.Application.Comics.Details;
using Vora.Application.Comics.Scanning;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ComicDetailsRepository(VoraDbContext context, ReferenceWriteGate gate) : IComicDetailsRepository
{
    private const int LongestPublisher = 256;
    private static readonly ComicIssueKind[] Numbered = [ComicIssueKind.Issue, ComicIssueKind.Volume, ComicIssueKind.TradePaperback, ComicIssueKind.Hardcover, ComicIssueKind.Omnibus, ComicIssueKind.GraphicNovel];
    private static readonly ComicIssueKind[] Collections = [ComicIssueKind.TradePaperback, ComicIssueKind.Hardcover, ComicIssueKind.Omnibus, ComicIssueKind.GraphicNovel];

    private readonly ComicReferences _references = new(context);

    private IQueryable<ComicIssue> Askable => context.ComicIssues.AsNoTracking()
        .Where(i => i.MissingSince == null && !i.IsCollected && Numbered.Contains(i.Kind) && i.NumberEnd == null && i.VolumeNumberEnd == null && !i.IssueKey.Contains(ComicTwins.Mark) && (i.Number != null || i.VolumeNumber != null));

    public Task<List<Guid>> GetDueRunsAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime askAgainBefore, DateTime refreshedBefore, CancellationToken cancellationToken = default)
    {
        var links = context.CatalogLinks.Where(l => providerIds.Contains(l.ProviderId));
        var fresh = links.Where(l => l.CheckedAt >= refreshedBefore && (l.ExternalId != null || l.CheckedAt >= askAgainBefore));
        return context.ComicRuns
            .AsNoTracking()
            .Where(r => r.ComicSeries.LibraryId == libraryId && r.Issues.Any(i => i.MissingSince == null))
            .Where(r => links.Any(l => l.ComicRunId == r.Id && l.ExternalId != null)
                ? links.Any(l => l.ComicRunId == r.Id && l.ExternalId != null && l.CheckedAt < refreshedBefore)
                    || Askable.Any(i => i.ComicRunId == r.Id && !fresh.Any(l => l.MediaItemId == i.Id))
                : fresh.Count(l => l.ComicRunId == r.Id) < providerIds.Count)
            .OrderByDescending(r => r.Issues.Max(i => i.AddedAt))
            .ThenBy(r => r.Id)
            .Select(r => r.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<ComicRunToLookUp?> GetRunAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        var run = await context.ComicRuns
            .AsNoTracking()
            .Where(r => r.Id == runId)
            .Select(r => new { r.Id, r.ComicSeries.LibraryId, r.ComicSeriesId, r.ComicSeries.Title, r.StartYear, r.VolumeNumber, Publisher = r.Publisher ?? r.ComicSeries.Publisher, r.ComicVineId })
            .FirstOrDefaultAsync(cancellationToken);
        if (run == null) return null;

        var issues = await Askable
            .Where(i => i.ComicRunId == runId)
            .OrderBy(i => i.ReadingOrder)
            .Select(i => new { i.Id, i.Kind, i.Number, i.VolumeNumber, i.ComicVineId })
            .ToListAsync(cancellationToken);
        var links = await context.CatalogLinks
            .AsNoTracking()
            .Where(l => l.ComicRunId == runId || context.ComicIssues.Any(i => i.ComicRunId == runId && i.Id == l.MediaItemId))
            .Select(l => new { l.MediaItemId, Link = new KnownCatalogLink(l.ProviderId, l.ExternalId, l.Region, l.Supplied, l.CheckedAt) })
            .ToListAsync(cancellationToken);
        var byIssue = links.Where(l => l.MediaItemId != null).ToLookup(l => l.MediaItemId, l => l.Link);
        return new ComicRunToLookUp
        {
            Id = run.Id,
            LibraryId = run.LibraryId,
            SeriesId = run.ComicSeriesId,
            SeriesTitle = run.Title,
            StartYear = run.StartYear,
            VolumeNumber = run.VolumeNumber,
            Publisher = run.Publisher,
            ComicVineId = run.ComicVineId,
            IsCollectedEdition = issues.Count > 0 && issues.TrueForAll(i => Collections.Contains(i.Kind)),
            Links = links.Where(l => l.MediaItemId == null).Select(l => l.Link).ToList(),
            Issues = issues.Select(i => new ComicIssueToLookUp(i.Id, i.Number ?? $"{i.VolumeNumber}", i.ComicVineId, byIssue[i.Id].ToList())).ToList()
        };
    }

    public Task SaveSeriesAsync(Guid runId, string providerId, ComicSeriesMetadata? found, bool isChosen, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var run = await context.ComicRuns.Include(r => r.ComicSeries).FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
            if (run == null) return;

            var links = await context.CatalogLinks.Where(l => l.ComicRunId == runId).ToListAsync(cancellationToken);
            if (isChosen)
            {
                await ForgetAsync(run, links, cancellationToken);
                links = [];
            }
            var link = links.FirstOrDefault(l => l.ProviderId == providerId) ?? Add(new CatalogLink { ComicRunId = runId, ProviderId = providerId });
            link.CheckedAt = DateTime.UtcNow;
            if (found != null)
            {
                Describe(link, found.ProviderId, found.PageUrl, found.TextSources);
                run.ComicVineId = found.ComicVineId ?? run.ComicVineId;
                var series = run.ComicSeries;
                if (Takes(series, link, ComicDetail.Overview, nameof(ComicSeries.Overview), series.Overview == null, found.Description != null)) series.Overview = found.Description;
                if (Takes(series, link, ComicDetail.Publisher, nameof(ComicSeries.Publisher), run.Publisher == null, found.Publisher != null))
                {
                    run.Publisher = BookReferences.Limited(found.Publisher, LongestPublisher);
                    series.Publisher ??= run.Publisher;
                }
            }
            await context.SaveChangesAsync(cancellationToken);
        });

    public Task SaveIssueAsync(Guid issueId, string providerId, ComicIssueMetadata? found, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var issue = await IssuesWithPeople.FirstOrDefaultAsync(i => i.Id == issueId, cancellationToken);
            if (issue == null) return;

            var link = await context.CatalogLinks.FirstOrDefaultAsync(l => l.MediaItemId == issueId && l.ProviderId == providerId, cancellationToken)
                ?? Add(new CatalogLink { MediaItemId = issueId, ProviderId = providerId });
            link.CheckedAt = DateTime.UtcNow;
            if (found != null)
            {
                Describe(link, found.ProviderId, found.PageUrl, found.TextSources);
                await ApplyAsync(issue, link, found, cancellationToken);
                issue.LastMetadataRefresh = link.CheckedAt;
            }
            await context.SaveChangesAsync(cancellationToken);
        });

    public async Task<Guid?> AskAgainAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        var libraryId = await context.ComicSeries.Where(s => s.Id == seriesId).Select(s => (Guid?)s.LibraryId).FirstOrDefaultAsync(cancellationToken);
        if (libraryId == null) return null;

        await context.CatalogLinks
            .Where(l => context.ComicRuns.Any(r => r.ComicSeriesId == seriesId && r.Id == l.ComicRunId) || context.ComicIssues.Any(i => i.ComicSeriesId == seriesId && i.Id == l.MediaItemId))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.CheckedAt, DateTime.UnixEpoch), cancellationToken);
        return libraryId;
    }

    private IQueryable<ComicIssue> IssuesWithPeople => context.ComicIssues.AsSplitQuery().Include(i => i.Cast).ThenInclude(c => c.Actor).Include(i => i.Topics).OrderBy(i => i.Id);

    private async Task ApplyAsync(ComicIssue issue, CatalogLink link, ComicIssueMetadata found, CancellationToken cancellationToken)
    {
        issue.ComicVineId ??= found.ComicVineId;
        if (Takes(issue, link, ComicDetail.StoryTitle, nameof(ComicIssue.StoryTitle), issue.StoryTitle == null, found.Title != null)) issue.StoryTitle = BookReferences.Limited(found.Title, BookReferences.LongestTitle);
        if (Takes(issue, link, ComicDetail.Overview, nameof(ComicIssue.Overview), issue.Overview == null, found.Description != null)) issue.Overview = found.Description;
        if ((found.CoverDate ?? found.StoreDate) is { } date
            && Takes(issue, link, ComicDetail.ReleaseDate, nameof(ComicIssue.ReleaseDate), issue.ReleaseDate is null or { Month: 1, Day: 1 }, true)) issue.ReleaseDate = date;
        if (ComicCreditRoles.AgeRating(found.AgeRating) is { } rating && Takes(issue, link, ComicDetail.AgeRating, nameof(ComicIssue.ContentRating), issue.ContentRating == null, true)) issue.ContentRating = rating;

        var credits = found.Credits.Select(c => (c.Name, Role: ComicCreditRoles.From(c.Roles))).Where(c => c.Role != MediaCastRole.None).ToList();
        if (Takes(issue, link, ComicDetail.People, nameof(ComicIssue.Cast), issue.Cast.Count == 0, credits.Count > 0)) await _references.SetPeopleAsync(issue, credits, cancellationToken);

        var topics = Topics(ComicTopicKind.Character, found.Characters).Concat(Topics(ComicTopicKind.Team, found.Teams)).Concat(Topics(ComicTopicKind.StoryArc, found.StoryArcs)).ToList();
        if (Takes(issue, link, ComicDetail.Topics, nameof(ComicIssue.Topics), issue.Topics.Count == 0, topics.Count > 0)) await _references.SetTopicsAsync(issue, topics, cancellationToken);
    }

    private async Task ForgetAsync(ComicRun run, List<CatalogLink> links, CancellationToken cancellationToken)
    {
        if (links.Exists(l => l.Supplied.Contains(ComicDetail.Overview))) run.ComicSeries.Overview = null;
        if (links.Exists(l => l.Supplied.Contains(ComicDetail.Publisher)))
        {
            if (run.ComicSeries.Publisher == run.Publisher) run.ComicSeries.Publisher = null;
            run.Publisher = null;
        }
        run.ComicVineId = null;
        context.CatalogLinks.RemoveRange(links);

        var issueLinks = await context.CatalogLinks.Where(l => context.ComicIssues.Any(i => i.ComicRunId == run.Id && i.Id == l.MediaItemId)).ToListAsync(cancellationToken);
        var supplied = issueLinks.ToLookup(l => l.MediaItemId, l => l.Supplied);
        foreach (var issue in await IssuesWithPeople.Where(i => i.ComicRunId == run.Id).ToListAsync(cancellationToken))
        {
            await _references.ClearAsync(issue, supplied[issue.Id].SelectMany(details => details), cancellationToken);
        }
        context.CatalogLinks.RemoveRange(issueLinks);
        await context.SaveChangesAsync(cancellationToken);
    }

    private static bool Takes(MediaItem item, CatalogLink link, string detail, string lockName, bool isEmpty, bool isOffered)
    {
        if (!isOffered || item.IsLocked(lockName) || (!isEmpty && !link.Supplied.Contains(detail))) return false;
        if (!link.Supplied.Contains(detail)) link.Supplied.Add(detail);
        return true;
    }

    private static void Describe(CatalogLink link, string externalId, string? pageUrl, IReadOnlyList<CatalogCredit> textSources)
    {
        link.ExternalId = externalId;
        link.PageUrl = pageUrl;
        link.TextSources = CatalogCredits.Stored(textSources);
    }

    private static IEnumerable<(ComicTopicKind, string, decimal?)> Topics(ComicTopicKind kind, IReadOnlyList<ComicReference> named) => named.Select(n => (kind, n.Name, (decimal?)null));

    private CatalogLink Add(CatalogLink link)
    {
        context.CatalogLinks.Add(link);
        return link;
    }

    private Task WithinGateAsync(Func<Task> save) =>
        gate.RunAsync(async () =>
        {
            context.ChangeTracker.Clear();
            try
            {
                await save();
            }
            finally
            {
                context.ChangeTracker.Clear();
            }
        });
}
