using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books.Reading;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using BookFormat = Vora.Domain.Enums.BookFormat;

namespace Vora.Application.Books.Import;

public interface IReadingImportManager
{
    Task<ReadingImportVM?> RunAsync(Guid profileId, string file, bool replaceRatings, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingImportVM> RunAsync(Guid profileId, string serverName, ReadingHistory history, bool replaceRatings, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed record ImportRow(ExportedBook Book, IReadOnlyList<ShelfBook> Editions, ShelfComic? Comic, bool IsComic = false)
{
    public IReadOnlyList<Guid> Ids { get; } = Comic != null ? [Comic.Id] : Editions.Select(edition => edition.Id).ToList();
}

public sealed class ReadingImportManager(IReadingImportRepository books, IEbookPlaces ebooks, IReadingWatchlist watchlist, IClientNotifier notifier, ILogger<ReadingImportManager> logger) : IReadingImportManager
{
    public const int MissingTitlesListed = 500;
    private const int SaveAttempts = 3;
    private const double SameLength = 0.02;

    public async Task<ReadingImportVM?> RunAsync(Guid profileId, string file, bool replaceRatings, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (ReadingExport.Read(file) is not { } export) return null;

        var matcher = new ShelfMatcher(await books.GetShelfAsync(access, cancellationToken));
        var rows = export.Books.Select(book => new ImportRow(book, matcher.Find(book), null)).ToList();
        return await RunAsync(profileId, export.Source.ToString(), new ReadingImportVM { Source = export.Source }, matcher, rows, replaceRatings, save, cancellationToken);
    }

    public async Task<ReadingImportVM> RunAsync(Guid profileId, string serverName, ReadingHistory history, bool replaceRatings, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var shelf = await books.GetShelfAsync(access, cancellationToken);
        var comics = history.Titles.Any(title => title.Kind is ReadTitleKind.Comic or ReadTitleKind.Unknown) ? await books.GetComicShelfAsync(access, cancellationToken) : [];
        var files = history.Titles.Any(title => title is { Path: not null, Size: > 0 }) ? await books.GetFilesAsync(cancellationToken) : [];
        var matcher = new ShelfMatcher(shelf);
        var rows = new ReadingServerMatcher(matcher, shelf, comics, files).Match(history);
        return await RunAsync(profileId, serverName, new ReadingImportVM { ServerName = serverName }, matcher, rows, replaceRatings, save, cancellationToken);
    }

    private async Task<ReadingImportVM> RunAsync(Guid profileId, string source, ReadingImportVM empty, ShelfMatcher matcher, List<ImportRow> rows, bool replaceRatings, bool save, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (result, changed, wantedChanged, begun) = await ApplyAsync(profileId, new ReadingImportVM { Source = empty.Source, ServerName = empty.ServerName }, matcher, rows, replaceRatings, save, cancellationToken);
            if (!save)
            {
                books.Discard();
                return result;
            }
            if (await books.TrySaveAsync(cancellationToken))
            {
                result.IsSaved = true;
                logger.LogInformation(
                    "Imported reading history from {Source}: {Books} titles, {InLibrary} in the library, {Read} newly marked as read, {Dates} dates read, {Ratings} ratings and {Wanted} to Want to Read added.",
                    source, result.Books, result.InLibrary, result.NewlyRead, result.DatesAdded, result.RatingsAdded, result.WantToReadAdded);
                if (changed is { } bookId) await notifier.NotifyReadingStateChangedAsync(profileId, bookId);
                if (wantedChanged) await notifier.NotifyWatchlistUpdatedAsync(profileId);
                foreach (var issueId in begun.Values) await watchlist.TakeComicOffAsync(profileId, issueId, cancellationToken);
                return result;
            }
            books.Discard();
            if (attempt == SaveAttempts) throw new InvalidOperationException("The import could not be saved.");
        }
    }

    private async Task<(ReadingImportVM Result, Guid? Changed, bool WantedChanged, Dictionary<Guid, Guid> ComicsBegun)> ApplyAsync(
        Guid profileId, ReadingImportVM result, ShelfMatcher shelf, List<ImportRow> rows, bool replaceRatings, bool save, CancellationToken cancellationToken)
    {
        var ids = rows.SelectMany(row => row.Ids).ToHashSet();
        var kept = new Kept(
            profileId, books, DateTime.UtcNow,
            (await books.GetStatesAsync(profileId, ids, cancellationToken)).ToDictionary(state => state.MediaItemId),
            (await books.GetFinishedReadsAsync(profileId, ids, cancellationToken)).Select(read => (read.MediaItemId, DayOf(read.FinishedAt ?? read.LastReadAt))).ToHashSet(),
            (await books.GetRatingsAsync(profileId, ids, cancellationToken)).ToDictionary(rating => rating.MediaItemId));

        var wanted = new Wanted(profileId, books, await books.GetWantedAsync(profileId, cancellationToken), shelf);

        result.Books = rows.Count;
        result.Comics = rows.Count(row => row.IsComic);
        Guid? changed = null;
        var comicsBegun = new Dictionary<Guid, Guid>();
        foreach (var row in rows)
        {
            var (book, editions, matches) = (row.Book, row.Editions, row.Ids);
            if (book.Shelf == ExportedShelf.ToRead)
            {
                result.WantToRead++;
                if (!kept.HasStarted(matches) && wanted.Add(book, editions)) result.WantToReadAdded++;
            }
            if (matches.Count == 0)
            {
                result.NotInLibrary++;
                if (result.Missing.Count < MissingTitlesListed) result.Missing.Add(new ReadingImportTitleVM { Title = book.Title, Author = book.Authors.FirstOrDefault(), Shelf = book.Shelf });
                continue;
            }

            result.InLibrary++;
            var marksAsRead = false;
            if (book.Shelf == ExportedShelf.Read)
            {
                marksAsRead = kept.MarkRead(matches, book);
                if (marksAsRead) result.NewlyRead++;
                else result.AlreadyRead++;
                result.DatesAdded += kept.AddReads(matches, book.Reads);
            }
            var started = book.Shelf == ExportedShelf.Reading ? kept.Start(matches, book) : null;
            if (started != null)
            {
                result.Started++;
                if (await PlaceAsync(started, row, save, cancellationToken)) result.PlacesAdded++;
            }
            if (marksAsRead || started != null)
            {
                changed ??= matches[0];
                wanted.TakeOff(editions);
                if (row.Comic is { } comic) comicsBegun.TryAdd(comic.SeriesId, comic.Id);
            }

            if (book.Rating is not { } stars) continue;
            if (kept.Rate(matches, stars, book, replaceRatings)) result.RatingsAdded++;
            else result.RatingsKept++;
        }
        return (result, changed, wanted.HasChanged, comicsBegun);
    }

    private async Task<bool> PlaceAsync(UserReadingState state, ImportRow row, bool save, CancellationToken cancellationToken)
    {
        if (row.Book.Place is not { } place) return false;
        if (row.Comic is { } comic)
        {
            if (place.PageIndex is not { } wanted || wanted <= 0) return false;
            var page = comic.PageCount is > 0 and var count ? Math.Min(wanted, count - 1) : wanted;
            state.PageIndex = page;
            state.Progress = comic.PageCount is { } pages ? ComicReadingRules.ProgressAt(page, pages) : EbookRules.Progress(place.Progress);
            return true;
        }

        var edition = row.Editions[0];
        if (row.Book.Format != edition.Format || place.Progress <= EbookRules.PeekBefore) return false;
        if (edition.Format == BookFormat.Audiobook)
        {
            if (edition.LengthSeconds is not { } length || length <= 0) return false;
            var isSameLength = place.LengthSeconds is { } other && Math.Abs(other - length) <= length * SameLength;
            state.PositionSeconds = Math.Clamp(isSameLength && place.PositionSeconds is { } second ? second : place.Progress * length, 0, length);
            state.Progress = EbookRules.Progress(state.PositionSeconds.Value / length);
            return true;
        }

        if (!save) return true;
        if (await ebooks.FindAsync(edition.Id, place.Progress, cancellationToken) is not { } found) return false;
        state.Locator = found.Locator;
        state.Progress = found.Progress;
        return true;
    }

    private static DateOnly DayOf(DateTime moment) => DateOnly.FromDateTime(moment);

    private static DateTime NoonOf(DateOnly day) => day.ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc);

    private sealed class Wanted(Guid profileId, IReadingImportRepository books, List<UserWatchlistItem> entries, ShelfMatcher shelf)
    {
        private const int LongestText = 500;

        private readonly HashSet<(string, string)> _keys = entries.Select(entry => (entry.ProviderId, entry.ExternalId)).ToHashSet();
        private readonly HashSet<string> _names = entries.SelectMany(WantedBook.WorkKeys).ToHashSet(StringComparer.Ordinal);
        private readonly ILookup<Guid, UserWatchlistItem> _byBook = entries
            .Select(entry => (Entry: entry, Book: entry.MediaItemId ?? WantedBook.FoundIn(shelf, entry)?.Id))
            .Where(row => row.Book != null)
            .ToLookup(row => row.Book.GetValueOrDefault(), row => row.Entry);
        private readonly HashSet<Guid> _added = [];

        public bool HasChanged { get; private set; }

        public bool Add(ExportedBook book, IReadOnlyList<ShelfBook> editions)
        {
            var key = WantedBook.KeyOf(book);
            var names = WantedBook.WorkKeys(book.Title, book.Authors);
            if (_keys.Contains(key) || names.Any(_names.Contains) || editions.Any(edition => _byBook[edition.Id].Any() || _added.Contains(edition.Id))) return false;

            var edition = editions.Count > 0 ? editions[0] : null;
            var author = edition?.Authors ?? string.Join(", ", book.Authors);
            books.Add(new UserWatchlistItem
            {
                ProfileId = profileId,
                MediaItemId = edition?.Id,
                ExternalId = edition == null ? key.ExternalId : string.Empty,
                ProviderId = edition == null ? key.ProviderId : string.Empty,
                Type = WantedBook.TypeOf(edition?.Format ?? book.Format ?? BookFormat.EBook),
                Title = Shorten(edition?.Title ?? book.Title),
                Author = author.Length > 0 ? Shorten(author) : null
            });
            _keys.Add(key);
            _names.UnionWith(names);
            _added.UnionWith(editions.Select(known => known.Id));
            return HasChanged = true;
        }

        public void TakeOff(IReadOnlyList<ShelfBook> editions)
        {
            foreach (var entry in editions.SelectMany(edition => _byBook[edition.Id]).Distinct())
            {
                books.Remove(entry);
                HasChanged = true;
            }
        }

        private static string Shorten(string text) => text.Length > LongestText ? text[..LongestText] : text;
    }

    private sealed class Kept(
        Guid profileId, IReadingImportRepository books, DateTime now,
        Dictionary<Guid, UserReadingState> states, HashSet<(Guid Book, DateOnly Day)> reads, Dictionary<Guid, UserMediaRating> ratings)
    {
        public bool HasStarted(IReadOnlyList<Guid> editions) => editions.Any(edition => states.TryGetValue(edition, out var state) && (state.IsFinished || state.StartedAt != null));

        public bool MarkRead(IReadOnlyList<Guid> editions, ExportedBook book)
        {
            DateTime? finishedAt = book.Reads.Count == 0 ? null : Earlier(NoonOf(book.Reads.Max(read => read.FinishedOn)), now);
            var timesRead = Math.Max(Math.Max(book.TimesRead, book.Reads.Count), 1);
            var known = editions.Select(edition => states.GetValueOrDefault(edition)).OfType<UserReadingState>().ToList();
            var isReadingAgain = known.Exists(state => !state.IsFinished && HasPlace(state) && (finishedAt == null || state.LastReadAt > finishedAt));
            var changed = false;

            foreach (var edition in editions)
            {
                if (!states.TryGetValue(edition, out var state))
                {
                    if (isReadingAgain) continue;
                    state = NewState(edition);
                }
                state.TimesFinished = Math.Max(state.TimesFinished, timesRead);
                if (state.IsFinished || isReadingAgain) continue;
                state.IsFinished = true;
                state.FinishedAt = finishedAt;
                state.LastReadAt ??= finishedAt;
                state.UpdatedAt = now;
                changed = true;
            }
            return changed;
        }

        public int AddReads(IReadOnlyList<Guid> editions, IReadOnlyList<ExportedRead> wanted)
        {
            var added = 0;
            foreach (var read in wanted.Where(read => NoonOf(read.FinishedOn) <= now.AddDays(1)))
            {
                if (editions.Any(edition => IsKept(edition, read.FinishedOn))) continue;
                var finishedAt = Earlier(NoonOf(read.FinishedOn), now);
                reads.Add((editions[0], read.FinishedOn));
                books.Add(new ReadingHistoryEntry
                {
                    ProfileId = profileId,
                    MediaItemId = editions[0],
                    StartedAt = read.StartedOn is { } start ? Earlier(NoonOf(start), finishedAt) : finishedAt,
                    LastReadAt = finishedAt,
                    FinishedAt = finishedAt,
                    IsClosed = true,
                    Progress = 1
                });
                added++;
            }
            return added;
        }

        public UserReadingState? Start(IReadOnlyList<Guid> editions, ExportedBook book)
        {
            if (editions.Any(edition => states.ContainsKey(edition))) return null;
            var startedAt = book.Place?.ReadAt is { } readAt ? Earlier(readAt, now) : book.AddedOn is { } day ? Earlier(NoonOf(day), now) : now;
            var state = NewState(editions[0]);
            state.StartedAt = startedAt;
            state.LastReadAt = startedAt;
            return state;
        }

        public bool Rate(IReadOnlyList<Guid> editions, decimal stars, ExportedBook book, bool replaces)
        {
            var changed = false;
            foreach (var edition in editions)
            {
                if (ratings.TryGetValue(edition, out var rating))
                {
                    if (!replaces || rating.Rating == stars) continue;
                    rating.Rating = stars;
                    rating.RatedAt = now;
                }
                else
                {
                    rating = new UserMediaRating
                    {
                        ProfileId = profileId,
                        MediaItemId = edition,
                        Rating = stars,
                        RatedAt = book.Reads.Count == 0 ? now : Earlier(NoonOf(book.Reads.Max(read => read.FinishedOn)), now)
                    };
                    ratings[edition] = rating;
                    books.Add(rating);
                }
                changed = true;
            }
            return changed;
        }

        private bool IsKept(Guid bookId, DateOnly day) =>
            reads.Contains((bookId, day)) || reads.Contains((bookId, day.AddDays(-1))) || reads.Contains((bookId, day.AddDays(1)));

        private UserReadingState NewState(Guid bookId)
        {
            var state = new UserReadingState { ProfileId = profileId, MediaItemId = bookId, UpdatedAt = now };
            states[bookId] = state;
            books.Add(state);
            return state;
        }

        private static bool HasPlace(UserReadingState state) => state.Progress > 0 || state.PositionSeconds > 0 || state.Locator != null || state.PageIndex > 0;

        private static DateTime Earlier(DateTime one, DateTime other) => one < other ? one : other;
    }
}
