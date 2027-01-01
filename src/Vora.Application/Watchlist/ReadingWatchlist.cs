using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Artwork.Drawn;
using Vora.Application.Books;
using Vora.Application.Books.Import;
using Vora.Application.Media;
using Vora.Application.Requests;
using Vora.Application.Watchlist.ViewModels;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Enums;

namespace Vora.Application.Watchlist;

public abstract record TitleOnWatchlist(Guid Id, string Type, string Title, string? Author, string? CoverUrl);

public sealed record BookOnWatchlist(Guid Id, BookFormat Format, string Title, string? Authors, string? CoverUrl, string? Isbn, Guid? WorkId)
    : TitleOnWatchlist(Id, WantedBook.TypeOf(Format), Title, Authors, CoverUrl)
{
    public ShelfBook OnShelf => new(Id, Format, Title, Authors, Isbn, WorkId);
}

public interface IReadingWatchlistRepository
{
    Task<List<UserWatchlistItem>> GetEntriesAsync(Guid profileId, CancellationToken cancellationToken = default);
    Task<BookOnWatchlist?> GetBookAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<List<BookOnWatchlist>> GetEditionsAsync(Guid bookId, CancellationToken cancellationToken = default);
    Task<ComicOnWatchlist?> GetComicAsync(Guid seriesOrIssueId, CancellationToken cancellationToken = default);
    Task<List<ComicOnWatchlist>> FindComicsAsync(IReadOnlyCollection<string> seriesKeys, IReadOnlyCollection<string> comicVineIds, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task AddAsync(UserWatchlistItem entry, CancellationToken cancellationToken = default);
    Task RemoveAsync(IReadOnlyCollection<Guid> entryIds, CancellationToken cancellationToken = default);
}

public interface IReadingWatchlist
{
    Task<List<WatchlistItemVM>> DescribeAsync(IReadOnlyCollection<UserWatchlistItem> entries, MediaViewer viewer, CancellationToken cancellationToken = default);
    Task<TitleOnWatchlist?> GetTitleAsync(Guid mediaItemId, CancellationToken cancellationToken = default);
    Task<bool> HoldsAsync(Guid profileId, TitleOnWatchlist title, CancellationToken cancellationToken = default);
    Task<bool> ToggleAsync(Guid profileId, TitleOnWatchlist title, CancellationToken cancellationToken = default);
    Task<bool> ToggleAsync(Guid profileId, WatchlistRequest title, CancellationToken cancellationToken = default);
    Task AddAsync(Guid profileId, WatchlistRequest title, CancellationToken cancellationToken = default);
    Task TakeOffAsync(Guid profileId, Guid bookId, bool withOtherEditions, CancellationToken cancellationToken = default);
    Task TakeComicOffAsync(Guid profileId, Guid seriesOrIssueId, CancellationToken cancellationToken = default);
}

public sealed class ReadingWatchlist(
    IReadingWatchlistRepository repository,
    IReadingImportRepository library,
    IMediaRepository media,
    IRequestRepository requests,
    ISpoilerGuard spoilers,
    IClientNotifier notifier,
    ILogger<ReadingWatchlist> logger) : IReadingWatchlist
{
    private const int LongestId = 64;
    private const int LongestText = 500;
    private const int LongestAddress = 1024;

    public async Task<List<WatchlistItemVM>> DescribeAsync(IReadOnlyCollection<UserWatchlistItem> entries, MediaViewer viewer, CancellationToken cancellationToken = default)
    {
        if (entries.Count == 0) return [];

        var known = entries.Select(entry => entry.MediaItemId).OfType<Guid>().ToHashSet();
        var reachable = await media.GetAccessibleIdsAsync(known, viewer.Access);
        var missing = entries.Where(entry => entry.ExternalId.Length > 0 && !(entry.MediaItemId is { } id && reachable.Contains(id))).ToList();
        var shelf = missing.TrueForAll(WantedComic.IsComic) ? [] : await library.GetShelfAsync(viewer.Access, cancellationToken);
        var matcher = new ShelfMatcher(shelf);
        var comics = await FindComicsAsync(missing.Where(WantedComic.IsComic).ToList(), viewer.Access, cancellationToken);

        var found = new List<(UserWatchlistItem Entry, Guid? ItemId, string Type)>();
        foreach (var entry in entries.OrderByDescending(entry => entry.MediaItemId != null).ThenByDescending(entry => entry.AddedAt))
        {
            if (entry.MediaItemId is { } id && reachable.Contains(id)) found.Add((entry, id, RequestTypes.Canonical(entry.Type)));
            else if (entry.ExternalId.Length == 0) continue;
            else if (WantedComic.IsComic(entry)) found.Add((entry, WantedComic.FoundIn(comics, entry)?.Id, RequestTypes.Comic));
            else if (WantedBook.FoundIn(matcher, entry) is { } book) found.Add((entry, book.Id, WantedBook.TypeOf(book.Format)));
            else found.Add((entry, null, RequestTypes.Canonical(entry.Type)));
        }
        var shown = found.DistinctBy(row => row.ItemId ?? row.Entry.Id).ToList();

        var itemIds = shown.Select(row => row.ItemId).OfType<Guid>().ToList();
        var covers = await media.GetPosterUrlsByIdsAsync(itemIds);
        var dates = await media.GetReleaseDatesByIdsAsync(itemIds);
        var hidden = await spoilers.FindHiddenAsync(entries.First().ProfileId, itemIds, cancellationToken);
        var requested = viewer.CanRequest ? await RequestedAsync(shown.Where(row => row.ItemId == null).Select(row => row.Entry)) : [];

        return shown.Select(row => new WatchlistItemVM
        {
            Id = row.Entry.Id,
            ProfileId = row.Entry.ProfileId,
            ExternalId = row.Entry.ExternalId,
            ProviderId = row.Entry.ProviderId,
            Type = row.Type,
            Title = row.Entry.Title,
            Author = row.Entry.Author,
            PosterUrl = Hides(row.ItemId) ? null : row.ItemId is { } id && covers.TryGetValue(id, out var cover) ? cover : row.Entry.PosterUrl ?? (row.ItemId is { } held ? DrawnCoverAddress.For(held, row.Entry.Title) : null),
            ReleaseDate = row.ItemId is { } itemId && dates.TryGetValue(itemId, out var date) ? date : row.Entry.ReleaseDate,
            AddedAt = row.Entry.AddedAt,
            MediaItemId = row.ItemId,
            IsRequested = requested.Contains(row.Entry.Id),
            HidesSpoilers = Hides(row.ItemId)
        }).ToList();

        bool Hides(Guid? itemId) => itemId is { } id && hidden.Contains(id);
    }

    public async Task<TitleOnWatchlist?> GetTitleAsync(Guid mediaItemId, CancellationToken cancellationToken = default) =>
        await repository.GetBookAsync(mediaItemId, cancellationToken) is { } book ? book : await repository.GetComicAsync(mediaItemId, cancellationToken);

    public async Task<bool> HoldsAsync(Guid profileId, TitleOnWatchlist title, CancellationToken cancellationToken = default) =>
        EntriesFor(await repository.GetEntriesAsync(profileId, cancellationToken), title).Count > 0;

    public async Task<bool> ToggleAsync(Guid profileId, TitleOnWatchlist title, CancellationToken cancellationToken = default)
    {
        var held = EntriesFor(await repository.GetEntriesAsync(profileId, cancellationToken), title);
        if (held.Count > 0) await repository.RemoveAsync(held, cancellationToken);
        else
        {
            await repository.AddAsync(new UserWatchlistItem
            {
                ProfileId = profileId,
                MediaItemId = title.Id,
                Type = title.Type,
                Title = Shorten(title.Title),
                Author = title.Author is { } author ? Shorten(author) : null,
                PosterUrl = Address(title.CoverUrl)
            }, cancellationToken);
        }
        await NotifyAsync(profileId);
        return held.Count == 0;
    }

    public async Task<bool> ToggleAsync(Guid profileId, WatchlistRequest title, CancellationToken cancellationToken = default)
    {
        var held = Same(await repository.GetEntriesAsync(profileId, cancellationToken), title).ToList();
        if (held.Count == 0) return await AddNewAsync(profileId, title, cancellationToken);

        await repository.RemoveAsync(held.Select(entry => entry.Id).ToList(), cancellationToken);
        await NotifyAsync(profileId);
        return false;
    }

    public async Task AddAsync(Guid profileId, WatchlistRequest title, CancellationToken cancellationToken = default)
    {
        var held = Same(await repository.GetEntriesAsync(profileId, cancellationToken), title).ToList();
        if (held.Exists(entry => entry.MediaItemId != null || entry.ProviderId == title.ProviderId && entry.ExternalId == title.ExternalId)) return;

        if (await AddNewAsync(profileId, title, cancellationToken) && held.Count > 0) await repository.RemoveAsync(held.Select(entry => entry.Id).ToList(), cancellationToken);
    }

    public Task TakeOffAsync(Guid profileId, Guid bookId, bool withOtherEditions, CancellationToken cancellationToken = default) =>
        TakeOffAsync(profileId, bookId, async entries => EntriesFor(entries, withOtherEditions ? await repository.GetEditionsAsync(bookId, cancellationToken)
            : await repository.GetBookAsync(bookId, cancellationToken) is { } book ? [book] : []), cancellationToken);

    public Task TakeComicOffAsync(Guid profileId, Guid seriesOrIssueId, CancellationToken cancellationToken = default) =>
        TakeOffAsync(profileId, seriesOrIssueId, async entries => await repository.GetComicAsync(seriesOrIssueId, cancellationToken) is { } series ? EntriesFor(entries, series) : [], cancellationToken);

    private async Task TakeOffAsync(Guid profileId, Guid itemId, Func<List<UserWatchlistItem>, Task<List<Guid>>> entriesFor, CancellationToken cancellationToken)
    {
        try
        {
            var entries = await repository.GetEntriesAsync(profileId, cancellationToken);
            if (entries.Count == 0) return;

            var done = await entriesFor(entries);
            if (done.Count == 0) return;

            await repository.RemoveAsync(done, cancellationToken);
            await NotifyAsync(profileId);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            logger.LogWarning(error, "Couldn't take {MediaItemId} off the watchlist of profile {ProfileId}.", itemId, profileId);
        }
    }

    private async Task<bool> AddNewAsync(Guid profileId, WatchlistRequest title, CancellationToken cancellationToken)
    {
        if (title is not { ExternalId: { Length: > 0 and <= LongestId } externalId, ProviderId: { Length: > 0 and <= LongestId } providerId } || string.IsNullOrWhiteSpace(title.Title)) return false;

        await repository.AddAsync(new UserWatchlistItem
        {
            ProfileId = profileId,
            ExternalId = externalId,
            ProviderId = providerId,
            Type = RequestTypes.Canonical(title.Type),
            Title = Shorten(title.Title.Trim()),
            Author = string.IsNullOrWhiteSpace(title.Author) ? null : Shorten(title.Author.Trim()),
            PosterUrl = Address(title.PosterUrl),
            ReleaseDate = RequestTypes.Canonical(title.Type) == RequestTypes.Comic ? WantedComic.StartsIn(title.Year) : title.ReleaseDate
        }, cancellationToken);
        await NotifyAsync(profileId);
        return true;
    }

    private async Task<HashSet<Guid>> RequestedAsync(IEnumerable<UserWatchlistItem> missing)
    {
        var requested = new HashSet<Guid>();
        foreach (var group in missing.GroupBy(entry => RequestTypes.Canonical(entry.Type)))
        {
            var asked = await requests.GetRequestsAsync(group.Select(entry => entry.ExternalId), group.Key);
            requested.UnionWith(group
                .Where(entry => asked.TryGetValue(entry.ExternalId, out var request) && request.Status is RequestStatus.Pending or RequestStatus.Approved or RequestStatus.Processing)
                .Select(entry => entry.Id));
        }
        return requested;
    }

    private Task<List<ComicOnWatchlist>> FindComicsAsync(List<UserWatchlistItem> missing, MediaAccessFilter access, CancellationToken cancellationToken) => missing.Count == 0
        ? Task.FromResult<List<ComicOnWatchlist>>([])
        : repository.FindComicsAsync(
            missing.Select(entry => Books.BookNames.TitleKey(entry.Title)).Where(key => key.Length > 0).Distinct().ToList(),
            missing.Select(WantedComic.ComicVineId).OfType<string>().Distinct().ToList(),
            access, cancellationToken);

    private static List<Guid> EntriesFor(List<UserWatchlistItem> entries, TitleOnWatchlist title) => title switch
    {
        BookOnWatchlist book => EntriesFor(entries, [book]),
        ComicOnWatchlist series => entries
            .Where(entry => WantedComic.IsComic(entry) && (entry.MediaItemId is { } id ? id == series.Id : WantedComic.FoundIn([series], entry) != null))
            .Select(entry => entry.Id)
            .ToList(),
        _ => []
    };

    private static List<Guid> EntriesFor(List<UserWatchlistItem> entries, IReadOnlyCollection<BookOnWatchlist> books)
    {
        var ids = books.Select(book => book.Id).ToHashSet();
        var matcher = new ShelfMatcher(books.Select(book => book.OnShelf).ToList());
        return entries
            .Where(entry => !WantedComic.IsComic(entry) && (entry.MediaItemId is { } id ? ids.Contains(id) : WantedBook.FoundIn(matcher, entry) != null))
            .Select(entry => entry.Id)
            .ToList();
    }

    private static IEnumerable<UserWatchlistItem> Same(List<UserWatchlistItem> entries, WatchlistRequest title)
    {
        var type = RequestTypes.Canonical(title.Type);
        if (type == RequestTypes.Comic) return entries.Where(entry => WantedComic.IsComic(entry) && WantedComic.IsSame(entry, title));

        var names = WantedBook.WorkKeys(title.Title, Books.BookNames.SplitPeople(title.Author)).ToHashSet(StringComparer.Ordinal);
        return entries.Where(entry => RequestTypes.Canonical(entry.Type) == type
            && (entry.ExternalId.Length > 0 && entry.ProviderId == title.ProviderId && entry.ExternalId == title.ExternalId || WantedBook.WorkKeys(entry).Any(names.Contains)));
    }

    private async Task NotifyAsync(Guid profileId)
    {
        try
        {
            await notifier.NotifyWatchlistUpdatedAsync(profileId);
        }
        catch (Exception error)
        {
            logger.LogWarning(error, "Couldn't tell the clients that profile {ProfileId}'s watchlist changed.", profileId);
        }
    }

    private static string Shorten(string text) => text.Length > LongestText ? text[..LongestText] : text;

    private static string? Address(string? address) =>
        address is { Length: > 0 and <= LongestAddress } && !DrawnCoverAddress.Is(address) && (address.StartsWith('/') || Uri.TryCreate(address, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)) ? address : null;
}
