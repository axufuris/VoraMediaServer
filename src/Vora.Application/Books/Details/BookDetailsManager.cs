using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books.Files;
using Vora.Application.Books.Joining;
using Vora.Application.Books.Scanning;
using Vora.Application.Books.ViewModels;
using Vora.Application.Libraries;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Net;
using Vora.Domain.Enums;
using Vora.Plugins;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Catalog;
using BookFormat = Vora.Domain.Enums.BookFormat;
using BookMetadata = Vora.Plugins.Dtos.BookMetadata;
using CatalogFormat = Vora.Plugins.Dtos.BookFormat;

namespace Vora.Application.Books.Details;

public interface IBookDetailsManager
{
    Task<bool> HasWorkAsync(Guid libraryId, CancellationToken cancellationToken = default);
    Task LookUpLibraryAsync(Guid libraryId, DateTime? refreshedBefore, ITaskProgressReporter progress, CancellationToken cancellationToken = default);
    Task<CatalogLookupOutcome> LookUpBookAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<BookMatchesVM?> SearchAsync(Guid bookId, string? title, string? author, CancellationToken cancellationToken = default);
    Task<CatalogLookupOutcome> ChooseAsync(Guid bookId, string providerId, string externalId, string? region, CancellationToken cancellationToken = default);
}

public sealed class BookDetailsManager(
    ILibraryRepository libraries,
    IBookDetailsRepository books,
    IEnumerable<IBookMetadataProvider> providers,
    ISafeImageDownloader images,
    IBookCoverStore covers,
    ICatalogRetries retries,
    IReadingRulesHistory rules,
    IClientNotifier notifier,
    ILogger<BookDetailsManager> logger) : IBookDetailsManager
{
    private const int AnnounceEvery = 25;
    private static readonly TimeSpan SameLength = TimeSpan.FromSeconds(5);

    private sealed record Answered(bool FoundAnything, bool WasCutShort);

    public async Task<bool> HasWorkAsync(Guid libraryId, CancellationToken cancellationToken = default) =>
        await GetProvidersAsync(libraryId, cancellationToken) is { Count: > 0 } asked
        && ((await books.GetDueAsync(libraryId, Ids(asked), DateTime.UtcNow - CatalogTimes.AskAgainAfter, null, cancellationToken)).Count > 0
            || (await books.GetToAskAgainAsync(libraryId, Ids(asked), await rules.InUseSinceAsync(ReadingRules.Matches), cancellationToken)).Count > 0);

    public async Task LookUpLibraryAsync(Guid libraryId, DateTime? refreshedBefore, ITaskProgressReporter progress, CancellationToken cancellationToken = default)
    {
        using var inLibrary = logger.BeginScope(new LogSubject { LibraryId = libraryId, Job = ReadingJobs.Details });
        var asked = (await GetProvidersAsync(libraryId, cancellationToken)).ToList();
        if (asked.Count == 0) return;

        var askAgainBefore = DateTime.UtcNow - CatalogTimes.AskAgainAfter;
        var matchedThisWaySince = await rules.InUseSinceAsync(ReadingRules.Matches);
        var again = (await books.GetToAskAgainAsync(libraryId, Ids(asked), matchedThisWaySince, cancellationToken)).ToHashSet();
        var due = (await books.GetDueAsync(libraryId, Ids(asked), askAgainBefore, refreshedBefore, cancellationToken)).Union(again).ToList();
        int found = 0, done = 0;
        DateTime? retryAt = null;
        foreach (var id in due)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (asked.Count == 0) break;
            progress.Report($"Looking up details ({++done}/{due.Count})");
            if (await books.GetAsync(id, cancellationToken) is not { } book) continue;
            using var inBook = logger.BeginScope(About(book));

            var answer = await AskAsync(book, asked, link => IsDue(link, askAgainBefore, refreshedBefore) || again.Contains(id) && link?.CheckedAt < matchedThisWaySince, (provider, answer) =>
            {
                if (!answer.IsOneFailure) asked.Remove(provider);
                var until = answer.RetryAtUtc ?? DateTime.UtcNow + CatalogTimes.WaitWithoutATime;
                retryAt = retryAt < until ? retryAt : until;
            }, cancellationToken);
            if (answer.FoundAnything && ++found % AnnounceEvery == 0) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        }

        if (found % AnnounceEvery != 0) await notifier.NotifyLibraryUpdatedAsync(libraryId);
        if (retryAt is { } wait) retries.Wait(libraryId, wait);
        logger.LogInformation("Looked up {Asked} of {Due} books in library {LibraryId}; found details for {Found}.", done, due.Count, libraryId, found);
    }

    public async Task<CatalogLookupOutcome> LookUpBookAsync(Guid bookId, CancellationToken cancellationToken = default)
    {
        if (await books.GetAsync(bookId, cancellationToken) is not { } book) return CatalogLookupOutcome.NotInLibrary;
        using var inBook = logger.BeginScope(About(book));

        var asked = await GetProvidersAsync(book.LibraryId, cancellationToken);
        var answer = await AskAsync(book, asked, _ => true, (_, _) => { }, cancellationToken);
        if (answer.FoundAnything)
        {
            await notifier.NotifyLibraryUpdatedAsync(book.LibraryId);
            return CatalogLookupOutcome.Done;
        }
        return answer.WasCutShort ? CatalogLookupOutcome.Unavailable : CatalogLookupOutcome.NoMatch;
    }

    public async Task<BookMatchesVM?> SearchAsync(Guid bookId, string? title, string? author, CancellationToken cancellationToken = default)
    {
        if (await books.GetAsync(bookId, cancellationToken) is not { } book) return null;
        using var inBook = logger.BeginScope(About(book));

        var query = new BookQuery { Format = Kind(book.Format), Title = Or(title, book.Title), Author = title == null ? Or(author, book.Author) : Or(author, null) };
        var answers = await Task.WhenAll((await GetProvidersAsync(book.LibraryId, cancellationToken)).Select(async provider =>
            (Provider: provider, Answer: await provider.SearchBooksAsync(query, cancellationToken))));
        return new BookMatchesVM
        {
            Title = query.Title ?? book.Title,
            Author = query.Author,
            Unavailable = answers.Where(a => a.Answer.Status == CatalogStatus.Unavailable).Select(a => a.Provider.Name).ToList(),
            Matches = answers.SelectMany(a => (a.Answer.Value ?? []).Select(match => Describe(a.Provider, match))).ToList()
        };
    }

    public async Task<CatalogLookupOutcome> ChooseAsync(Guid bookId, string providerId, string externalId, string? region, CancellationToken cancellationToken = default)
    {
        if (await books.GetAsync(bookId, cancellationToken) is not { } book) return CatalogLookupOutcome.NotInLibrary;
        using var inBook = logger.BeginScope(About(book));
        if ((await GetProvidersAsync(book.LibraryId, cancellationToken)).FirstOrDefault(p => p.Id == providerId) is not { } provider) return CatalogLookupOutcome.NoMatch;

        var answer = await provider.FindBookAsync(new BookQuery { Format = Kind(book.Format), ProviderId = externalId, Region = region }, cancellationToken);
        if (answer.Status == CatalogStatus.Unavailable) return CatalogLookupOutcome.Unavailable;
        if (answer.Value is not { } match) return CatalogLookupOutcome.NoMatch;

        await SaveAsync(book, provider, match, isChosen: true, cancellationToken);
        await notifier.NotifyLibraryUpdatedAsync(book.LibraryId);
        return CatalogLookupOutcome.Done;
    }

    private static LogSubject About(BookToLookUp book) => new() { LibraryId = book.LibraryId, Item = book.Title, ItemId = book.Id, Job = ReadingJobs.Details };

    private async Task<Answered> AskAsync(
        BookToLookUp book, IReadOnlyCollection<IBookMetadataProvider> asked, Func<KnownCatalogLink?, bool> isDue, Action<IBookMetadataProvider, CatalogAnswer<BookMetadata>> onUnavailable, CancellationToken cancellationToken)
    {
        bool found = false, cutShort = false;
        var matchedThisWaySince = await rules.InUseSinceAsync(ReadingRules.Matches);
        foreach (var provider in asked.ToList())
        {
            var link = book.Links.FirstOrDefault(l => l.ProviderId == provider.Id);
            if (!isDue(link)) continue;

            var answer = await FindAsync(provider, book, link, matchedThisWaySince, cancellationToken);
            switch (answer.Status)
            {
                case CatalogStatus.Unavailable:
                    cutShort = true;
                    onUnavailable(provider, answer);
                    break;
                case CatalogStatus.Found when answer.Value is { } match:
                    found = true;
                    await SaveAsync(book, provider, match, isChosen: false, cancellationToken);
                    break;
                default:
                    await books.SaveNotFoundAsync(book.Id, provider.Id, cancellationToken);
                    break;
            }
        }
        return new Answered(found, cutShort);
    }

    private static async Task<CatalogAnswer<BookMetadata>> FindAsync(IBookMetadataProvider provider, BookToLookUp book, KnownCatalogLink? link, DateTime matchedThisWaySince, CancellationToken cancellationToken)
    {
        CatalogAnswer<BookMetadata>? titledOtherwise = null;
        var isOutdated = link?.CheckedAt < matchedThisWaySince && !book.IsTitleLocked;
        if (link?.ExternalId is { } known)
        {
            var again = await provider.FindBookAsync(new BookQuery { Format = Kind(book.Format), ProviderId = known, Region = link.Region }, cancellationToken);
            if (again.Status == CatalogStatus.Unavailable) return again;
            if (!isOutdated && again.Value is { } match && BookMatcher.TitlesAgree(new BookQuery { Title = book.Title }, match)) return again;
            if (again.Value != null) titledOtherwise = again;
        }

        var found = await provider.FindBookAsync(new BookQuery
        {
            Format = Kind(book.Format),
            Isbn = book.Isbn,
            Asin = book.Asin,
            Title = book.Title,
            Author = book.Author,
            Narrator = book.Narrator,
            Year = book.Year,
            Duration = book.LengthSeconds is > 0 and var seconds ? TimeSpan.FromSeconds(seconds) : null
        }, cancellationToken);
        return found.Status == CatalogStatus.NotFound && titledOtherwise != null ? titledOtherwise : found;
    }

    private async Task SaveAsync(BookToLookUp book, IBookMetadataProvider provider, BookMetadata match, bool isChosen, CancellationToken cancellationToken)
    {
        var supplied = book.Links.FirstOrDefault(l => l.ProviderId == provider.Id)?.Supplied ?? [];
        var wantsCover = isChosen || !book.HasCover || supplied.Contains(BookDetail.Cover);
        var cover = wantsCover ? await DownloadAsync(match.CoverUrl, book.Title, cancellationToken) : null;
        var chapters = isChosen || book.Chapters <= 1 || supplied.Contains(BookDetail.Chapters) ? await GetChaptersAsync(book, provider, match, cancellationToken) : null;

        await books.SaveFoundAsync(book.Id, provider.Id, new FoundBook(match, cover, BookLanguages.CodeFor(match.Language), chapters, provider.Name), isChosen, cancellationToken);
        if (await books.GetAsync(book.Id, cancellationToken) is { } saved) await LookUpAuthorsAsync(saved, provider, match, cancellationToken);
    }

    private static async Task<BookChapterList?> GetChaptersAsync(BookToLookUp book, IBookMetadataProvider provider, BookMetadata match, CancellationToken cancellationToken)
    {
        if (book.Format != BookFormat.Audiobook || match.Asin is not { } asin || book.LengthSeconds is not { } seconds) return null;
        if (match.Duration is { } length && (length - TimeSpan.FromSeconds(seconds)).Duration() > TimeSpan.FromMinutes(2)) return null;

        var chapters = (await provider.GetChaptersAsync(asin, match.Region, cancellationToken)).Value;
        return chapters is { IsAccurate: true, Chapters.Count: > 1 } && (chapters.Duration - TimeSpan.FromSeconds(seconds)).Duration() <= SameLength ? chapters : null;
    }

    private async Task LookUpAuthorsAsync(BookToLookUp book, IBookMetadataProvider provider, BookMetadata match, CancellationToken cancellationToken)
    {
        foreach (var author in book.Authors.Where(a => !a.IsComplete && !a.ProvidersAsked.Contains(provider.Id)))
        {
            if (CatalogAuthors.Find(author.Name, match.Authors)?.Id is not { } id) continue;

            var answer = await provider.GetAuthorAsync(id, match.Region, cancellationToken);
            if (answer.Status == CatalogStatus.Unavailable) return;
            var found = answer.Value == null ? null : new FoundAuthor(answer.Value, await DownloadAsync(answer.Value.ImageUrl, author.Name, cancellationToken));
            await books.SaveAuthorAsync(author.Id, provider.Id, found, cancellationToken);
        }
    }

    private async Task<string?> DownloadAsync(string? url, string name, CancellationToken cancellationToken)
    {
        if (url == null) return null;
        try
        {
            var picture = BookImage.Read(await images.DownloadAsync(url, cancellationToken));
            return covers.Save(picture.Content, picture.Extension, name);
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or BookFileException
            || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Could not fetch the picture of {Name}: {Reason}", name, ex.Message);
            return null;
        }
    }

    private async Task<IReadOnlyCollection<IBookMetadataProvider>> GetProvidersAsync(Guid libraryId, CancellationToken cancellationToken)
    {
        var type = await libraries.GetProjectedByIdAsync(libraryId, l => (LibraryType?)l.Type);
        if (type is not (LibraryType.Audiobook or LibraryType.EBook)) return [];

        var kind = type == LibraryType.Audiobook ? LibraryKind.Audiobook : LibraryKind.EBook;
        var able = new List<IBookMetadataProvider>();
        foreach (var provider in providers.Where(p => p.SupportedLibraryKinds.Contains(kind)).OrderBy(p => p.SupportedLibraryKinds.Count()).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            if (await provider.IsConfiguredAsync(cancellationToken)) able.Add(provider);
        }
        return able;
    }

    private static BookMatchVM Describe(IBookMetadataProvider provider, BookMetadata match) => new()
    {
        ProviderId = provider.Id,
        ProviderName = provider.Name,
        ExternalId = match.ProviderId,
        Region = match.Region,
        Title = match.Title,
        Subtitle = match.Subtitle,
        Authors = People(match.Authors),
        Narrators = People(match.Narrators),
        Year = match.PublishedYear ?? match.FirstPublishedYear,
        LengthSeconds = match.Duration?.TotalSeconds,
        CoverUrl = match.CoverUrl
    };

    private static string? People(IReadOnlyList<BookPerson> people) => people.Count == 0 ? null : string.Join(", ", people.Select(p => p.Name));

    private static bool IsDue(KnownCatalogLink? link, DateTime askAgainBefore, DateTime? refreshedBefore) =>
        link == null || link.CheckedAt <= CatalogTimes.AskNow || link.ExternalId == null && link.CheckedAt < askAgainBefore || link.CheckedAt < refreshedBefore;

    private static List<string> Ids(IEnumerable<IBookMetadataProvider> asked) => asked.Select(p => p.Id).ToList();

    private static CatalogFormat Kind(BookFormat format) => format == BookFormat.Audiobook ? CatalogFormat.Audiobook : CatalogFormat.EBook;

    private static string? Or(string? text, string? fallback) => string.IsNullOrWhiteSpace(text) ? fallback : text.Trim();
}
