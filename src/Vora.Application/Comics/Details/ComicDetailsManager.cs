using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books.Details;
using Vora.Application.Books.Files;
using Vora.Application.Books.Scanning;
using Vora.Application.Comics.Names;
using Vora.Application.Comics.Scanning;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Libraries;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Net;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using IssueQuery = Vora.Plugins.Dtos.ComicIssueQuery;
using SeriesQuery = Vora.Plugins.Dtos.ComicSeriesQuery;

namespace Vora.Application.Comics.Details;

public sealed record ComicLookup(CatalogLookupOutcome Outcome, Guid LibraryId = default);

public interface IComicDetailsManager
{
    Task<List<Guid>> GetLibrariesWithWorkAsync(CancellationToken cancellationToken = default);
    Task<bool> HasWorkAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task LookUpLibraryAsync(Guid libraryId, DateTime? refreshedBefore, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<ComicMatchesVM?> SearchAsync(Guid runId, string? name, int? year, CancellationToken cancellationToken = default);
    Task<ComicLookup> ChooseAsync(Guid runId, string providerId, string externalId, CancellationToken cancellationToken = default);
    Task<Guid?> AskAgainAsync(Guid seriesId, CancellationToken cancellationToken = default);
}

public sealed class ComicDetailsManager(
    ILibraryRepository libraries,
    IComicDetailsRepository comics,
    IComicScanRepository series,
    IEnumerable<IComicMetadataProvider> providers,
    ICatalogRetries retries,
    IClientNotifier notifier,
    ISafeImageDownloader images,
    IBookCoverStore pictures,
    IReadingRulesHistory rules,
    ILogger<ComicDetailsManager> logger) : IComicDetailsManager
{
    private const int PicturesBetweenUpdates = 25;
    private const int IssuesAtATime = 200;
    private static readonly DateTime Beginning = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    private sealed class Run(List<IComicMetadataProvider> asked, DateTime askAgainBefore, DateTime refreshedBefore)
    {
        public List<IComicMetadataProvider> Asked { get; } = asked;
        public DateTime? RetryAt { get; private set; }

        public bool IsDue(KnownCatalogLink? link) =>
            link == null || link.CheckedAt < refreshedBefore || (link.ExternalId == null && link.CheckedAt < askAgainBefore);

        public void Leave<T>(IComicMetadataProvider provider, CatalogAnswer<T> answer) where T : class
        {
            if (!answer.IsOneFailure) Asked.Remove(provider);
            var until = answer.RetryAtUtc ?? DateTime.UtcNow + CatalogTimes.WaitWithoutATime;
            RetryAt = RetryAt < until ? RetryAt : until;
        }
    }

    private static LogSubject About(ComicRunToLookUp run) => new() { LibraryId = run.LibraryId, Item = run.SeriesTitle, ItemId = run.SeriesId, Job = ReadingJobs.Details };

    public async Task<List<Guid>> GetLibrariesWithWorkAsync(CancellationToken cancellationToken = default)
    {
        var waiting = new List<Guid>();
        foreach (var libraryId in await comics.GetLibrariesAsync(cancellationToken))
        {
            if (await HasWorkAsync(libraryId, cancellationToken)) waiting.Add(libraryId);
        }
        return waiting;
    }

    public async Task<bool> HasWorkAsync(Guid libraryId, CancellationToken cancellationToken = default)
    {
        var asked = await GetProvidersAsync(libraryId, cancellationToken);
        if (asked.Count == 0) return false;

        var askAgainBefore = DateTime.UtcNow - CatalogTimes.AskAgainAfter;
        if ((await comics.GetDueRunsAsync(libraryId, Ids(asked), askAgainBefore, Beginning, cancellationToken)).Count > 0) return true;

        var pictured = Ids(asked.Where(p => p.PicturesPerRequest > 0));
        if (pictured.Count == 0) return false;
        if (await comics.HasPicturesToFindAsync(libraryId, pictured, askAgainBefore, cancellationToken)) return true;

        var namesKeptSince = await rules.InUseSinceAsync(ReadingRules.Pictures);
        foreach (var providerId in pictured)
        {
            if (await comics.HasIssuesToAskAsync(libraryId, providerId, namesKeptSince, cancellationToken)) return true;
        }
        return false;
    }

    public async Task LookUpLibraryAsync(Guid libraryId, DateTime? refreshedBefore, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        using var inLibrary = logger.BeginScope(new LogSubject { LibraryId = libraryId, Job = ReadingJobs.Details });
        var asked = await GetProvidersAsync(libraryId, cancellationToken);
        if (asked.Count == 0) return;

        var namesKeptSince = await rules.InUseSinceAsync(ReadingRules.Pictures);
        var askAgainBefore = DateTime.UtcNow - CatalogTimes.AskAgainAfter;
        var run = new Run(asked, askAgainBefore, refreshedBefore ?? Beginning);
        var due = await comics.GetDueRunsAsync(libraryId, Ids(asked), askAgainBefore, refreshedBefore ?? Beginning, cancellationToken);
        int done = 0, found = 0;
        foreach (var id in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (run.Asked.Count == 0) break;
            var label = $"Looking up series ({++done}/{due.Count})";
            progress.Report(label);
            if (await comics.GetRunAsync(id, cancellationToken) is not { } comic) continue;
            using var inSeries = logger.BeginScope(About(comic));

            if (!await LookUpRunAsync(comic, run, label, progress, cancellationToken)) continue;
            found++;
            await series.RefreshSeriesAsync(comic.SeriesId, cancellationToken);
            await notifier.NotifyLibraryUpdatedAsync(libraryId);
        }

        var shown = await LookUpPicturesAsync(libraryId, run, refreshedBefore > askAgainBefore ? refreshedBefore.Value : askAgainBefore, namesKeptSince, progress, cancellationToken);
        if (run.RetryAt is { } wait) retries.Wait(libraryId, wait);
        logger.LogInformation("Looked up {Asked} of {Due} comic runs in library {LibraryId}; found details for {Found} and {Pictures} pictures.", done, due.Count, libraryId, found, shown);
    }

    private async Task<int> LookUpPicturesAsync(Guid libraryId, Run run, DateTime askAgainBefore, DateTime namesKeptSince, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        int found = 0, announced = 0;
        foreach (var provider in run.Asked.Where(p => p.PicturesPerRequest > 0).ToList())
        {
            await AskForNamesAsync(libraryId, provider, run, namesKeptSince, progress, cancellationToken);
            var wanted = await comics.GetPicturesToFindAsync(libraryId, provider.Id, askAgainBefore, cancellationToken);
            var done = 0;
            foreach (var batch in wanted.GroupBy(picture => picture.Kind).SelectMany(kind => kind.Chunk(provider.PicturesPerRequest)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress.Report($"Looking up pictures ({done += batch.Length}/{wanted.Count})");
                var answer = await provider.GetPicturesAsync(batch[0].Kind, batch.Select(picture => picture.ExternalId).ToList(), cancellationToken);
                if (answer.Status == CatalogStatus.Unavailable)
                {
                    run.Leave(provider, answer);
                    break;
                }
                foreach (var picture in batch)
                {
                    var match = answer.Value?.FirstOrDefault(given => given.ProviderId == picture.ExternalId);
                    if (match == null && answer.Value != null) continue;
                    var saved = await DownloadAsync(match?.ImageUrl, picture.Name, cancellationToken);
                    await comics.SavePictureAsync(picture.LinkId, saved, match?.PageUrl, cancellationToken);
                    if (saved != null) found++;
                }
                if (found - announced < PicturesBetweenUpdates) continue;
                announced = found;
                await notifier.NotifyLibraryUpdatedAsync(libraryId);
            }
        }
        if (found > announced) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        return found;
    }

    private async Task AskForNamesAsync(Guid libraryId, IComicMetadataProvider provider, Run run, DateTime namesKeptSince, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        var done = 0;
        while (await comics.GetIssuesToAskAsync(libraryId, provider.Id, namesKeptSince, IssuesAtATime, cancellationToken) is { Count: > 0 } issues)
        {
            var asked = new HashSet<Guid>();
            foreach (var issue in issues.Where(issue => !asked.IsSupersetOf(issue.Unnamed)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress.Report($"Looking up who is in the comics ({++done})");
                var answer = await provider.FindIssueAsync(new IssueQuery { ProviderId = issue.ExternalId, ComicVineId = issue.ComicVineId }, cancellationToken);
                if (answer.Status == CatalogStatus.Unavailable)
                {
                    run.Leave(provider, answer);
                    return;
                }
                await comics.SaveReferencesAsync(issue.Id, provider.Id, answer.Value, cancellationToken);
                asked.UnionWith(issue.Unnamed);
            }
        }
    }

    private async Task<string?> DownloadAsync(string? url, string name, CancellationToken cancellationToken)
    {
        if (url == null) return null;
        try
        {
            var picture = BookImage.Read(await images.DownloadAsync(url, cancellationToken));
            return pictures.Save(picture.Content, picture.Extension, name);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or BookFileException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not fetch the picture of {Name}: {Reason}", name, ex.Message);
            return null;
        }
    }

    public async Task<ComicMatchesVM?> SearchAsync(Guid runId, string? name, int? year, CancellationToken cancellationToken = default)
    {
        if (await comics.GetRunAsync(runId, cancellationToken) is not { } run) return null;
        using var inSeries = logger.BeginScope(About(run));

        var query = new SeriesQuery { Name = string.IsNullOrWhiteSpace(name) ? run.SeriesTitle : name.Trim(), YearBegan = string.IsNullOrWhiteSpace(name) ? year ?? run.StartYear : year };
        var answers = await Task.WhenAll((await GetProvidersAsync(run.LibraryId, cancellationToken)).Select(async provider =>
            (Provider: provider, Answer: await provider.SearchSeriesAsync(query, cancellationToken))));
        return new ComicMatchesVM
        {
            Name = query.Name,
            Year = query.YearBegan,
            Unavailable = answers.Where(a => a.Answer.Status == CatalogStatus.Unavailable).Select(a => a.Provider.Name).ToList(),
            Matches = answers.SelectMany(a => (a.Answer.Value ?? []).Select(match => new ComicMatchVM
            {
                ProviderId = a.Provider.Id,
                ProviderName = a.Provider.Name,
                ExternalId = match.ProviderId,
                Name = match.Name,
                StartYear = match.YearBegan,
                Publisher = match.Publisher,
                SeriesType = match.SeriesType,
                Issues = match.IssueCount,
                CoverUrl = match.CoverUrl
            })).ToList()
        };
    }

    public async Task<ComicLookup> ChooseAsync(Guid runId, string providerId, string externalId, CancellationToken cancellationToken = default)
    {
        if (await comics.GetRunAsync(runId, cancellationToken) is not { } run) return new ComicLookup(CatalogLookupOutcome.NotInLibrary);
        using var inSeries = logger.BeginScope(About(run));
        if ((await GetProvidersAsync(run.LibraryId, cancellationToken)).FirstOrDefault(p => p.Id == providerId) is not { } provider) return new ComicLookup(CatalogLookupOutcome.NoMatch, run.LibraryId);

        var answer = await provider.FindSeriesAsync(new SeriesQuery { ProviderId = externalId }, cancellationToken);
        if (answer.Status == CatalogStatus.Unavailable) return new ComicLookup(CatalogLookupOutcome.Unavailable, run.LibraryId);
        if (answer.Value is not { } match) return new ComicLookup(CatalogLookupOutcome.NoMatch, run.LibraryId);

        await comics.SaveSeriesAsync(runId, provider.Id, match, isChosen: true, cancellationToken);
        await series.RefreshSeriesAsync(run.SeriesId, cancellationToken);
        await notifier.NotifyLibraryUpdatedAsync(run.LibraryId);
        return new ComicLookup(CatalogLookupOutcome.Done, run.LibraryId);
    }

    public Task<Guid?> AskAgainAsync(Guid seriesId, CancellationToken cancellationToken = default) => comics.AskAgainAsync(seriesId, cancellationToken);

    private async Task<bool> LookUpRunAsync(ComicRunToLookUp comic, Run run, string label, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        foreach (var provider in run.Asked.OrderByDescending(p => comic.Links.Any(l => l.ProviderId == p.Id && l.ExternalId != null)).ToList())
        {
            var link = comic.Links.FirstOrDefault(l => l.ProviderId == provider.Id);
            var (seriesId, foundSeries) = (link?.ExternalId, false);
            if (run.IsDue(link))
            {
                var answer = await FindSeriesAsync(provider, comic, link, cancellationToken);
                if (answer.Status == CatalogStatus.Unavailable)
                {
                    run.Leave(provider, answer);
                    if (seriesId != null) return false;
                    continue;
                }
                await comics.SaveSeriesAsync(comic.Id, provider.Id, answer.Value, isChosen: false, cancellationToken);
                (seriesId, foundSeries) = (answer.Value?.ProviderId, answer.Value != null);
            }
            if (seriesId != null) return await LookUpIssuesAsync(comic, provider, seriesId, run, label, progress, cancellationToken) || foundSeries;
        }
        return false;
    }

    private async Task<bool> LookUpIssuesAsync(ComicRunToLookUp comic, IComicMetadataProvider provider, string seriesId, Run run, string label, ITaskProgressReporter progress, CancellationToken cancellationToken)
    {
        var due = comic.Issues.Where(issue => run.IsDue(issue.Links.FirstOrDefault(l => l.ProviderId == provider.Id))).ToList();
        if (due.Count == 0) return false;

        var listed = await provider.GetSeriesIssuesAsync(seriesId, cancellationToken);
        if (listed.Status == CatalogStatus.Unavailable)
        {
            run.Leave(provider, listed);
            return false;
        }

        var byNumber = (listed.Value ?? []).ToLookup(issue => Unit(issue.Number));
        int done = 0, found = 0;
        foreach (var issue in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress.Report($"{label}, issue {++done} of {due.Count}");
            var named = byNumber[Unit(issue.Number)].Take(2).ToList();
            if (named.Count != 1)
            {
                await comics.SaveIssueAsync(issue.Id, provider.Id, null, cancellationToken);
                continue;
            }

            var answer = await provider.FindIssueAsync(new IssueQuery { ProviderId = named[0].ProviderId }, cancellationToken);
            if (answer.Status == CatalogStatus.Unavailable)
            {
                run.Leave(provider, answer);
                break;
            }
            await comics.SaveIssueAsync(issue.Id, provider.Id, answer.Value, cancellationToken);
            if (answer.Value != null) found++;
        }
        return found > 0;
    }

    private static async Task<CatalogAnswer<ComicSeriesMetadata>> FindSeriesAsync(IComicMetadataProvider provider, ComicRunToLookUp comic, KnownCatalogLink? link, CancellationToken cancellationToken)
    {
        if (link?.ExternalId is { } known) return await provider.FindSeriesAsync(new SeriesQuery { ProviderId = known }, cancellationToken);

        if (comic.ComicVineId == null && comic.Issues.FirstOrDefault(i => i.ComicVineId != null) is { } tagged)
        {
            var issue = await provider.FindIssueAsync(new IssueQuery { ComicVineId = tagged.ComicVineId }, cancellationToken);
            if (issue.Status == CatalogStatus.Unavailable) return CatalogAnswer<ComicSeriesMetadata>.Unavailable(issue.Problem, issue.RetryAtUtc);
            if (issue.Value is { SeriesProviderId: { } seriesId } && Unit(issue.Value.Number) == Unit(tagged.Number)) return await provider.FindSeriesAsync(new SeriesQuery { ProviderId = seriesId }, cancellationToken);
        }

        return await provider.FindSeriesAsync(new SeriesQuery
        {
            ComicVineId = comic.ComicVineId,
            Name = comic.SeriesTitle,
            YearBegan = comic.StartYear,
            Volume = comic.VolumeNumber,
            Publisher = comic.Publisher,
            IsCollectedEdition = comic.IsCollectedEdition
        }, cancellationToken);
    }

    private async Task<List<IComicMetadataProvider>> GetProvidersAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        if (await libraries.GetProjectedByIdAsync(libraryId, l => (LibraryType?)l.Type) != LibraryType.Comic) return [];

        var able = new List<IComicMetadataProvider>();
        foreach (var provider in providers.OrderByDescending(p => p.Id, StringComparer.Ordinal))
        {
            if (await provider.IsConfiguredAsync(cancellationToken)) able.Add(provider);
        }
        return able;
    }

    private static List<string> Ids(IEnumerable<IComicMetadataProvider> asked) => asked.Select(p => p.Id).ToList();

    private static string Unit(string? number) => ComicFileNames.CleanIssue(number?.Trim().TrimStart('#')) ?? string.Empty;
}
