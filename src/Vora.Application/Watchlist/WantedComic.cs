using Vora.Application.Books;
using Vora.Application.Requests;
using Vora.Domain.Entities.Discovery;
using Vora.Plugins.Providers.Kapowarr;
using Vora.Plugins.Providers.Mylar;

namespace Vora.Application.Watchlist;

public sealed record ComicRunOnShelf(string? ComicVineId, int? StartYear);

public sealed record ComicOnWatchlist(Guid Id, string Title, string SeriesKey, string? CoverUrl, IReadOnlyList<ComicRunOnShelf> Runs)
    : TitleOnWatchlist(Id, RequestTypes.Comic, Title, null, CoverUrl)
{
    public IReadOnlyList<string> OtherKeys { get; init; } = [];

    public bool IsNamed(string key) => key == SeriesKey || OtherKeys.Contains(key);
}

public static class WantedComic
{
    public static bool IsComic(UserWatchlistItem entry) => RequestTypes.Canonical(entry.Type) == RequestTypes.Comic;

    public static string? ComicVineId(UserWatchlistItem entry) => entry.ExternalId.Length > 0 && UsesComicVine(entry.ProviderId) ? entry.ExternalId : null;

    private static bool UsesComicVine(string? providerId) => providerId is KapowarrRequestProvider.PluginId or MylarRequestProvider.PluginId;

    public static DateOnly? StartsIn(int? year) => year is >= 1 and <= 9999 ? new DateOnly(year.Value, 1, 1) : null;

    public static ComicOnWatchlist? FoundIn(IReadOnlyCollection<ComicOnWatchlist> shelf, UserWatchlistItem entry) =>
        ComicVineId(entry) is { } id && shelf.FirstOrDefault(series => series.Runs.Any(run => run.ComicVineId == id)) is { } known
            ? known
            : shelf.FirstOrDefault(series => IsNamed(series, entry));

    public static bool IsSame(UserWatchlistItem entry, WatchlistRequest title)
    {
        if (entry.ExternalId.Length > 0 && (entry.ProviderId == title.ProviderId || UsesComicVine(entry.ProviderId) && UsesComicVine(title.ProviderId))) return entry.ExternalId == title.ExternalId;
        if (BookNames.TitleKey(entry.Title) is not { Length: > 0 } key || key != BookNames.TitleKey(title.Title)) return false;
        return title.Year is not { } year || entry.MediaItemId == null && (entry.ReleaseDate is not { } known || known.Year == year);
    }

    private static bool IsNamed(ComicOnWatchlist series, UserWatchlistItem entry)
    {
        if (BookNames.TitleKey(entry.Title) is not { Length: > 0 } key || !series.IsNamed(key)) return false;
        return entry.ReleaseDate is not { } starts || series.Runs.Any(run => run.StartYear == starts.Year && (run.ComicVineId == null || ComicVineId(entry) == null));
    }
}
