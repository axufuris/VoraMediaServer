using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vora.Application.Artwork.Collages;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books;
using Vora.Application.Books.Details;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.Details;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Search;
using Vora.Application.Search.ViewModels;
using Vora.Domain.Entities.Comics;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Persistence.Repositories;

public class ComicRepository(VoraDbContext context, ICatalogCredits credits) : IComicRepository
{
    private const int RecentlyReadIssues = 500;
    private const int TopicsShown = 60;
    private const int CoversToChooseFrom = 12;

    private static readonly (MediaCastRole Role, string Name)[] Crafts =
    [
        (MediaCastRole.Writer, "Writer"), (MediaCastRole.Penciller, "Penciller"), (MediaCastRole.Inker, "Inker"), (MediaCastRole.Colorist, "Colorist"),
        (MediaCastRole.Letterer, "Letterer"), (MediaCastRole.CoverArtist, "Cover artist"), (MediaCastRole.Editor, "Editor"), (MediaCastRole.Translator, "Translator")
    ];

    private readonly SpoilerGuard spoilers = new(context);

    public async Task<ComicSeriesPageVM> ListSeriesAsync(ComicSeriesQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var issues = Issues(access);
        var shelf = Series(access);
        if (query.LibraryId is { } libraryId) shelf = shelf.Where(s => s.LibraryId == libraryId);
        if (query.Publisher is { } publisher) shelf = shelf.Where(s => s.Publisher == publisher);
        if (query.FavoritesOnly) shelf = shelf.Where(s => context.ProfileFavorites.Any(f => f.ProfileId == profileId && f.MediaItemId == s.Id));
        if (query.UnmatchedOnly) shelf = shelf.Where(s => issues.Any(i => i.ComicSeriesId == s.Id && !context.CatalogLinks.Any(l => l.ComicRunId == i.ComicRunId && l.ExternalId != null)));
        if (query.PersonId is { } personId) shelf = shelf.Where(s => issues.Any(i => i.ComicSeriesId == s.Id && i.Cast.Any(c => c.ActorId == personId)));
        if (query.TopicId is { } topicId) shelf = shelf.Where(s => issues.Any(i => i.ComicSeriesId == s.Id && i.Topics.Any(t => t.ComicTopicId == topicId)));

        foreach (var pattern in LikePattern.Words(query.Search))
        {
            shelf = shelf.Where(s => EF.Functions.ILike(s.Title, pattern)
                || s.OtherNames.Any(n => EF.Functions.ILike(n.Name, pattern))
                || (s.Publisher != null && EF.Functions.ILike(s.Publisher, pattern))
                || issues.Any(i => i.ComicSeriesId == s.Id && ((i.StoryTitle != null && EF.Functions.ILike(i.StoryTitle, pattern)) || (i.Writers != null && EF.Functions.ILike(i.Writers, pattern)))));
        }

        var states = context.UserReadingStates.Where(s => s.ProfileId == profileId);
        var finished = issues.Where(i => !i.IsCollected && states.Any(r => r.MediaItemId == i.Id && r.IsFinished));
        var started = issues.Where(i => !i.IsCollected && states.Any(r => r.MediaItemId == i.Id && (r.IsFinished || r.PageIndex > 0)));
        var unread = issues.Where(i => !i.IsCollected && !states.Any(r => r.MediaItemId == i.Id && r.IsFinished));
        shelf = query.Status switch
        {
            ReadingStatus.Finished => shelf.Where(s => finished.Any(i => i.ComicSeriesId == s.Id) && !unread.Any(i => i.ComicSeriesId == s.Id)),
            ReadingStatus.InProgress => shelf.Where(s => started.Any(i => i.ComicSeriesId == s.Id) && unread.Any(i => i.ComicSeriesId == s.Id)),
            ReadingStatus.NotStarted => shelf.Where(s => !started.Any(i => i.ComicSeriesId == s.Id)),
            _ => shelf
        };

        return new ComicSeriesPageVM
        {
            Total = await shelf.CountAsync(cancellationToken),
            Items = await Sorted(shelf, query, profileId)
                .Skip(Math.Max(0, query.Skip))
                .Take(Math.Clamp(query.Take, 1, ComicSeriesQuery.LargestPage))
                .Select(SeriesItem(profileId, issues))
                .ToListAsync(cancellationToken)
        };
    }

    public async Task<List<ComicSearchResultVM>> SearchAsync(string text, Guid? profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default)
    {
        var issues = Issues(access);
        var found = new List<ComicSearchResultVM>();
        if (ComicSearchTerms.From(text) is { } terms)
        {
            var volume = int.TryParse(terms.Number, out var number) ? number : (int?)null;
            var numbered = issues;
            foreach (var pattern in LikePattern.Words(terms.Series)) numbered = numbered.Where(i => EF.Functions.ILike(i.ComicSeries.Title, pattern) || i.ComicSeries.OtherNames.Any(n => EF.Functions.ILike(n.Name, pattern)));
            numbered = terms.IsVolume
                ? numbered.Where(i => i.VolumeNumber == volume)
                : numbered.Where(i => i.Number == terms.Number || (i.Number == null && i.VolumeNumber == volume));
            found.AddRange(await IssueResultsAsync(numbered, limit));
        }

        var series = Series(access);
        foreach (var pattern in LikePattern.Words(text)) series = series.Where(s => EF.Functions.ILike(s.Title, pattern) || s.OtherNames.Any(n => EF.Functions.ILike(n.Name, pattern)));
        var start = LikePattern.StartingWith(text.Trim());
        found.AddRange(await series
            .OrderBy(s => EF.Functions.ILike(s.Title, start) ? 0 : 1)
            .ThenBy(s => s.SortTitle ?? s.Title)
            .ThenBy(s => s.Id)
            .Take(limit)
            .Select(s => new ComicSearchResultVM
            {
                Id = s.Id,
                Kind = ComicSearchResultKind.Series,
                SeriesId = s.Id,
                Title = s.Title,
                CoverUrl = s.PosterUrl ?? DrawnCoverAddress.For(s.Id, s.Title),
                Year = s.StartYear,
                Publisher = s.Publisher,
                Issues = issues.Count(i => i.ComicSeriesId == s.Id && !i.IsCollected),
                Unread = issues.Count(i => i.ComicSeriesId == s.Id && !i.IsCollected && !context.UserReadingStates.Any(r => r.ProfileId == profileId && r.MediaItemId == i.Id && r.IsFinished))
            })
            .ToListAsync(cancellationToken));

        if (found.Count < limit)
        {
            var stories = issues.Where(i => i.StoryTitle != null);
            foreach (var pattern in LikePattern.Words(text)) stories = stories.Where(i => i.StoryTitle != null && EF.Functions.ILike(i.StoryTitle, pattern));
            found.AddRange(await IssueResultsAsync(stories, limit));
        }
        var results = found.DistinctBy(r => r.Id).Take(limit).ToList();
        var hidden = await spoilers.FindHiddenAsync(profileId, results.Where(r => r is { Kind: ComicSearchResultKind.Issue, IsFinished: false }).Select(r => r.Id).ToList(), cancellationToken);
        foreach (var result in results.Where(r => hidden.Contains(r.Id)))
        {
            result.HidesSpoilers = true;
            result.CoverUrl = null;
        }
        return results;

        Task<List<ComicSearchResultVM>> IssueResultsAsync(IQueryable<ComicIssue> wanted, int most) =>
            wanted
                .OrderBy(i => i.ComicSeries.SortTitle ?? i.ComicSeries.Title)
                .ThenBy(i => i.IsCollected)
                .ThenBy(i => i.ReadingOrder)
                .ThenBy(i => i.Id)
                .Take(most)
                .Select(i => new ComicSearchResultVM
                {
                    Id = i.Id,
                    Kind = ComicSearchResultKind.Issue,
                    SeriesId = i.ComicSeriesId,
                    Title = i.Title,
                    StoryTitle = i.StoryTitle,
                    CoverUrl = i.PosterUrl ?? DrawnCoverAddress.For(i.Id, i.Title),
                    Year = i.ReleaseDate == null ? null : i.ReleaseDate.Value.Year,
                    Publisher = i.Publisher,
                    Progress = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == i.Id).Select(s => s.Progress).FirstOrDefault(),
                    IsFinished = context.UserReadingStates.Any(s => s.ProfileId == profileId && s.MediaItemId == i.Id && s.IsFinished)
                })
                .ToListAsync(cancellationToken);
    }

    public Task<List<ComicSeriesListItemVM>> GetSeriesItemsAsync(IReadOnlyCollection<Guid> seriesIds, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        Series(access).Where(s => seriesIds.Contains(s.Id)).Select(SeriesItem(profileId, Issues(access))).ToListAsync(cancellationToken);

    public async Task<List<ComicIssueListItemVM>> GetIssueItemsAsync(IReadOnlyCollection<Guid> issueIds, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var issues = await Issues(access).Where(i => issueIds.Contains(i.Id)).Select(IssueItem(profileId)).ToListAsync(cancellationToken);
        await spoilers.HideAsync(profileId, issues, cancellationToken);
        return issues;
    }

    public async Task<ComicSeriesDetailsVM?> GetSeriesAsync(Guid seriesId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var issues = Issues(access);
        var item = await Series(access).Where(s => s.Id == seriesId).Select(SeriesItem(profileId, issues)).FirstOrDefaultAsync(cancellationToken);
        if (item == null) return null;

        var extra = await context.ComicSeries
            .AsNoTracking()
            .Where(s => s.Id == seriesId)
            .Select(s => new { s.Overview, s.Direction, Rating = s.ContentRating ?? s.Library.DefaultAgeRating, s.ServerAdminRating, MyRating = context.UserMediaRatings.Where(r => r.ProfileId == profileId && r.MediaItemId == s.Id).Select(r => (decimal?)r.Rating).FirstOrDefault() })
            .FirstAsync(cancellationToken);
        var own = issues.Where(i => i.ComicSeriesId == seriesId);

        var details = new ComicSeriesDetailsVM
        {
            Id = item.Id,
            LibraryId = item.LibraryId,
            Title = item.Title,
            CoverUrl = item.CoverUrl,
            StartYear = item.StartYear,
            Publisher = item.Publisher,
            Issues = item.Issues,
            CollectedEditions = item.CollectedEditions,
            Unread = item.Unread,
            AddedAt = item.AddedAt,
            LastReadAt = item.LastReadAt,
            Overview = extra.Overview,
            AgeRating = extra.Rating,
            MyRating = extra.MyRating,
            ServerAdminRating = extra.ServerAdminRating,
            Direction = extra.Direction ?? ComicDirection.LeftToRight,
            Runs = await GetRunsAsync(own, profileId, cancellationToken),
            People = await GetPeopleAsync(own, cancellationToken),
            Topics = await GetTopicsAsync(own, TopicsShown, cancellationToken),
            UpNext = await GetUpNextAsync(own, profileId, cancellationToken),
            Credits = await GetCreditsAsync(l => l.ExternalId != null && own.Any(i => i.ComicRunId == l.ComicRunId), cancellationToken)
        };
        details.Credits = await WithPictureCreditsAsync(details.Credits, details.Topics, details.People, cancellationToken);
        await AddCoversAsync(details.People, profileId, access, cancellationToken);
        await AddCoversAsync(details.Topics, profileId, access, cancellationToken);
        if (details.UpNext is { } upNext) await spoilers.HideAsync(profileId, [upNext.Issue], cancellationToken);
        return details;
    }

    public async Task<ComicIssuePageVM> ListIssuesAsync(ComicIssueQuery query, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var issues = Issues(access);
        if (query.SeriesId is { } seriesId) issues = issues.Where(i => i.ComicSeriesId == seriesId);
        if (query.RunId is { } runId) issues = issues.Where(i => i.ComicRunId == runId);
        if (query.LibraryId is { } libraryId) issues = issues.Where(i => i.LibraryId == libraryId);
        if (query.FavoritesOnly) issues = issues.Where(i => context.ProfileFavorites.Any(f => f.ProfileId == profileId && f.MediaItemId == i.Id));
        if (query.PersonId is { } personId) issues = issues.Where(i => i.Cast.Any(c => c.ActorId == personId));
        if (query.TopicId is { } topicId) issues = issues.Where(i => i.Topics.Any(t => t.ComicTopicId == topicId));
        if (query.Collected is { } collected) issues = issues.Where(i => i.IsCollected == collected);

        var ordered = query.SeriesId != null || query.RunId != null
            ? issues.OrderBy(i => i.ReadingOrder)
            : issues
                .OrderBy(i => i.Topics.Where(t => t.ComicTopicId == query.TopicId).Select(t => t.Position).FirstOrDefault() == null)
                .ThenBy(i => i.Topics.Where(t => t.ComicTopicId == query.TopicId).Select(t => t.Position).FirstOrDefault())
                .ThenBy(i => i.ReleaseDate == null)
                .ThenBy(i => i.ReleaseDate)
                .ThenBy(i => i.SortTitle ?? i.Title);

        var page = new ComicIssuePageVM
        {
            Total = await issues.CountAsync(cancellationToken),
            Items = await ordered
                .ThenBy(i => i.Id)
                .Skip(Math.Max(0, query.Skip))
                .Take(Math.Clamp(query.Take, 1, ComicSeriesQuery.LargestPage))
                .Select(IssueItem(profileId))
                .ToListAsync(cancellationToken)
        };
        await spoilers.HideAsync(profileId, page.Items, cancellationToken);
        return page;
    }

    public async Task<ComicIssueDetailsVM?> GetIssueAsync(Guid issueId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var issues = Issues(access);
        var item = await issues.Where(i => i.Id == issueId).Select(IssueItem(profileId)).FirstOrDefaultAsync(cancellationToken);
        if (item == null) return null;

        var extra = await context.ComicIssues
            .AsNoTracking()
            .Where(i => i.Id == issueId)
            .Select(i => new
            {
                i.Overview,
                i.Publisher,
                Direction = i.Direction ?? i.ComicSeries.Direction,
                Rating = i.ContentRating ?? i.ComicSeries.ContentRating ?? i.Library.DefaultAgeRating,
                i.ServerAdminRating,
                MyRating = context.UserMediaRatings.Where(r => r.ProfileId == profileId && r.MediaItemId == i.Id).Select(r => (decimal?)r.Rating).FirstOrDefault(),
                Versions = i.MediaParts.OrderBy(p => p.PartNumber).Select(p => new ComicVersionVM { Id = p.Id, Format = p.Container, SizeBytes = p.FileSizeBytes ?? 0 }).ToList()
            })
            .FirstAsync(cancellationToken);
        var own = issues.Where(i => i.Id == issueId);
        var beside = issues.Where(i => i.ComicSeriesId == item.SeriesId && i.IsCollected == item.IsCollected);
        var state = await context.UserReadingStates.AsNoTracking().FirstOrDefaultAsync(s => s.ProfileId == profileId && s.MediaItemId == issueId, cancellationToken);

        var details = new ComicIssueDetailsVM
        {
            Id = item.Id,
            LibraryId = item.LibraryId,
            SeriesId = item.SeriesId,
            SeriesTitle = item.SeriesTitle,
            RunId = item.RunId,
            Kind = item.Kind,
            IsCollected = item.IsCollected,
            Title = item.Title,
            Number = item.Number,
            NumberEnd = item.NumberEnd,
            VolumeNumber = item.VolumeNumber,
            VolumeNumberEnd = item.VolumeNumberEnd,
            StoryTitle = item.StoryTitle,
            CoverUrl = item.CoverUrl,
            ReleaseDate = item.ReleaseDate,
            ReadingOrder = item.ReadingOrder,
            PageCount = item.PageCount,
            PageIndex = item.PageIndex,
            Progress = item.Progress,
            IsFinished = item.IsFinished,
            AddedAt = item.AddedAt,
            Overview = extra.Overview,
            Publisher = extra.Publisher,
            AgeRating = extra.Rating,
            MyRating = extra.MyRating,
            ServerAdminRating = extra.ServerAdminRating,
            Direction = extra.Direction ?? ComicDirection.LeftToRight,
            Versions = extra.Versions,
            People = await GetPeopleAsync(own, cancellationToken),
            Topics = await GetTopicsAsync(own, TopicsShown, cancellationToken),
            Previous = await beside.Where(i => i.ReadingOrder < item.ReadingOrder).OrderByDescending(i => i.ReadingOrder).Select(IssueItem(profileId)).FirstOrDefaultAsync(cancellationToken),
            Next = await beside.Where(i => i.ReadingOrder > item.ReadingOrder).OrderBy(i => i.ReadingOrder).Select(IssueItem(profileId)).FirstOrDefaultAsync(cancellationToken),
            State = ComicReadingRules.Describe(issueId, state),
            Credits = await GetCreditsAsync(l => l.MediaItemId == issueId && l.Supplied.Count > 0, cancellationToken)
        };
        details.Credits = await WithPictureCreditsAsync(details.Credits, details.Topics, details.People, cancellationToken);
        await AddCoversAsync(details.People, profileId, access, cancellationToken);
        await AddCoversAsync(details.Topics, profileId, access, cancellationToken);
        await spoilers.HideAsync(profileId, new[] { details, details.Previous, details.Next }.OfType<ComicIssueListItemVM>().ToList(), cancellationToken);
        return details;
    }

    private async Task<List<CatalogCreditVM>> GetCreditsAsync(Expression<Func<CatalogLink, bool>> which, CancellationToken cancellationToken) =>
        credits.For(await context.CatalogLinks
            .AsNoTracking()
            .Where(which)
            .OrderBy(l => l.ProviderId)
            .ThenBy(l => l.PageUrl)
            .Select(l => new CreditedSource(l.ProviderId, l.PageUrl, l.TextSources))
            .ToListAsync(cancellationToken));

    public async Task<ComicPictureCreditsVM> GetPictureCreditsAsync(Guid? libraryId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var issues = InLibrary(Issues(access), libraryId);
        var pictured = context.CatalogLinks.AsNoTracking().Where(l => l.Supplied.Contains(ComicDetail.Picture));
        var topics = await pictured
            .Where(l => l.ComicTopicId != null && issues.Any(i => i.Topics.Any(t => t.ComicTopicId == l.ComicTopicId)))
            .Select(l => new { Kind = l.ComicTopic == null ? (ComicTopicKind?)null : l.ComicTopic.Kind, l.ProviderId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var people = await pictured
            .Where(l => l.ActorId != null && issues.Any(i => i.Cast.Any(c => c.ActorId == l.ActorId)))
            .Select(l => l.ProviderId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return new ComicPictureCreditsVM
        {
            StoryArcs = From(topics.Where(t => t.Kind == ComicTopicKind.StoryArc).Select(t => t.ProviderId)),
            Characters = From(topics.Where(t => t.Kind == ComicTopicKind.Character).Select(t => t.ProviderId)),
            Teams = From(topics.Where(t => t.Kind == ComicTopicKind.Team).Select(t => t.ProviderId)),
            Creators = From(people)
        };

        List<CatalogCreditVM> From(IEnumerable<string> providerIds) => credits.For(providerIds.Order(StringComparer.Ordinal).Select(id => new CreditedSource(id, null, [])));
    }

    private async Task<List<CatalogCreditVM>> WithPictureCreditsAsync(List<CatalogCreditVM> known, IEnumerable<ComicTopicVM> topics, IEnumerable<ComicPersonVM> people, CancellationToken cancellationToken)
    {
        var topicIds = topics.Where(t => t.ImageUrl != null).Select(t => (Guid?)t.Id).ToList();
        var personIds = people.Where(p => p.ImageUrl != null).Select(p => (Guid?)p.Id).ToList();
        var providerIds = await context.CatalogLinks
            .AsNoTracking()
            .Where(l => l.Supplied.Contains(ComicDetail.Picture) && (topicIds.Contains(l.ComicTopicId) || personIds.Contains(l.ActorId)))
            .Select(l => l.ProviderId)
            .Distinct()
            .ToListAsync(cancellationToken);
        return [.. known, .. credits.For(providerIds.Order(StringComparer.Ordinal).Select(id => new CreditedSource(id, null, []))).Where(credit => !known.Exists(shown => shown.Text == credit.Text))];
    }

    public async Task<List<ComicTopicVM>> ListTopicsAsync(ComicTopicKind kind, Guid? libraryId, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var topics = await TopicCounts(InLibrary(Issues(access), libraryId)).Where(t => t.Kind == kind).ToListAsync(cancellationToken);
        await AddCoversAsync(topics, profileId, access, cancellationToken);
        return topics.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<List<ComicPersonVM>> ListPeopleAsync(Guid? libraryId, Guid? profileId, MediaAccessFilter access, Guid? favoritesOf = null, CancellationToken cancellationToken = default)
    {
        var people = await GetPeopleAsync(InLibrary(Issues(access), libraryId), cancellationToken);
        if (favoritesOf != null)
        {
            var favorites = await context.ProfileFavorites.Where(f => f.ProfileId == favoritesOf && f.ActorId != null).Select(f => f.ActorId).ToHashSetAsync(cancellationToken);
            people = people.Where(p => favorites.Contains(p.Id)).ToList();
        }
        await AddCoversAsync(people, profileId, access, cancellationToken);
        return people.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<List<ComicPublisherVM>> ListPublishersAsync(Guid? libraryId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var rows = await Series(access)
            .Where(s => s.Publisher != null && (libraryId == null || s.LibraryId == libraryId))
            .OrderBy(s => s.SortTitle ?? s.Title)
            .Select(s => new { s.Id, s.Title, s.Publisher, s.PosterUrl })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.Publisher ?? string.Empty)
            .Select(g => new ComicPublisherVM { Name = g.Key, Series = g.Count(), CoverUrl = g.Select(r => r.PosterUrl).FirstOrDefault(url => url != null) ?? DrawnCoverAddress.For(g.First().Id, g.First().Title) })
            .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<List<ContinueReadingComicVM>> GetContinueReadingAsync(Guid profileId, MediaAccessFilter access, int limit, CancellationToken cancellationToken = default)
    {
        var issues = Issues(access);
        var recent = await context.UserReadingStates
            .AsNoTracking()
            .Where(s => s.ProfileId == profileId && s.LastReadAt != null && (s.IsFinished || s.PageIndex > 0))
            .Join(issues, s => s.MediaItemId, i => i.Id, (s, i) => new { i.Id, i.ComicSeriesId, i.ReadingOrder, i.IsCollected, s.IsFinished, s.IsHiddenFromContinue, s.LastReadAt })
            .OrderByDescending(r => r.LastReadAt)
            .Take(RecentlyReadIssues)
            .ToListAsync(cancellationToken);

        var rows = new List<ContinueReadingComicVM>();
        foreach (var last in recent.DistinctBy(r => r.ComicSeriesId).Where(r => !r.IsHiddenFromContinue))
        {
            if (rows.Count == limit) break;
            var wanted = last.IsFinished
                ? Unread(issues, profileId).Where(i => i.ComicSeriesId == last.ComicSeriesId && i.IsCollected == last.IsCollected && i.ReadingOrder > last.ReadingOrder).OrderBy(i => i.ReadingOrder)
                : issues.Where(i => i.Id == last.Id);
            if (await wanted.Select(IssueItem(profileId)).FirstOrDefaultAsync(cancellationToken) is not { } issue) continue;
            rows.Add(new ContinueReadingComicVM { Kind = last.IsFinished ? ComicUpNextKind.Next : ComicUpNextKind.Continue, Issue = issue, LastReadAt = last.LastReadAt ?? DateTime.MinValue });
        }
        return rows;
    }

    public async Task<ComicHistoryPageVM> GetHistoryAsync(Guid profileId, MediaAccessFilter access, int skip, int take, CancellationToken cancellationToken = default)
    {
        var rows = context.ReadingHistory
            .AsNoTracking()
            .Where(h => h.ProfileId == profileId)
            .Join(Issues(access), h => h.MediaItemId, i => i.Id, (h, i) => new { Entry = h, Issue = i });
        return new ComicHistoryPageVM
        {
            Total = await rows.CountAsync(cancellationToken),
            Items = await rows
                .OrderByDescending(r => r.Entry.LastReadAt)
                .ThenBy(r => r.Entry.Id)
                .Skip(Math.Max(0, skip))
                .Take(Math.Clamp(take, 1, ComicSeriesQuery.LargestPage))
                .Select(r => new ComicHistoryVM
                {
                    Id = r.Entry.Id,
                    IssueId = r.Issue.Id,
                    SeriesId = r.Issue.ComicSeriesId,
                    SeriesTitle = r.Issue.ComicSeries.Title,
                    Title = r.Issue.Title,
                    CoverUrl = r.Issue.PosterUrl ?? DrawnCoverAddress.For(r.Issue.Id, r.Issue.Title),
                    StartedAt = r.Entry.StartedAt,
                    LastReadAt = r.Entry.LastReadAt,
                    FinishedAt = r.Entry.FinishedAt,
                    Progress = r.Entry.Progress,
                    DeviceName = r.Entry.DeviceName
                })
                .ToListAsync(cancellationToken)
        };
    }

    public Task<ComicFacts?> GetFactsAsync(Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        Issues(access)
            .Where(i => i.Id == issueId)
            .Select(i => new ComicFacts(i.Id, i.ComicSeriesId, i.PageCount ?? 0, i.Direction ?? i.ComicSeries.Direction ?? ComicDirection.LeftToRight))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Guid?> GetLastReadIssueAsync(Guid profileId, Guid seriesId, CancellationToken cancellationToken = default) =>
        context.UserReadingStates
            .Where(s => s.ProfileId == profileId && s.LastReadAt != null && (s.IsFinished || s.PageIndex > 0))
            .Join(context.ComicIssues.Where(i => i.ComicSeriesId == seriesId && i.MissingSince == null), s => s.MediaItemId, i => i.Id, (s, i) => s)
            .OrderByDescending(s => s.LastReadAt)
            .Select(s => (Guid?)s.MediaItemId)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<List<Guid>?> GetIssueIdsAsync(Guid seriesId, Guid? throughIssueId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (!await Series(access).AnyAsync(s => s.Id == seriesId, cancellationToken)) return null;

        var issues = Issues(access).Where(i => i.ComicSeriesId == seriesId);
        if (throughIssueId is { } lastId)
        {
            var last = await issues.Where(i => i.Id == lastId).Select(i => new { i.ReadingOrder, i.IsCollected }).FirstOrDefaultAsync(cancellationToken);
            if (last == null) return null;
            issues = issues.Where(i => i.IsCollected == last.IsCollected && i.ReadingOrder <= last.ReadingOrder);
        }
        return await issues.OrderBy(i => i.ReadingOrder).Select(i => i.Id).ToListAsync(cancellationToken);
    }

    public Task<List<ComicFile>> GetFilesAsync(Guid issueId, CancellationToken cancellationToken = default) =>
        context.ComicIssues
            .AsNoTracking()
            .Where(i => i.Id == issueId)
            .SelectMany(i => i.MediaParts)
            .OrderBy(p => p.PartNumber)
            .Select(p => new ComicFile(p.Id, p.FilePath))
            .ToListAsync(cancellationToken);

    private IQueryable<ComicSeries> Series(MediaAccessFilter access)
    {
        var issues = Issues(access);
        return context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<ComicSeries>().Where(s => issues.Any(i => i.ComicSeriesId == s.Id));
    }

    private IQueryable<ComicIssue> Issues(MediaAccessFilter access) =>
        context.MediaItems.AsNoTracking().Where(MediaAccessRules.Openable(access)).OfType<ComicIssue>();

    private static IQueryable<ComicIssue> InLibrary(IQueryable<ComicIssue> issues, Guid? libraryId) =>
        libraryId is { } id ? issues.Where(i => i.LibraryId == id) : issues;

    private IQueryable<ComicIssue> Unread(IQueryable<ComicIssue> issues, Guid? profileId) =>
        issues.Where(i => !context.UserReadingStates.Any(s => s.ProfileId == profileId && s.MediaItemId == i.Id && s.IsFinished));

    private async Task<List<ComicRunVM>> GetRunsAsync(IQueryable<ComicIssue> issues, Guid? profileId, CancellationToken cancellationToken)
    {
        var rows = await issues
            .Where(i => !i.IsCollected)
            .Select(i => new
            {
                i.ComicRunId,
                i.ComicRun.VolumeNumber,
                i.ComicRun.StartYear,
                i.ComicRun.Publisher,
                i.ReadingOrder,
                Finished = context.UserReadingStates.Any(s => s.ProfileId == profileId && s.MediaItemId == i.Id && s.IsFinished)
            })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.ComicRunId)
            .OrderBy(g => g.Min(r => r.ReadingOrder))
            .Select(g => g.First() is var run ? new ComicRunVM
            {
                Id = g.Key,
                Title = RunTitle(run.VolumeNumber, run.StartYear),
                VolumeNumber = run.VolumeNumber,
                StartYear = run.StartYear,
                Publisher = run.Publisher,
                Issues = g.Count(),
                Unread = g.Count(r => !r.Finished)
            } : new ComicRunVM())
            .ToList();
    }

    private static string RunTitle(int? volume, int? year) => (volume, year) switch
    {
        ({ } number, { } started) => $"Vol. {number} ({started})",
        ({ } number, _) => $"Vol. {number}",
        (_, { } started) => started.ToString(System.Globalization.CultureInfo.InvariantCulture),
        _ => "Issues"
    };

    private async Task<ComicUpNextVM?> GetUpNextAsync(IQueryable<ComicIssue> issues, Guid? profileId, CancellationToken cancellationToken)
    {
        var last = await context.UserReadingStates
            .AsNoTracking()
            .Where(s => s.ProfileId == profileId && (s.IsFinished || s.PageIndex > 0))
            .Join(issues, s => s.MediaItemId, i => i.Id, (s, i) => new { i.Id, i.ReadingOrder, i.IsCollected, s.IsFinished, s.LastReadAt })
            .OrderByDescending(r => r.LastReadAt ?? DateTime.MinValue)
            .ThenByDescending(r => r.ReadingOrder)
            .FirstOrDefaultAsync(cancellationToken);
        if (last is { IsFinished: false })
        {
            return await UpNextAsync(issues.Where(i => i.Id == last.Id), ComicUpNextKind.Continue);
        }

        var unread = Unread(issues, profileId).OrderBy(i => i.IsCollected).ThenBy(i => i.ReadingOrder);
        var after = last == null
            ? null
            : await UpNextAsync(unread.Where(i => i.ReadingOrder > last.ReadingOrder && i.IsCollected == last.IsCollected), ComicUpNextKind.Next);
        return after
            ?? await UpNextAsync(unread.Where(i => !i.IsCollected), last == null ? ComicUpNextKind.Start : ComicUpNextKind.Next)
            ?? await UpNextAsync(issues.OrderBy(i => i.IsCollected).ThenBy(i => i.ReadingOrder), last == null ? ComicUpNextKind.Start : ComicUpNextKind.ReadAgain);

        async Task<ComicUpNextVM?> UpNextAsync(IQueryable<ComicIssue> wanted, ComicUpNextKind kind) =>
            await wanted.Select(IssueItem(profileId)).FirstOrDefaultAsync(cancellationToken) is { } issue ? new ComicUpNextVM { Kind = kind, Issue = issue } : null;
    }

    private async Task<List<ComicPersonVM>> GetPeopleAsync(IQueryable<ComicIssue> issues, CancellationToken cancellationToken)
    {
        var rows = await issues
            .SelectMany(i => i.Cast, (i, c) => new { i.ComicSeriesId, c.ActorId, c.Actor.Name, c.Actor.ProfileImageUrl, c.Roles })
            .GroupBy(r => new { r.ActorId, r.Name, r.ProfileImageUrl, r.Roles, r.ComicSeriesId })
            .Select(g => new { g.Key.ActorId, g.Key.Name, g.Key.ProfileImageUrl, g.Key.Roles, g.Key.ComicSeriesId, Issues = g.Count() })
            .ToListAsync(cancellationToken);
        return rows
            .GroupBy(r => r.ActorId)
            .Select(g =>
            {
                var roles = g.Aggregate(MediaCastRole.None, (known, r) => known | r.Roles);
                return new ComicPersonVM
                {
                    Id = g.Key,
                    Name = g.First().Name,
                    ImageUrl = g.First().ProfileImageUrl,
                    Roles = Crafts.Where(c => (roles & c.Role) != 0).Select(c => c.Name).ToList(),
                    Issues = g.Sum(r => r.Issues),
                    Series = g.Select(r => r.ComicSeriesId).Distinct().Count()
                };
            })
            .OrderBy(p => p.Roles.Count == 0 ? Crafts.Length : Array.FindIndex(Crafts, c => c.Name == p.Roles[0]))
            .ThenByDescending(p => p.Issues)
            .ThenBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private Task<List<ComicTopicVM>> GetTopicsAsync(IQueryable<ComicIssue> issues, int limit, CancellationToken cancellationToken) =>
        TopicCounts(issues).OrderByDescending(t => t.Issues).ThenBy(t => t.Name).Take(limit).ToListAsync(cancellationToken);

    private async Task AddCoversAsync(List<ComicTopicVM> topics, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        var bare = topics.Where(t => t.ImageUrl == null).ToDictionary(t => t.Id);
        if (bare.Count == 0) return;

        var wanted = bare.Keys.ToList();
        var links = await Issues(access)
            .Where(i => i.PosterUrl != null)
            .SelectMany(i => i.Topics, (i, l) => new { TopicId = l.ComicTopicId, l.Position, i.Id, Url = i.PosterUrl ?? string.Empty, i.ReleaseDate, i.ReadingOrder })
            .Where(l => wanted.Contains(l.TopicId))
            .ToListAsync(cancellationToken);
        var choices = links
            .GroupBy(l => l.TopicId)
            .SelectMany(g => (bare[g.Key].Kind == ComicTopicKind.StoryArc
                    ? g.OrderBy(l => l.Position == null).ThenBy(l => l.Position).ThenBy(l => l.ReleaseDate == null).ThenBy(l => l.ReleaseDate).ThenBy(l => l.ReadingOrder)
                    : g.OrderBy(l => Shuffled(g.Key, l.Id)))
                .Take(CoversToChooseFrom)
                .Select(l => new CoverChoice(g.Key, l.Id, l.Url)));
        var covers = await VisibleAsync(choices.ToList(), profileId, cancellationToken);
        foreach (var topic in bare.Values) topic.ImageUrl = CoverCollageAddress.For(covers[topic.Id]);
    }

    private async Task AddCoversAsync(List<ComicPersonVM> people, Guid? profileId, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        var bare = people.Where(p => p.ImageUrl == null).ToDictionary(p => p.Id);
        if (bare.Count == 0) return;

        var wanted = bare.Keys.ToList();
        var links = await Issues(access)
            .Where(i => i.PosterUrl != null)
            .SelectMany(i => i.Cast, (i, c) => new { c.ActorId, c.Roles, i.Id, Url = i.PosterUrl ?? string.Empty })
            .Where(l => wanted.Contains(l.ActorId))
            .ToListAsync(cancellationToken);
        var choices = links
            .GroupBy(l => l.ActorId)
            .SelectMany(g => g
                .OrderBy(l => (l.Roles & MediaCastRole.CoverArtist) == 0)
                .ThenBy(l => Shuffled(g.Key, l.Id))
                .Take(CoversToChooseFrom)
                .Select(l => new CoverChoice(g.Key, l.Id, l.Url)));
        var covers = await VisibleAsync(choices.ToList(), profileId, cancellationToken);
        foreach (var person in bare.Values) person.ImageUrl = covers[person.Id].FirstOrDefault()?.Url;
    }

    private async Task<ILookup<Guid, CollageCover>> VisibleAsync(List<CoverChoice> choices, Guid? profileId, CancellationToken cancellationToken)
    {
        var hidden = await spoilers.FindHiddenAsync(profileId, choices.Select(c => c.IssueId).Distinct().ToList(), cancellationToken);
        return choices.Where(c => !hidden.Contains(c.IssueId)).ToLookup(c => c.OwnerId, c => new CollageCover(c.IssueId, c.Url));
    }

    private static ulong Shuffled(Guid owner, Guid issue)
    {
        Span<byte> bytes = stackalloc byte[32];
        issue.TryWriteBytes(bytes);
        owner.TryWriteBytes(bytes[16..]);
        var hash = 14695981039346656037UL;
        foreach (var part in bytes) hash = unchecked((hash ^ part) * 1099511628211UL);
        return hash;
    }

    private sealed record CoverChoice(Guid OwnerId, Guid IssueId, string Url);

    private IQueryable<ComicTopicVM> TopicCounts(IQueryable<ComicIssue> issues) =>
        issues
            .SelectMany(i => i.Topics, (i, l) => new { l.ComicTopicId, i.ComicSeriesId })
            .GroupBy(l => l.ComicTopicId)
            .Select(g => new { TopicId = g.Key, Issues = g.Count(), Series = g.Select(l => l.ComicSeriesId).Distinct().Count() })
            .Join(context.ComicTopics.AsNoTracking(), g => g.TopicId, t => t.Id, (g, t) => new ComicTopicVM
            {
                Id = t.Id,
                Kind = t.Kind,
                Name = t.Name,
                ImageUrl = t.ImageUrl,
                Issues = g.Issues,
                Series = g.Series
            });

    private IOrderedQueryable<ComicSeries> Sorted(IQueryable<ComicSeries> series, ComicSeriesQuery query, Guid? profileId)
    {
        var down = query.Descending;
        var ordered = query.Sort switch
        {
            ComicSeriesSort.StartYear => By(series.OrderBy(s => s.StartYear == null), s => s.StartYear, down),
            ComicSeriesSort.RecentlyAdded => By(series, s => s.LastContentAddedAt ?? s.AddedAt, !down),
            ComicSeriesSort.RecentlyRead => By(series, s => context.ComicIssues
                .Where(i => i.ComicSeriesId == s.Id)
                .SelectMany(i => context.UserReadingStates.Where(r => r.ProfileId == profileId && r.MediaItemId == i.Id))
                .Max(r => r.LastReadAt) ?? DateTime.MinValue, !down),
            _ => By(series, s => s.SortTitle ?? s.Title, down)
        };
        return ordered.ThenBy(s => s.SortTitle ?? s.Title).ThenBy(s => s.Id);
    }

    private static IOrderedQueryable<ComicSeries> By<TKey>(IQueryable<ComicSeries> series, Expression<Func<ComicSeries, TKey>> key, bool descending) =>
        descending ? series.OrderByDescending(key) : series.OrderBy(key);

    private static IOrderedQueryable<ComicSeries> By<TKey>(IOrderedQueryable<ComicSeries> series, Expression<Func<ComicSeries, TKey>> key, bool descending) =>
        descending ? series.ThenByDescending(key) : series.ThenBy(key);

    private Expression<Func<ComicSeries, ComicSeriesListItemVM>> SeriesItem(Guid? profileId, IQueryable<ComicIssue> issues) => s => new ComicSeriesListItemVM
    {
        Id = s.Id,
        LibraryId = s.LibraryId,
        Title = s.Title,
        CoverUrl = s.PosterUrl ?? DrawnCoverAddress.For(s.Id, s.Title),
        StartYear = s.StartYear,
        Publisher = s.Publisher,
        Issues = issues.Count(i => i.ComicSeriesId == s.Id && !i.IsCollected),
        CollectedEditions = issues.Count(i => i.ComicSeriesId == s.Id && i.IsCollected),
        Unread = issues.Count(i => i.ComicSeriesId == s.Id && !i.IsCollected && !context.UserReadingStates.Any(r => r.ProfileId == profileId && r.MediaItemId == i.Id && r.IsFinished)),
        AddedAt = s.AddedAt,
        LastReadAt = context.ComicIssues
            .Where(i => i.ComicSeriesId == s.Id)
            .SelectMany(i => context.UserReadingStates.Where(r => r.ProfileId == profileId && r.MediaItemId == i.Id))
            .Max(r => r.LastReadAt)
    };

    private Expression<Func<ComicIssue, ComicIssueListItemVM>> IssueItem(Guid? profileId) => i => new ComicIssueListItemVM
    {
        Id = i.Id,
        LibraryId = i.LibraryId,
        SeriesId = i.ComicSeriesId,
        SeriesTitle = i.ComicSeries.Title,
        RunId = i.ComicRunId,
        Kind = i.Kind,
        IsCollected = i.IsCollected,
        Title = i.Title,
        Number = i.Number,
        NumberEnd = i.NumberEnd,
        VolumeNumber = i.VolumeNumber,
        VolumeNumberEnd = i.VolumeNumberEnd,
        StoryTitle = i.StoryTitle,
        CoverUrl = i.PosterUrl ?? DrawnCoverAddress.For(i.Id, i.Title),
        ReleaseDate = i.ReleaseDate,
        ReadingOrder = i.ReadingOrder,
        PageCount = i.PageCount ?? 0,
        PageIndex = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == i.Id).Select(s => s.PageIndex).FirstOrDefault() ?? 0,
        Progress = context.UserReadingStates.Where(s => s.ProfileId == profileId && s.MediaItemId == i.Id).Select(s => s.Progress).FirstOrDefault(),
        IsFinished = context.UserReadingStates.Any(s => s.ProfileId == profileId && s.MediaItemId == i.Id && s.IsFinished),
        AddedAt = i.AddedAt
    };
}
