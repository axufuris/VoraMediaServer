using Vora.Application.Analysis;
using Vora.Application.Devices;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Books;

internal sealed class ReadingLog(IReadingStateRepository reading, IClientNotifier notifier)
{
    private const int SaveAttempts = 3;
    private const int LongestDeviceName = 256;

    public async Task<T> SaveAsync<T>(Guid profileId, Guid changedId, Func<Task<(T Result, bool Notify)>> change, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            var (result, notify) = await change();
            if (await reading.TrySaveAsync(cancellationToken))
            {
                if (notify) await notifier.NotifyReadingStateChangedAsync(profileId, changedId);
                return result;
            }
            reading.Discard();
            if (attempt == SaveAttempts) throw new InvalidOperationException("The reading place could not be saved.");
        }
    }

    public UserReadingState NewState(Guid profileId, Guid itemId)
    {
        var state = new UserReadingState { ProfileId = profileId, MediaItemId = itemId };
        reading.Add(state);
        return state;
    }

    public async Task RecordHistoryAsync(UserReadingState state, string? deviceName, bool ended, DateTime now, CancellationToken cancellationToken)
    {
        var entry = await reading.GetOpenHistoryAsync(state.ProfileId, state.MediaItemId, cancellationToken);
        if (entry == null)
        {
            entry = new ReadingHistoryEntry { ProfileId = state.ProfileId, MediaItemId = state.MediaItemId, StartedAt = now };
            reading.Add(entry);
        }
        entry.LastReadAt = now;
        entry.Progress = ended ? 1 : state.Progress;
        entry.DeviceName = DeviceName(deviceName) ?? entry.DeviceName;
        if (!ended) return;
        entry.FinishedAt = now;
        entry.IsClosed = true;
    }

    public async Task CloseHistoryAsync(Guid profileId, Guid itemId, DateTime? finishedAt, CancellationToken cancellationToken)
    {
        if (await reading.GetOpenHistoryAsync(profileId, itemId, cancellationToken) is not { } open) return;
        open.FinishedAt = finishedAt;
        open.IsClosed = true;
    }

    public static void Mark(UserReadingState state, bool finished, DateTime now)
    {
        state.IsFinished = finished;
        state.FinishedAt = finished ? now : null;
        state.UpdatedAt = now;
        if (finished) state.TimesFinished++;
    }

    public static bool ChangedSince(UserReadingState state, double? secondsAgo, DateTime at) =>
        secondsAgo > 0 && (state.LastReadAt > at || state.FinishedAt > at);

    public static string? DeviceName(string? name)
    {
        var readable = DeviceDisplayName.For(name);
        return readable is { Length: > LongestDeviceName } ? readable[..LongestDeviceName] : readable;
    }
}
