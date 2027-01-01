using Vora.Application.Analysis;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Streaming.ViewModels;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Books;

public sealed record ListeningUpdate(double PositionSeconds, double? PlaybackSpeed, string? DeviceName, double? SecondsAgo = null);

public sealed record ReadingUpdate(string Locator, double Progress, string? DeviceName, double? SecondsAgo = null);

public interface IReadingManager
{
    Task<ReadingStateVM?> GetStateAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> SavePlaceAsync(Guid profileId, Guid bookId, ReadingUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> SaveProgressAsync(Guid profileId, Guid bookId, ListeningUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> SetFinishedAsync(Guid profileId, Guid bookId, bool finished, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> SetFinishedAgoAsync(Guid profileId, Guid bookId, bool finished, double secondsAgo, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> SetSeriesFinishedAsync(Guid profileId, Guid seriesId, bool finished, BookFormat? format, Guid? throughBookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> StartOverAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> HideFromContinueListeningAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookmarkVM>?> GetBookmarksAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookmarkVM>?> AddBookmarkAsync(Guid profileId, Guid bookId, double positionSeconds, string? note, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> UpdateBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, string? note, CancellationToken cancellationToken = default);
    Task<bool> RemoveBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, CancellationToken cancellationToken = default);
    Task<ReadingHistoryPageVM> GetHistoryAsync(Guid profileId, BookFormat? format, MediaAccessFilter access, bool canRemove, int skip, int take, CancellationToken cancellationToken = default);
    Task<RemovedHistoryVM> RemoveHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}

public sealed class ReadingManager(IBookRepository books, IReadingStateRepository reading, IReadingWatchlist watchlist, IClientNotifier notifier) : IReadingManager
{
    private const int LongestNote = 2000;
    private readonly ReadingLog log = new(reading, notifier);

    public async Task<ReadingStateVM?> SaveProgressAsync(Guid profileId, Guid bookId, ListeningUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var starts = false;
        var saved = await ChangeAsync(profileId, bookId, access, async book =>
        {
            var position = Math.Clamp(double.IsFinite(update.PositionSeconds) ? update.PositionSeconds : 0, 0, book.LengthSeconds);
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (book.Format != BookFormat.Audiobook) return (state, false);
            var now = EbookRules.ReadAt(update.SecondsAgo, DateTime.UtcNow);
            if (update.SecondsAgo > 0 && state?.LastReadAt > now) return (state, false);
            if (position < ListeningRules.MinimumSeconds && state is null or { IsFinished: true })
            {
                if (state != null) state.PlaybackSpeed = ListeningRules.Speed(update.PlaybackSpeed) ?? state.PlaybackSpeed;
                return (state, false);
            }

            if (state != null && ListeningRules.IsStillThere(state, position))
            {
                state.PlaybackSpeed = ListeningRules.Speed(update.PlaybackSpeed) ?? state.PlaybackSpeed;
                return (state, false);
            }

            var ended = ListeningRules.IsAtTheEnd(book, position);
            var wasFinished = state?.IsFinished ?? false;
            var joinsContinueListening = state is null or { IsHiddenFromContinue: true } || wasFinished;
            starts = state?.StartedAt == null;
            state ??= log.NewState(profileId, bookId);

            state.PositionSeconds = position;
            state.DeviceName = ReadingLog.DeviceName(update.DeviceName) ?? state.DeviceName;
            state.Progress = ListeningRules.ProgressAt(book, position);
            state.PlaybackSpeed = ListeningRules.Speed(update.PlaybackSpeed) ?? state.PlaybackSpeed;
            state.StartedAt ??= now;
            state.LastReadAt = now;
            state.UpdatedAt = now;
            state.IsHiddenFromContinue = false;

            var changesMark = await RecordAsync(profileId, book, state, update.DeviceName, ended, wasFinished, now, cancellationToken);
            return (state, changesMark || joinsContinueListening);
        }, cancellationToken);
        await TakeOffWatchlistAsync(profileId, bookId, saved, starts, cancellationToken);
        return saved;
    }

    public async Task<ReadingStateVM?> GetStateAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        await books.GetFactsAsync(bookId, access, cancellationToken) == null
            ? null
            : ListeningRules.Describe(bookId, await reading.GetStateAsync(profileId, bookId, cancellationToken));

    public async Task<ReadingStateVM?> SavePlaceAsync(Guid profileId, Guid bookId, ReadingUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var starts = false;
        var saved = await ChangeAsync(profileId, bookId, access, async book =>
        {
            var progress = EbookRules.Progress(update.Progress);
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            var wasFinished = state?.IsFinished ?? false;
            if (book.Format != BookFormat.EBook || EbookRules.SavesNothing(progress, state?.Locator != null, wasFinished)) return (state, false);

            var now = EbookRules.ReadAt(update.SecondsAgo, DateTime.UtcNow);
            if (update.SecondsAgo > 0 && state?.LastReadAt > now) return (state, false);

            var startsReading = state is null or { IsHiddenFromContinue: true } or { Locator: null } || wasFinished;
            starts = state?.StartedAt == null;
            state ??= log.NewState(profileId, bookId);
            state.Locator = update.Locator;
            state.DeviceName = ReadingLog.DeviceName(update.DeviceName) ?? state.DeviceName;
            state.Progress = progress;
            state.StartedAt ??= now;
            state.LastReadAt = now;
            state.UpdatedAt = now;
            state.IsHiddenFromContinue = false;

            var changesMark = await RecordAsync(profileId, book, state, update.DeviceName, progress >= EbookRules.FinishedFrom, wasFinished, now, cancellationToken);
            return (state, changesMark || startsReading);
        }, cancellationToken);
        await TakeOffWatchlistAsync(profileId, bookId, saved, starts, cancellationToken);
        return saved;
    }

    public Task<ReadingStateVM?> SetFinishedAsync(Guid profileId, Guid bookId, bool finished, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        MarkAsync(profileId, bookId, finished, notify: true, secondsAgo: null, access, cancellationToken);

    public Task<ReadingStateVM?> SetFinishedAgoAsync(Guid profileId, Guid bookId, bool finished, double secondsAgo, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        MarkAsync(profileId, bookId, finished, notify: true, secondsAgo, access, cancellationToken);

    public async Task<bool> SetSeriesFinishedAsync(Guid profileId, Guid seriesId, bool finished, BookFormat? format, Guid? throughBookId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await books.GetIdsToMarkAsync(profileId, seriesId, finished, format, throughBookId, access, cancellationToken) is not { } ids) return false;

        foreach (var id in ids) await MarkAsync(profileId, id, finished, notify: false, secondsAgo: null, access, cancellationToken);
        if (ids.Count > 0) await notifier.NotifyReadingStateChangedAsync(profileId, throughBookId ?? ids[^1]);
        return true;
    }

    private async Task<ReadingStateVM?> MarkAsync(Guid profileId, Guid bookId, bool finished, bool notify, double? secondsAgo, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        var saved = await ChangeAsync(profileId, bookId, access, async book =>
        {
            var now = EbookRules.ReadAt(secondsAgo, DateTime.UtcNow);
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (!finished && (state is null || ReadingLog.ChangedSince(state, secondsAgo, now))) return (state, false);

            state ??= log.NewState(profileId, bookId);
            if (finished) await log.CloseHistoryAsync(profileId, bookId, now, cancellationToken);
            if (finished != state.IsFinished) await MarkEditionsAsync(profileId, book, state, finished, now, cancellationToken);
            return (state, notify);
        }, cancellationToken);
        if (finished && saved != null) await TakeOffWatchlistAsync(profileId, bookId, saved, starts: false, cancellationToken);
        return saved;
    }

    public Task<ReadingStateVM?> StartOverAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, bookId, access, async book =>
        {
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (state == null) return (null, false);

            await log.CloseHistoryAsync(profileId, bookId, null, cancellationToken);
            if (state.IsFinished) await MarkEditionsAsync(profileId, book, state, finished: false, DateTime.UtcNow, cancellationToken);
            state.PositionSeconds = 0;
            state.Locator = null;
            state.Progress = 0;
            state.StartedAt = null;
            state.UpdatedAt = DateTime.UtcNow;
            return (state, true);
        }, cancellationToken);

    public Task<ReadingStateVM?> HideFromContinueListeningAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, bookId, access, async _ =>
        {
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (state != null) state.IsHiddenFromContinue = true;
            return (state, state != null);
        }, cancellationToken);

    public async Task<List<BookmarkVM>?> GetBookmarksAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        await books.GetFactsAsync(bookId, access, cancellationToken) == null ? null : await reading.GetBookmarksAsync(profileId, bookId, cancellationToken);

    public async Task<List<BookmarkVM>?> AddBookmarkAsync(Guid profileId, Guid bookId, double positionSeconds, string? note, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await books.GetFactsAsync(bookId, access, cancellationToken) is not { Format: BookFormat.Audiobook } book) return null;

        var position = Math.Clamp(double.IsFinite(positionSeconds) ? positionSeconds : 0, 0, book.LengthSeconds);
        await reading.AddBookmarkAsync(profileId, bookId, position, Note(note), cancellationToken);
        return await reading.GetBookmarksAsync(profileId, bookId, cancellationToken);
    }

    public Task<bool> UpdateBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, string? note, CancellationToken cancellationToken = default) =>
        reading.UpdateBookmarkAsync(profileId, bookId, bookmarkId, Note(note), cancellationToken);

    public Task<bool> RemoveBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, CancellationToken cancellationToken = default) =>
        reading.RemoveBookmarkAsync(profileId, bookId, bookmarkId, cancellationToken);

    public async Task<ReadingHistoryPageVM> GetHistoryAsync(Guid profileId, BookFormat? format, MediaAccessFilter access, bool canRemove, int skip, int take, CancellationToken cancellationToken = default)
    {
        var page = await books.GetHistoryAsync(profileId, format, access, Math.Max(0, skip), Math.Clamp(take, 1, 200), cancellationToken);
        page.CanRemove = canRemove;
        return page;
    }

    public async Task<RemovedHistoryVM> RemoveHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) =>
        new() { Removed = await reading.RemoveHistoryAsync(profileId, ids, cancellationToken) };

    private async Task<ReadingStateVM?> ChangeAsync(
        Guid profileId, Guid bookId, MediaAccessFilter access,
        Func<BookFacts, Task<(UserReadingState? State, bool Notify)>> change, CancellationToken cancellationToken)
    {
        if (await books.GetFactsAsync(bookId, access, cancellationToken) is not { } book) return null;

        return await log.SaveAsync(profileId, bookId, async () =>
        {
            var (state, notify) = await change(book);
            return (ListeningRules.Describe(bookId, state), notify);
        }, cancellationToken);
    }

    private async Task TakeOffWatchlistAsync(Guid profileId, Guid bookId, ReadingStateVM? saved, bool starts, CancellationToken cancellationToken)
    {
        var finished = saved?.IsFinished == true;
        if (!finished && !starts) return;
        await watchlist.TakeOffAsync(profileId, bookId, finished && await reading.SharesMarksAsync(profileId, cancellationToken), cancellationToken);
    }

    private async Task<bool> RecordAsync(
        Guid profileId, BookFacts book, UserReadingState state, string? deviceName, bool ended, bool wasFinished, DateTime now, CancellationToken cancellationToken)
    {
        var changesMark = ended != wasFinished;
        if (!ended || changesMark) await log.RecordHistoryAsync(state, deviceName, ended, now, cancellationToken);
        if (changesMark) await MarkEditionsAsync(profileId, book, state, ended, now, cancellationToken);
        return changesMark;
    }

    private async Task MarkEditionsAsync(Guid profileId, BookFacts book, UserReadingState state, bool finished, DateTime now, CancellationToken cancellationToken)
    {
        ReadingLog.Mark(state, finished, now);
        if (book.WorkId == null || !await reading.SharesMarksAsync(profileId, cancellationToken)) return;

        var known = (await reading.GetEditionStatesAsync(profileId, book, cancellationToken)).Where(s => s.MediaItemId != book.Id).ToDictionary(s => s.MediaItemId);
        foreach (var editionId in await reading.GetOtherEditionIdsAsync(book, cancellationToken))
        {
            if (!known.TryGetValue(editionId, out var other))
            {
                if (!finished) continue;
                other = log.NewState(profileId, editionId);
            }
            if (other.IsFinished != finished) ReadingLog.Mark(other, finished, now);
        }
    }

    internal static string? Note(string? note) =>
        note?.Trim() is { Length: > 0 } text ? text.Length > LongestNote ? text[..LongestNote] : text : null;
}
