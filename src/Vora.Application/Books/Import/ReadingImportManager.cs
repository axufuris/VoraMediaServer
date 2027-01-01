using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Media;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Discovery;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Books.Import;

public interface IReadingImportManager
{
    Task<ReadingImportVM?> RunAsync(Guid profileId, string file, bool replaceRatings, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class ReadingImportManager(IReadingImportRepository books, IClientNotifier notifier, ILogger<ReadingImportManager> logger) : IReadingImportManager
{
    public const int MissingTitlesListed = 500;
    private const int SaveAttempts = 3;

    public async Task<ReadingImportVM?> RunAsync(Guid profileId, string file, bool replaceRatings, bool save, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (ReadingExport.Read(file) is not { } export) return null;

        var matcher = new ShelfMatcher(await books.GetShelfAsync(access, cancellationToken));
        var rows = export.Books.Select(book => (Book: book, Editions: matcher.Find(book))).ToList();

        for (var attempt = 1; ; attempt++)
        {
            var (result, changed, wantedChanged) = await ApplyAsync(profileId, export.Source, matcher, rows, replaceRatings, cancellationToken);
            if (!save)
            {
                books.Discard();
                return result;
            }
            if (await books.TrySaveAsync(cancellationToken))
            {
                result.IsSaved = true;
                logger.LogInformation(
                    "Imported a {Source} file: {Books} books, {InLibrary} in the library, {Read} newly marked as read, {Dates} dates read, {Ratings} ratings and {Wanted} to Want to Read added.",
                    export.Source, result.Books, result.InLibrary, result.NewlyRead, result.DatesAdded, result.RatingsAdded, result.WantToReadAdded);
                if (changed is { } bookId) await notifier.NotifyReadingStateChangedAsync(profileId, bookId);
                if (wantedChanged) await notifier.NotifyWatchlistUpdatedAsync(profileId);
                return result;
            }
            books.Discard();
            if (attempt == SaveAttempts) throw new InvalidOperationException("The import could not be saved.");
        }
    }

    private async Task<(ReadingImportVM Result, Guid? Changed, bool WantedChanged)> ApplyAsync(
        Guid profileId, ReadingExportSource source, ShelfMatcher shelf, List<(ExportedBook Book, IReadOnlyList<ShelfBook> Editions)> rows, bool replaceRatings, CancellationToken cancellationToken)
    {
        var ids = rows.SelectMany(row => row.Editions).Select(edition => edition.Id).ToHashSet();
        var kept = new Kept(
            profileId, books, DateTime.UtcNow,
            (await books.GetStatesAsync(profileId, ids, cancellationToken)).ToDictionary(state => state.MediaItemId),
            (await books.GetFinishedReadsAsync(profileId, ids, cancellationToken)).Select(read => (read.MediaItemId, DayOf(read.FinishedAt ?? read.LastReadAt))).ToHashSet(),
            (await books.GetRatingsAsync(profileId, ids, cancellationToken)).ToDictionary(rating => rating.MediaItemId));

        var wanted = new Wanted(profileId, books, await books.GetWantedAsync(profileId, cancellationToken), shelf);

        var result = new ReadingImportVM { Source = source, Books = rows.Count };
        Guid? changed = null;
        foreach (var (book, editions) in rows)
        {
            if (book.Shelf == ExportedShelf.ToRead)
            {
                result.WantToRead++;
                if (!kept.HasStarted(editions) && wanted.Add(book, editions)) result.WantToReadAdded++;
            }
            if (editions.Count == 0)
            {
                result.NotInLibrary++;
                if (result.Missing.Count < MissingTitlesListed) result.Missing.Add(new ReadingImportTitleVM { Title = book.Title, Author = book.Authors.FirstOrDefault(), Shelf = book.Shelf });
                continue;
            }

            result.InLibrary++;
            var marksAsRead = false;
            if (book.Shelf == ExportedShelf.Read)
            {
                marksAsRead = kept.MarkRead(editions, book);
                if (marksAsRead) result.NewlyRead++;
                else result.AlreadyRead++;
                result.DatesAdded += kept.AddReads(editions, book.Reads);
            }
            var starts = book.Shelf == ExportedShelf.Reading && kept.Start(editions, book);
            if (starts) result.Started++;
            if (marksAsRead || starts)
            {
                changed ??= editions[0].Id;
                wanted.TakeOff(editions);
            }

            if (book.Rating is not { } stars) continue;
            if (kept.Rate(editions, stars, book, replaceRatings)) result.RatingsAdded++;
            else result.RatingsKept++;
        }
        return (result, changed, wanted.HasChanged);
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
        public bool HasStarted(IReadOnlyList<ShelfBook> editions) => editions.Any(edition => states.TryGetValue(edition.Id, out var state) && (state.IsFinished || state.StartedAt != null));

        public bool MarkRead(IReadOnlyList<ShelfBook> editions, ExportedBook book)
        {
            DateTime? finishedAt = book.Reads.Count == 0 ? null : Earlier(NoonOf(book.Reads.Max(read => read.FinishedOn)), now);
            var timesRead = Math.Max(Math.Max(book.TimesRead, book.Reads.Count), 1);
            var known = editions.Select(edition => states.GetValueOrDefault(edition.Id)).OfType<UserReadingState>().ToList();
            var isReadingAgain = known.Exists(state => !state.IsFinished && HasPlace(state) && (finishedAt == null || state.LastReadAt > finishedAt));
            var changed = false;

            foreach (var edition in editions)
            {
                if (!states.TryGetValue(edition.Id, out var state))
                {
                    if (isReadingAgain) continue;
                    state = NewState(edition.Id);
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

        public int AddReads(IReadOnlyList<ShelfBook> editions, IReadOnlyList<ExportedRead> wanted)
        {
            var added = 0;
            foreach (var read in wanted.Where(read => NoonOf(read.FinishedOn) <= now.AddDays(1)))
            {
                if (editions.Any(edition => IsKept(edition.Id, read.FinishedOn))) continue;
                var finishedAt = Earlier(NoonOf(read.FinishedOn), now);
                reads.Add((editions[0].Id, read.FinishedOn));
                books.Add(new ReadingHistoryEntry
                {
                    ProfileId = profileId,
                    MediaItemId = editions[0].Id,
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

        public bool Start(IReadOnlyList<ShelfBook> editions, ExportedBook book)
        {
            if (editions.Any(edition => states.ContainsKey(edition.Id))) return false;
            var startedAt = book.AddedOn is { } day ? Earlier(NoonOf(day), now) : now;
            var state = NewState(editions[0].Id);
            state.StartedAt = startedAt;
            state.LastReadAt = startedAt;
            return true;
        }

        public bool Rate(IReadOnlyList<ShelfBook> editions, decimal stars, ExportedBook book, bool replaces)
        {
            var changed = false;
            foreach (var edition in editions)
            {
                if (ratings.TryGetValue(edition.Id, out var rating))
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
                        MediaItemId = edition.Id,
                        Rating = stars,
                        RatedAt = book.Reads.Count == 0 ? now : Earlier(NoonOf(book.Reads.Max(read => read.FinishedOn)), now)
                    };
                    ratings[edition.Id] = rating;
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

        private static bool HasPlace(UserReadingState state) => state.Progress > 0 || state.PositionSeconds > 0 || state.Locator != null;

        private static DateTime Earlier(DateTime one, DateTime other) => one < other ? one : other;
    }
}
