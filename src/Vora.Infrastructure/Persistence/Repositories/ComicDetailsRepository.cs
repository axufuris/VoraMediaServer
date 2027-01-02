using Microsoft.EntityFrameworkCore;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Comics.Details;
using Vora.Application.Comics.Scanning;
using Vora.Application.Metadata;
using Vora.Domain.Entities.Actors;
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

    public Task<List<Guid>> GetLibrariesAsync(CancellationToken cancellationToken = default) =>
        context.MediaLibraries.Where(l => l.Type == LibraryType.Comic).Select(l => l.Id).ToListAsync(cancellationToken);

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
            if (found != null) await RememberReferencesAsync(issueId, providerId, found, cancellationToken);
        });

    public async Task<Guid?> AskAgainAsync(Guid seriesId, CancellationToken cancellationToken = default)
    {
        var libraryId = await context.ComicSeries.Where(s => s.Id == seriesId).Select(s => (Guid?)s.LibraryId).FirstOrDefaultAsync(cancellationToken);
        if (libraryId == null) return null;

        await context.CatalogLinks
            .Where(l => context.ComicRuns.Any(r => r.ComicSeriesId == seriesId && r.Id == l.ComicRunId) || context.ComicIssues.Any(i => i.ComicSeriesId == seriesId && i.Id == l.MediaItemId))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.CheckedAt, DateTime.UnixEpoch), cancellationToken);
        await PicturesToFind(context.ComicIssues.Where(i => i.ComicSeriesId == seriesId))
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.CheckedAt, DateTime.UnixEpoch), cancellationToken);
        return libraryId;
    }

    public Task<bool> HasIssuesToAskAsync(Guid libraryId, string providerId, DateTime askedBefore, CancellationToken cancellationToken = default) =>
        IssuesToAsk(libraryId, providerId, askedBefore)
            .AnyAsync(i => i.Topics.Any(t => UnnamedTopics(providerId).Any(n => n.Id == t.ComicTopicId)) || i.Cast.Any(c => UnnamedPeople(providerId).Any(n => n.Id == c.ActorId)), cancellationToken);

    public async Task<List<ComicIssueToAsk>> GetIssuesToAskAsync(Guid libraryId, string providerId, DateTime askedBefore, int limit, CancellationToken cancellationToken = default)
    {
        var topics = UnnamedTopics(providerId);
        var people = UnnamedPeople(providerId);
        var issues = await IssuesToAsk(libraryId, providerId, askedBefore)
            .Select(i => new
            {
                i.Id,
                i.ComicVineId,
                ExternalId = context.CatalogLinks.Where(l => l.MediaItemId == i.Id && l.ProviderId == providerId).Select(l => l.ExternalId).FirstOrDefault(),
                Unnamed = i.Topics.Count(t => topics.Any(n => n.Id == t.ComicTopicId)) + i.Cast.Count(c => people.Any(n => n.Id == c.ActorId))
            })
            .Where(i => i.Unnamed > 0)
            .OrderByDescending(i => i.Unnamed)
            .ThenBy(i => i.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
        var ids = issues.ConvertAll(i => i.Id);
        var inTopics = await context.ComicIssueTopics.Where(t => ids.Contains(t.ComicIssueId) && topics.Any(n => n.Id == t.ComicTopicId)).Select(t => new { IssueId = t.ComicIssueId, Name = t.ComicTopicId }).ToListAsync(cancellationToken);
        var inCredits = await context.MediaCastMembers.Where(c => ids.Contains(c.MediaItemId) && people.Any(n => n.Id == c.ActorId)).Select(c => new { IssueId = c.MediaItemId, Name = c.ActorId }).Distinct().ToListAsync(cancellationToken);
        var unnamed = inTopics.Concat(inCredits).ToLookup(n => n.IssueId, n => n.Name);
        return issues.ConvertAll(i => new ComicIssueToAsk(i.Id, i.ExternalId, i.ComicVineId, unnamed[i.Id].ToList()));
    }

    public Task SaveReferencesAsync(Guid issueId, string providerId, ComicIssueMetadata? found, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            if (!await context.ComicIssues.AnyAsync(i => i.Id == issueId, cancellationToken)) return;

            var link = await context.CatalogLinks.FirstOrDefaultAsync(l => l.MediaItemId == issueId && l.ProviderId == providerId, cancellationToken)
                ?? Add(new CatalogLink { MediaItemId = issueId, ProviderId = providerId });
            link.CheckedAt = DateTime.UtcNow;
            link.ExternalId ??= found?.ProviderId;
            link.PageUrl ??= found?.PageUrl;
            await context.SaveChangesAsync(cancellationToken);
            if (found != null) await RememberReferencesAsync(issueId, providerId, found, cancellationToken, keepsUnknown: true);
        });

    private IQueryable<ComicIssue> IssuesToAsk(Guid libraryId, string providerId, DateTime askedBefore) =>
        context.ComicIssues.AsNoTracking()
            .Where(i => i.LibraryId == libraryId && i.MissingSince == null)
            .Where(i => context.CatalogLinks.Any(l => l.MediaItemId == i.Id && l.ExternalId != null && l.CheckedAt > DateTime.UnixEpoch))
            .Where(i => i.ComicVineId != null || context.CatalogLinks.Any(l => l.MediaItemId == i.Id && l.ProviderId == providerId && l.ExternalId != null))
            .Where(i => !context.CatalogLinks.Any(l => l.MediaItemId == i.Id && l.ProviderId == providerId && l.CheckedAt >= askedBefore));

    private IQueryable<ComicTopic> UnnamedTopics(string providerId) =>
        context.ComicTopics.Where(t => t.ImageUrl == null && !context.CatalogLinks.Any(l => l.ComicTopicId == t.Id && l.ProviderId == providerId));

    private IQueryable<Actor> UnnamedPeople(string providerId) =>
        context.Actors.Where(a => a.ProfileImageUrl == null && !context.CatalogLinks.Any(l => l.ActorId == a.Id && l.ProviderId == providerId));

    public Task<bool> HasPicturesToFindAsync(Guid libraryId, IReadOnlyCollection<string> providerIds, DateTime askAgainBefore, CancellationToken cancellationToken = default) =>
        PicturesToFind(context.ComicIssues.Where(i => i.LibraryId == libraryId)).AnyAsync(l => providerIds.Contains(l.ProviderId) && l.CheckedAt < askAgainBefore, cancellationToken);

    public async Task<List<ComicPictureToFind>> GetPicturesToFindAsync(Guid libraryId, string providerId, DateTime askAgainBefore, CancellationToken cancellationToken = default)
    {
        var rows = await PicturesToFind(context.ComicIssues.Where(i => i.LibraryId == libraryId))
            .Where(l => l.ProviderId == providerId && l.CheckedAt < askAgainBefore)
            .Select(l => new
            {
                l.Id,
                ExternalId = l.ExternalId ?? string.Empty,
                Kind = l.ComicTopic == null ? (ComicTopicKind?)null : l.ComicTopic.Kind,
                Name = l.ComicTopic != null ? l.ComicTopic.Name : l.Actor != null ? l.Actor.Name : string.Empty,
                Uses = l.ComicTopic != null ? l.ComicTopic.Issues.Count : l.Actor != null ? l.Actor.Roles.Count : 0
            })
            .OrderByDescending(l => l.Uses)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);
        return rows.ConvertAll(l => new ComicPictureToFind(l.Id, l.Kind switch
        {
            ComicTopicKind.StoryArc => ComicPictureKind.StoryArc,
            ComicTopicKind.Character => ComicPictureKind.Character,
            ComicTopicKind.Team => ComicPictureKind.Team,
            _ => ComicPictureKind.Creator
        }, l.ExternalId, l.Name));
    }

    public Task SavePictureAsync(Guid linkId, string? pictureUrl, string? pageUrl, CancellationToken cancellationToken = default) =>
        WithinGateAsync(async () =>
        {
            var link = await context.CatalogLinks.Include(l => l.ComicTopic).Include(l => l.Actor).FirstOrDefaultAsync(l => l.Id == linkId, cancellationToken);
            if (link == null) return;

            link.CheckedAt = DateTime.UtcNow;
            link.PageUrl = pageUrl ?? link.PageUrl;
            if (pictureUrl != null && link.ComicTopic is { ImageUrl: null } topic)
            {
                topic.ImageUrl = pictureUrl;
                link.Supplied.Add(ComicDetail.Picture);
            }
            if (pictureUrl != null && link.Actor is { ProfileImageUrl: null } person)
            {
                person.ProfileImageUrl = pictureUrl;
                link.Supplied.Add(ComicDetail.Picture);
            }
            await context.SaveChangesAsync(cancellationToken);
        });

    private IQueryable<CatalogLink> PicturesToFind(IQueryable<ComicIssue> issues) =>
        context.CatalogLinks.Where(l => l.ExternalId != null
            && (l.ComicTopicId != null && context.ComicTopics.Any(t => t.Id == l.ComicTopicId && t.ImageUrl == null && issues.Any(i => i.Topics.Any(used => used.ComicTopicId == t.Id)))
                || l.ActorId != null && context.Actors.Any(a => a.Id == l.ActorId && a.ProfileImageUrl == null && issues.Any(i => i.Cast.Any(c => c.ActorId == a.Id)))));

    private async Task RememberReferencesAsync(Guid issueId, string providerId, ComicIssueMetadata found, CancellationToken cancellationToken, bool keepsUnknown = false)
    {
        var topics = await context.ComicIssueTopics.Where(t => t.ComicIssueId == issueId).Select(t => new { t.ComicTopicId, t.ComicTopic.Kind, t.ComicTopic.MatchKey }).ToListAsync(cancellationToken);
        var people = await context.MediaCastMembers.Where(c => c.MediaItemId == issueId).Select(c => new { c.ActorId, c.Actor.Name }).ToListAsync(cancellationToken);
        var actorIds = people.ConvertAll(p => p.ActorId);
        var otherNames = await context.PersonNames.Where(n => actorIds.Contains(n.ActorId)).Select(n => new { n.ActorId, n.Name }).ToListAsync(cancellationToken);
        var topicByName = topics.ToLookup(t => (t.Kind, t.MatchKey), t => t.ComicTopicId);
        var personByName = people.Concat(otherNames).ToLookup(p => KnownPeople.KeyOf(BookNames.PersonName(p.Name)), p => p.ActorId);

        var named = new[] { (Kind: ComicTopicKind.Character, Given: found.Characters), (Kind: ComicTopicKind.Team, Given: found.Teams), (Kind: ComicTopicKind.StoryArc, Given: found.StoryArcs) }
            .SelectMany(kind => kind.Given.SelectMany(given => topicByName[(kind.Kind, ComicReferences.KeyOf(given.Name))].Select(id => new CatalogLink { ComicTopicId = id, ProviderId = providerId, ExternalId = given.Id, CheckedAt = DateTime.UnixEpoch })))
            .DistinctBy(link => link.ComicTopicId);
        var credited = found.Credits
            .Where(credit => credit.Id != null)
            .SelectMany(credit => personByName[KnownPeople.KeyOf(BookNames.PersonName(credit.Name))].Select(id => new CatalogLink { ActorId = id, ProviderId = providerId, ExternalId = credit.Id, CheckedAt = DateTime.UnixEpoch }))
            .DistinctBy(link => link.ActorId);

        var topicIds = topics.ConvertAll(t => t.ComicTopicId);
        var known = await context.CatalogLinks
            .Where(l => l.ProviderId == providerId && (l.ComicTopicId != null && topicIds.Contains(l.ComicTopicId.Value) || l.ActorId != null && actorIds.Contains(l.ActorId.Value)))
            .ToListAsync(cancellationToken);
        var links = named.Concat(credited).ToList();
        foreach (var link in links)
        {
            if (known.Find(k => k.ComicTopicId == link.ComicTopicId && k.ActorId == link.ActorId) is not { } kept) context.CatalogLinks.Add(link);
            else if (kept.ExternalId == null) (kept.ExternalId, kept.CheckedAt) = (link.ExternalId, link.CheckedAt);
        }
        if (keepsUnknown)
        {
            var listed = new HashSet<ComicTopicKind>();
            if (found.Characters.Count > 0) listed.Add(ComicTopicKind.Character);
            if (found.Teams.Count > 0) listed.Add(ComicTopicKind.Team);
            if (found.StoryArcs.Count > 0) listed.Add(ComicTopicKind.StoryArc);
            var unknown = topics.Where(t => listed.Contains(t.Kind)).Select(t => new CatalogLink { ComicTopicId = t.ComicTopicId, ProviderId = providerId, CheckedAt = DateTime.UtcNow })
                .Concat((found.Credits.Count > 0 ? actorIds.Distinct() : []).Select(id => new CatalogLink { ActorId = id, ProviderId = providerId, CheckedAt = DateTime.UtcNow }));
            context.CatalogLinks.AddRange(unknown.Where(link => !known.Concat(links).Any(k => k.ComicTopicId == link.ComicTopicId && k.ActorId == link.ActorId)).ToList());
        }
        await context.SaveChangesAsync(cancellationToken);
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
