using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;
using Vora.Application.Watchlist;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Comics;

public sealed record ComicPlaceUpdate(int PageIndex, string? DeviceName, double? SecondsAgo = null);

public static class ComicReadingRules
{
    private const double ReadingAgainBefore = 0.5;

    public static double ProgressAt(int pageIndex, int pageCount) => pageCount <= 1 ? 1 : Math.Clamp((double)pageIndex / (pageCount - 1), 0, 1);

    public static bool IsTheEnd(int pageIndex, int pageCount) => pageCount > 0 && pageIndex >= pageCount - 1;

    public static bool SavesNothing(int pageIndex, int pageCount, bool hasPlace, bool isFinished)
    {
        if (IsTheEnd(pageIndex, pageCount)) return false;
        return isFinished ? pageIndex == 0 || ProgressAt(pageIndex, pageCount) >= ReadingAgainBefore : pageIndex == 0 && !hasPlace;
    }

    public static ComicReadingStateVM Describe(Guid issueId, UserReadingState? state) => state == null
        ? new ComicReadingStateVM { IssueId = issueId }
        : new ComicReadingStateVM
        {
            IssueId = issueId,
            PageIndex = state.PageIndex ?? 0,
            Progress = state.Progress,
            IsFinished = state.IsFinished,
            TimesFinished = state.TimesFinished,
            DeviceName = state.DeviceName,
            StartedAt = state.StartedAt,
            FinishedAt = state.FinishedAt,
            LastReadAt = state.LastReadAt
        };
}

public interface IComicReadingManager
{
    Task<ComicReadingStateVM?> GetStateAsync(Guid profileId, Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicReadingStateVM?> SavePlaceAsync(Guid profileId, Guid issueId, ComicPlaceUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicReadingStateVM?> SetFinishedAsync(Guid profileId, Guid issueId, bool finished, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicReadingStateVM?> SetFinishedAgoAsync(Guid profileId, Guid issueId, bool finished, double secondsAgo, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicReadingStateVM?> StartOverAsync(Guid profileId, Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<ComicReadingStateVM?> HideFromContinueReadingAsync(Guid profileId, Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default);
    Task<bool> SetSeriesFinishedAsync(Guid profileId, Guid seriesId, bool finished, Guid? throughIssueId, MediaAccessFilter access, CancellationToken cancellationToken = default);
}

public sealed class ComicReadingManager(IComicRepository comics, IReadingStateRepository reading, IReadingWatchlist watchlist, IClientNotifier notifier) : IComicReadingManager
{
    private readonly ReadingLog log = new(reading, notifier);

    public async Task<ComicReadingStateVM?> GetStateAsync(Guid profileId, Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        await comics.GetFactsAsync(issueId, access, cancellationToken) == null
            ? null
            : ComicReadingRules.Describe(issueId, await reading.GetStateAsync(profileId, issueId, cancellationToken));

    public async Task<ComicReadingStateVM?> SavePlaceAsync(Guid profileId, Guid issueId, ComicPlaceUpdate update, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        var starts = false;
        var saved = await ChangeAsync(profileId, issueId, access, async comic =>
        {
            var page = comic.PageCount > 0 ? Math.Clamp(update.PageIndex, 0, comic.PageCount - 1) : Math.Max(0, update.PageIndex);
            var state = await reading.GetStateAsync(profileId, issueId, cancellationToken);
            var wasFinished = state?.IsFinished ?? false;
            if (ComicReadingRules.SavesNothing(page, comic.PageCount, state?.PageIndex != null, wasFinished)) return (state, false);

            var now = EbookRules.ReadAt(update.SecondsAgo, DateTime.UtcNow);
            if (update.SecondsAgo > 0 && state?.LastReadAt > now) return (state, false);

            var startsReading = state is null or { IsHiddenFromContinue: true } or { PageIndex: null } || wasFinished;
            var ended = ComicReadingRules.IsTheEnd(page, comic.PageCount);
            starts = state?.StartedAt == null;
            state ??= log.NewState(profileId, issueId);
            state.PageIndex = page;
            state.DeviceName = ReadingLog.DeviceName(update.DeviceName) ?? state.DeviceName;
            state.Progress = ComicReadingRules.ProgressAt(page, comic.PageCount);
            state.StartedAt ??= now;
            state.LastReadAt = now;
            state.UpdatedAt = now;
            state.IsHiddenFromContinue = false;

            var changesMark = ended != wasFinished;
            if (!ended || changesMark) await log.RecordHistoryAsync(state, update.DeviceName, ended, now, cancellationToken);
            if (changesMark) ReadingLog.Mark(state, ended, now);
            return (state, changesMark || startsReading);
        }, cancellationToken);
        if (starts && saved != null) await watchlist.TakeComicOffAsync(profileId, issueId, cancellationToken);
        return saved;
    }

    public Task<ComicReadingStateVM?> SetFinishedAsync(Guid profileId, Guid issueId, bool finished, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        MarkIssueAsync(profileId, issueId, finished, secondsAgo: null, access, cancellationToken);

    public Task<ComicReadingStateVM?> SetFinishedAgoAsync(Guid profileId, Guid issueId, bool finished, double secondsAgo, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        MarkIssueAsync(profileId, issueId, finished, secondsAgo, access, cancellationToken);

    private async Task<ComicReadingStateVM?> MarkIssueAsync(Guid profileId, Guid issueId, bool finished, double? secondsAgo, MediaAccessFilter access, CancellationToken cancellationToken)
    {
        var saved = await ChangeAsync(profileId, issueId, access, async _ =>
        {
            var state = await reading.GetStateAsync(profileId, issueId, cancellationToken);
            var now = EbookRules.ReadAt(secondsAgo, DateTime.UtcNow);
            if (!finished && (state == null || ReadingLog.ChangedSince(state, secondsAgo, now))) return (state, false);

            state ??= log.NewState(profileId, issueId);
            if (finished) await log.CloseHistoryAsync(profileId, issueId, now, cancellationToken);
            if (state.IsFinished != finished) Mark(state, finished, now);
            return (state, true);
        }, cancellationToken);
        if (finished && saved != null) await watchlist.TakeComicOffAsync(profileId, issueId, cancellationToken);
        return saved;
    }

    public Task<ComicReadingStateVM?> StartOverAsync(Guid profileId, Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, issueId, access, async _ =>
        {
            var state = await reading.GetStateAsync(profileId, issueId, cancellationToken);
            if (state == null) return (null, false);

            var now = DateTime.UtcNow;
            await log.CloseHistoryAsync(profileId, issueId, null, cancellationToken);
            if (state.IsFinished) ReadingLog.Mark(state, finished: false, now);
            state.PageIndex = null;
            state.Progress = 0;
            state.StartedAt = null;
            state.UpdatedAt = now;
            return (state, true);
        }, cancellationToken);

    public Task<ComicReadingStateVM?> HideFromContinueReadingAsync(Guid profileId, Guid issueId, MediaAccessFilter access, CancellationToken cancellationToken = default) =>
        ChangeAsync(profileId, issueId, access, async comic =>
        {
            var lastRead = await comics.GetLastReadIssueAsync(profileId, comic.SeriesId, cancellationToken) ?? issueId;
            if (await reading.GetStateAsync(profileId, lastRead, cancellationToken) is { } last) last.IsHiddenFromContinue = true;
            return (await reading.GetStateAsync(profileId, issueId, cancellationToken), true);
        }, cancellationToken);

    public async Task<bool> SetSeriesFinishedAsync(Guid profileId, Guid seriesId, bool finished, Guid? throughIssueId, MediaAccessFilter access, CancellationToken cancellationToken = default)
    {
        if (await comics.GetIssueIdsAsync(seriesId, throughIssueId, access, cancellationToken) is not { } issues) return false;

        var saved = await log.SaveAsync(profileId, seriesId, async () =>
        {
            var now = DateTime.UtcNow;
            var states = (await reading.GetStatesAsync(profileId, issues, cancellationToken)).ToDictionary(s => s.MediaItemId);
            foreach (var id in issues)
            {
                if (!states.TryGetValue(id, out var state))
                {
                    if (!finished) continue;
                    state = log.NewState(profileId, id);
                }
                if (state.IsFinished != finished) Mark(state, finished, now);
            }
            if (finished) await reading.CloseHistoryAsync(profileId, issues, now, cancellationToken);
            return (true, true);
        }, cancellationToken);
        if (finished && saved) await watchlist.TakeComicOffAsync(profileId, seriesId, cancellationToken);
        return saved;
    }

    private static void Mark(UserReadingState state, bool finished, DateTime now)
    {
        ReadingLog.Mark(state, finished, now);
        if (finished) return;
        state.PageIndex = null;
        state.Progress = 0;
    }

    private async Task<ComicReadingStateVM?> ChangeAsync(
        Guid profileId, Guid issueId, MediaAccessFilter access,
        Func<ComicFacts, Task<(UserReadingState? State, bool Notify)>> change, CancellationToken cancellationToken)
    {
        if (await comics.GetFactsAsync(issueId, access, cancellationToken) is not { } comic) return null;
        return await log.SaveAsync(profileId, issueId, async () =>
        {
            var (state, notify) = await change(comic);
            return (ComicReadingRules.Describe(issueId, state), notify);
        }, cancellationToken);
    }
}
