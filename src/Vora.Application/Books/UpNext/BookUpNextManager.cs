using Microsoft.Extensions.Logging;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Books.UpNext;

public interface IBookUpNextManager
{
    Task<BookUpNextVM?> GetAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class BookUpNextManager(
    IBookUpNextRepository shelf,
    IBookRepository books,
    IEnumerable<IBookSeriesProvider> providers,
    ISystemSettingsRepository settings,
    BookSeriesCache cache,
    ILogger<BookUpNextManager> logger) : IBookUpNextManager
{
    public static readonly TimeSpan LongestWait = TimeSpan.FromSeconds(15);

    public async Task<BookUpNextVM?> GetAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await shelf.GetPlaceAsync(bookId, access, cancellationToken) is not { } place) return null;
        if (place is not { SeriesId: { } seriesId, SeriesName: { } seriesName, Position: { } position }) return new BookUpNextVM();

        if (await shelf.FindNextInSeriesAsync(place, profileId, access, cancellationToken) is { } nextId)
        {
            return new BookUpNextVM
            {
                Kind = BookUpNextKind.NextBook,
                Book = await ReadAsync(nextId, profileId, access, cancellationToken),
                SeriesId = seriesId,
                SeriesName = seriesName
            };
        }

        var authors = BookNames.SplitPeople(place.Authors);
        if (authors.Count == 0 || await FindFactsAsync(seriesName, authors[0], cancellationToken) is not var (facts, credit) || facts.Next is not { } next) return new BookUpNextVM();

        var keys = new[] { next.Name }.Concat(next.OtherNames).SelectMany(name => authors.Select(author => BookNames.SeriesKey(name, author))).Distinct().ToList();
        var known = await shelf.FindSeriesAsync(keys, place.Format, profileId, access, cancellationToken);
        if (known is { FirstUnreadBookId: null } || known == null && access.LimitsAnyTitle()) return new BookUpNextVM();

        return new BookUpNextVM
        {
            Kind = BookUpNextKind.NextSeries,
            Book = known?.FirstUnreadBookId is { } firstId ? await ReadAsync(firstId, profileId, access, cancellationToken) : null,
            SeriesId = known?.Id,
            SeriesName = known?.Name ?? next.Name,
            HasMissingBooks = facts.Books > position,
            PageUrl = next.PageUrl,
            Credit = credit == null ? null : new CatalogCreditVM { Text = credit.Text, Url = credit.Url }
        };
    }

    private async Task<BookListItemVM?> ReadAsync(Guid bookId, Guid profileId, MediaAccessFilter access, CancellationToken cancellationToken) =>
        (await books.GetItemsAsync([bookId], profileId, access, cancellationToken)).FirstOrDefault();

    private async Task<(BookSeriesFacts Facts, CatalogCredit? Credit)?> FindFactsAsync(string name, string author, CancellationToken cancellationToken)
    {
        var key = BookNames.SeriesKey(name, author);
        foreach (var provider in providers)
        {
            if (!await settings.IsPluginOnAsync(provider.Id)) continue;
            if (!cache.TryGet(provider.Id, key, out var facts))
            {
                var answer = await AskAsync(provider, name, author, cancellationToken);
                if (answer.Status == CatalogStatus.Unavailable) continue;
                facts = answer.Value;
                cache.Keep(provider.Id, key, facts);
            }
            if (facts != null) return (facts, provider.Credit);
        }
        return null;
    }

    private async Task<CatalogAnswer<BookSeriesFacts>> AskAsync(IBookSeriesProvider provider, string name, string author, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(LongestWait);
        try
        {
            return await provider.FindSeriesAsync(name, author, limit.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return CatalogAnswer<BookSeriesFacts>.Unavailable(CatalogProblem.Unreachable);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "{Provider} failed while looking up a book series", provider.Name);
            return CatalogAnswer<BookSeriesFacts>.Unavailable(CatalogProblem.Unreachable);
        }
    }
}
