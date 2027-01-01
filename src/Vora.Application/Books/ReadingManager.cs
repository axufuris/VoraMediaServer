using Vora.Application.Analysis;
using Vora.Application.Books.ViewModels;
using Vora.Application.Media;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books;

public sealed record ListeningUpdate(double PositionSeconds, double? PlaybackSpeed, string? DeviceName);

public interface IReadingManager
{
    Task<ReadingStateVM?> SaveProgressAsync(Guid profileId, Guid bookId, ListeningUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> SetFinishedAsync(Guid profileId, Guid bookId, bool finished, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> StartOverAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ReadingStateVM?> HideFromContinueListeningAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookmarkVM>?> GetBookmarksAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<List<BookmarkVM>?> AddBookmarkAsync(Guid profileId, Guid bookId, double positionSeconds, string? note, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> UpdateBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, string? note, CancellationToken cancellationToken = default);
    Task<bool> RemoveBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, CancellationToken cancellationToken = default);
    Task<ReadingHistoryPageVM> GetHistoryAsync(Guid profileId, MediaAccessFilter access, bool canRemove, int skip, int take, CancellationToken cancellationToken = default);
    Task<RemovedHistoryVM> RemoveHistoryAsync(Guid profileId, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}

public sealed class ReadingManager(IBookRepository books, IReadingStateRepository reading, IClientNotifier notifier) : IReadingManager
{
    private const int SaveAttempts = 3;
    private const int LongestNote = 2000;

    public Task<ReadingStateVM?> SaveProgressAsync(Guid profileId, Guid bookId, ListeningUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, bookId, access, async book =>
        {
            var position = Math.Clamp(double.IsFinite(update.PositionSeconds) ? update.PositionSeconds : 0, 0, book.LengthSeconds);
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (position < ListeningRules.MinimumSeconds && state is null or { IsFinished: true })
            {
                if (state != null) state.PlaybackSpeed = ListeningRules.Speed(update.PlaybackSpeed) ?? state.PlaybackSpeed;
                return (state, false);
            }

            var now = DateTime.UtcNow;
            var ended = ListeningRules.IsAtTheEnd(book, position);
            var wasFinished = state?.IsFinished ?? false;
            var joinsContinueListening = state is null or { IsHiddenFromContinue: true } || wasFinished;
            state ??= NewState(profileId, bookId);

            state.PositionSeconds = position;
            state.Progress = ListeningRules.ProgressAt(book, position);
            state.PlaybackSpeed = ListeningRules.Speed(update.PlaybackSpeed) ?? state.PlaybackSpeed;
            state.StartedAt ??= now;
            state.LastReadAt = now;
            state.UpdatedAt = now;
            state.IsHiddenFromContinue = false;

            var changesMark = ended != wasFinished;
            if (!ended || changesMark) await RecordHistoryAsync(profileId, book, state, update.DeviceName, ended, now, cancellationToken);
            if (changesMark) await MarkEditionsAsync(profileId, book, state, ended, now, cancellationToken);
            return (state, changesMark || joinsContinueListening);
        }, cancellationToken);

    public Task<ReadingStateVM?> SetFinishedAsync(Guid profileId, Guid bookId, bool finished, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, bookId, access, async book =>
        {
            var now = DateTime.UtcNow;
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (!finished && state is null) return (null, false);

            state ??= NewState(profileId, bookId);
            if (finished && await reading.GetOpenHistoryAsync(profileId, bookId, cancellationToken) is { } open)
            {
                open.FinishedAt = now;
                open.IsClosed = true;
            }
            if (finished != state.IsFinished) await MarkEditionsAsync(profileId, book, state, finished, now, cancellationToken);
            return (state, true);
        }, cancellationToken);

    public Task<ReadingStateVM?> StartOverAsync(Guid profileId, Guid bookId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, bookId, access, async book =>
        {
            var state = await reading.GetStateAsync(profileId, bookId, cancellationToken);
            if (state == null) return (null, false);

            if (await reading.GetOpenHistoryAsync(profileId, bookId, cancellationToken) is { } open) open.IsClosed = true;
            if (state.IsFinished) await MarkEditionsAsync(profileId, book, state, finished: false, DateTime.UtcNow, cancellationToken);
            state.PositionSeconds = 0;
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
        if (await books.GetFactsAsync(bookId, access, cancellationToken) is not { } book) return null;

        var position = Math.Clamp(double.IsFinite(positionSeconds) ? positionSeconds : 0, 0, book.LengthSeconds);
        await reading.AddBookmarkAsync(profileId, bookId, position, Note(note), cancellationToken);
        return await reading.GetBookmarksAsync(profileId, bookId, cancellationToken);
    }

    public Task<bool> UpdateBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, string? note, CancellationToken cancellationToken = default) =>
        reading.UpdateBookmarkAsync(profileId, bookId, bookmarkId, Note(note), cancellationToken);

    public Task<bool> RemoveBookmarkAsync(Guid profileId, Guid bookId, Guid bookmarkId, CancellationToken cancellationToken = default) =>
        reading.RemoveBookmarkAsync(profileId, bookId, bookmarkId, cancellationToken);

    public async Task<ReadingHistoryPageVM> GetHistoryAsync(Guid profileId, MediaAccessFilter access, bool canRemove, int skip, int take, CancellationToken cancellationToken = default)
    {
        var page = await books.GetHistoryAsync(profileId, access, Math.Max(0, skip), Math.Clamp(take, 1, 200), cancellationToken);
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

        for (var attempt = 1; ; attempt++)
        {
            var (state, notify) = await change(book);
            if (await reading.TrySaveAsync(cancellationToken))
            {
                if (notify) await notifier.NotifyReadingStateChangedAsync(profileId, bookId);
                return ListeningRules.Describe(bookId, state);
            }
            reading.Discard();
            if (attempt == SaveAttempts) throw new InvalidOperationException("The place in this book could not be saved.");
        }
    }

    private async Task RecordHistoryAsync(Guid profileId, BookFacts book, UserReadingState state, string? deviceName, bool ended, DateTime now, CancellationToken cancellationToken)
    {
        var entry = await reading.GetOpenHistoryAsync(profileId, book.Id, cancellationToken);
        if (entry == null)
        {
            entry = new ReadingHistoryEntry { ProfileId = profileId, MediaItemId = book.Id, StartedAt = now };
            reading.Add(entry);
        }
        entry.LastReadAt = now;
        entry.Progress = ended ? 1 : state.Progress;
        entry.DeviceName = deviceName is { Length: > 256 } ? deviceName[..256] : deviceName ?? entry.DeviceName;
        if (!ended) return;
        entry.FinishedAt = now;
        entry.IsClosed = true;
    }

    private async Task MarkEditionsAsync(Guid profileId, BookFacts book, UserReadingState state, bool finished, DateTime now, CancellationToken cancellationToken)
    {
        Mark(state, finished, now);
        if (book.WorkId == null) return;

        var known = (await reading.GetEditionStatesAsync(profileId, book, cancellationToken)).Where(s => s.MediaItemId != book.Id).ToDictionary(s => s.MediaItemId);
        foreach (var editionId in await reading.GetOtherEditionIdsAsync(book, cancellationToken))
        {
            if (!known.TryGetValue(editionId, out var other))
            {
                if (!finished) continue;
                other = NewState(profileId, editionId);
            }
            if (other.IsFinished != finished) Mark(other, finished, now);
        }
    }

    private UserReadingState NewState(Guid profileId, Guid bookId)
    {
        var state = new UserReadingState { ProfileId = profileId, MediaItemId = bookId };
        reading.Add(state);
        return state;
    }

    private static void Mark(UserReadingState state, bool finished, DateTime now)
    {
        state.IsFinished = finished;
        state.FinishedAt = finished ? now : null;
        state.UpdatedAt = now;
        if (finished) state.TimesFinished++;
    }

    private static string? Note(string? note) =>
        note?.Trim() is { Length: > 0 } text ? text.Length > LongestNote ? text[..LongestNote] : text : null;
}
