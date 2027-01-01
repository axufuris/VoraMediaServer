using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Books;
using Vora.Application.Comics.Details;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Requests;

public sealed record ComicRunToComplete(Guid Id, string SeriesTitle, string? ComicVineId, int? Year, IReadOnlyList<ComicIssueNumbers> Issues);

public sealed record ListedComicIssue(string Number, string? Title, DateOnly? Date, string? CoverUrl, bool IsOnServer, bool IsWanted);

public sealed record ComicIssueListing(string? RunId, IReadOnlyList<ListedComicIssue> Issues, string? Message = null)
{
    public static ComicIssueListing Nothing(string? message = null) => new(null, [], message);
}

public interface IComicIssueListings
{
    Task<ComicIssueListing> GetAsync(ComicRunToComplete run, IReadingRequestProvider plugin, RequestServerConnection server, CancellationToken cancellationToken = default);
}

public sealed class ComicIssueListings(
    IComicDetailsRepository comics,
    IEnumerable<IComicMetadataProvider> catalogs,
    IMemoryCache cache) : IComicIssueListings
{
    private static readonly TimeSpan KeepListing = TimeSpan.FromHours(12);
    private static readonly TimeSpan KeepRunId = TimeSpan.FromDays(1);
    private static readonly TimeSpan KeepNoRunId = TimeSpan.FromHours(1);

    public async Task<ComicIssueListing> GetAsync(ComicRunToComplete run, IReadingRequestProvider plugin, RequestServerConnection server, CancellationToken cancellationToken = default)
    {
        var runId = run.ComicVineId;
        if (runId == null)
        {
            var (found, message) = await FindRunIdAsync(run, plugin, server, cancellationToken);
            if (found == null) return ComicIssueListing.Nothing(message);
            runId = found;
        }

        var held = await plugin.GetIssuesAsync(server, runId, cancellationToken);
        if (held.Value != null)
            return new ComicIssueListing(runId, held.Value.Select(issue => new ListedComicIssue(issue.Number, issue.Title, issue.Date, null, issue.IsOnServer, issue.IsWanted)).ToList());
        if (held.Problem != RequestProblem.NotFound) return ComicIssueListing.Nothing(held.Message);
        return new ComicIssueListing(runId, await FromCatalogsAsync(run.Id, cancellationToken));
    }

    private async Task<(string? RunId, string? Message)> FindRunIdAsync(ComicRunToComplete run, IReadingRequestProvider plugin, RequestServerConnection server, CancellationToken cancellationToken)
    {
        var name = BookNames.TitleKey(run.SeriesTitle);
        if (run.Year == null || name.Length == 0) return (null, null);
        var key = $"comic-run-id:{plugin.Id}:{server.BaseUrl}:{name}:{run.Year}";
        if (cache.TryGetValue(key, out string? known)) return (known, null);

        var answer = await plugin.FindTitlesAsync(server, run.SeriesTitle, cancellationToken);
        if (answer.Value == null) return (null, answer.Message);
        var same = answer.Value.Where(title => title.Year == run.Year && BookNames.TitleKey(title.Title) == name).Select(title => title.Id).Distinct().ToList();
        var found = same.Count == 1 ? same[0] : null;
        cache.Set(key, found, found == null ? KeepNoRunId : KeepRunId);
        return (found, null);
    }

    private async Task<IReadOnlyList<ListedComicIssue>> FromCatalogsAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (await comics.GetRunAsync(runId, cancellationToken) is not { } run) return [];
        foreach (var catalog in catalogs)
        {
            if (run.Links.FirstOrDefault(link => link.ProviderId == catalog.Id)?.ExternalId is not { } seriesId || !await catalog.IsConfiguredAsync(cancellationToken)) continue;
            var key = $"comic-issues:{catalog.Id}:{seriesId}";
            if (cache.TryGetValue(key, out IReadOnlyList<ListedComicIssue>? known) && known != null) return known;

            var answer = await catalog.GetSeriesIssuesAsync(seriesId, cancellationToken);
            if (answer.Value is not { Count: > 0 } listed) continue;
            IReadOnlyList<ListedComicIssue> issues = listed.Select(issue => new ListedComicIssue(issue.Number, issue.Title, issue.StoreDate ?? issue.CoverDate, issue.CoverUrl, false, false)).ToList();
            return cache.Set(key, issues, KeepListing);
        }
        return [];
    }
}
