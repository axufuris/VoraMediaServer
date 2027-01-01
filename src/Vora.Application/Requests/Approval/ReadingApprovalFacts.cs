using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Requests.Approval;

public sealed record ReadingAsk(string ExternalId, string Type, Guid? UserId = null, Guid? ProfileId = null);

public sealed record ReadingFacts(int RequestsThisWeek, string? SeriesBeingRead = null, string? AuthorOnShelf = null, string? ComicOnShelf = null);

public sealed record SeriesOnShelf(string Name, string? Authors, decimal? LastPosition);

public interface IReadingApprovalRepository
{
    Task<int> CountTitlesRequestedAsync(Guid userId, DateTime since, string exceptExternalId, CancellationToken cancellationToken = default);
    Task<List<string>> GetAuthorsAsync(string nameWord, CancellationToken cancellationToken = default);
    Task<string?> GetComicSeriesNameAsync(string seriesKey, CancellationToken cancellationToken = default);
    Task<List<SeriesOnShelf>> GetSeriesBeingReadAsync(Guid profileId, CancellationToken cancellationToken = default);
}

public interface IReadingApprovalFacts
{
    Task<ReadingFacts> GatherAsync(RequestApprovalRules rules, ReadingAsk ask, CancellationToken cancellationToken = default);
}

public sealed class ReadingApprovalFacts(
    IReadingApprovalRepository shelf,
    IRequestRepository requests,
    IServiceProvider services,
    ILogger<ReadingApprovalFacts> logger) : IReadingApprovalFacts
{
    private static readonly TimeSpan Week = TimeSpan.FromDays(7);

    public async Task<ReadingFacts> GatherAsync(RequestApprovalRules rules, ReadingAsk ask, CancellationToken cancellationToken = default)
    {
        var others = rules.MaxReadingRequestsPerWeek.Enabled && ask.UserId is { } userId
            ? await shelf.CountTitlesRequestedAsync(userId, DateTime.UtcNow - Week, ask.ExternalId, cancellationToken)
            : 0;
        var facts = new ReadingFacts(others + 1);

        var isBook = RequestTypes.IsBook(ask.Type);
        if (rules.SendsEvery(ask.Type) || !(isBook ? rules.ApproveNextInSeries || rules.ApproveKnownAuthors : rules.ApproveKnownComics)) return facts;
        if (await LookUpAsync(ask, cancellationToken) is not { } title) return facts;
        if (!isBook) return facts with { ComicOnShelf = BookNames.TitleKey(title.Title) is { Length: > 0 } key ? await shelf.GetComicSeriesNameAsync(key, cancellationToken) : null };

        return facts with
        {
            SeriesBeingRead = rules.ApproveNextInSeries && ask.ProfileId is { } profileId ? await SeriesAsync(title, profileId, cancellationToken) : null,
            AuthorOnShelf = rules.ApproveKnownAuthors ? await AuthorAsync(title, cancellationToken) : null
        };
    }

    private async Task<RequestTitle?> LookUpAsync(ReadingAsk ask, CancellationToken cancellationToken)
    {
        if (RequestTypes.ServersFor(await requests.GetAllServersAsync(), ask.Type).FirstOrDefault(known => known.IsDefault) is not { } server) return null;
        if (services.GetServices<IVoraPlugin>().OfType<IReadingRequestProvider>().FirstOrDefault(known => known.Id == server.ProviderId) is not { } plugin) return null;

        var id = RequestTypes.IsBook(ask.Type) ? ask.ExternalId : ComicIssueRequest.Read(ask.ExternalId).RunId;
        var connection = RequestServerConnection.To(server.Hostname, server.Port, server.UseSsl, server.UrlBase, server.ApiKey);
        var answer = await plugin.FindTitlesAsync(connection, RequestTypes.LookUpTerm(ask.Type, id), cancellationToken);
        if (answer.Value == null) logger.LogWarning("Couldn't read the details of a requested title from {Server}: {Reason}", server.Name, answer.Message);
        return answer.Value?.FirstOrDefault(title => string.Equals(title.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    private async Task<string?> SeriesAsync(RequestTitle title, Guid profileId, CancellationToken cancellationToken)
    {
        var places = title.Series.Where(place => place.Position != null && BookNames.TitleKey(place.Name).Length > 0).ToList();
        if (places.Count == 0) return null;

        var authors = Keys(title.Creator);
        var reading = await shelf.GetSeriesBeingReadAsync(profileId, cancellationToken);
        return reading.FirstOrDefault(series => Keys(series.Authors).Overlaps(authors)
            && places.Exists(place => BookNames.TitleKey(place.Name) == BookNames.TitleKey(series.Name) && place.Position <= series.LastPosition + 1))?.Name;
    }

    private async Task<string?> AuthorAsync(RequestTitle title, CancellationToken cancellationToken)
    {
        foreach (var author in BookNames.SplitPeople(title.Creator))
        {
            if (LongestWord(author) is not { } word) continue;
            var key = BookNames.Key(author);
            if ((await shelf.GetAuthorsAsync(word, cancellationToken)).Any(authors => Keys(authors).Contains(key))) return author;
        }
        return null;
    }

    private static HashSet<string> Keys(string? people) =>
        BookNames.SplitPeople(people).Select(BookNames.Key).Where(key => key.Length > 0).ToHashSet(StringComparer.Ordinal);

    private static string? LongestWord(string name) => name
        .Split([' ', '.', ',', '-', '\''], StringSplitOptions.RemoveEmptyEntries)
        .OrderByDescending(word => word.Length)
        .FirstOrDefault();
}
