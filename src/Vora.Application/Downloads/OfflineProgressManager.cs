using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Books;
using Vora.Application.Comics;
using Vora.Application.Media;
using Vora.Application.Media.ViewModels;
using Vora.Application.Podcasts;
using Vora.Application.Watchlist;
using Vora.Domain.Enums;

namespace Vora.Application.Downloads;

public sealed record OfflineReporter(Guid AccountId, Guid ProfileId, string? DeviceId, MediaAccessFilter Access, MusicAccessFilter Music);

public interface IOfflineProgressManager
{
    Task<OfflineProgressVM> SaveAsync(OfflineReporter reporter, OfflineProgressRequest request, CancellationToken cancellationToken = default);
}

public sealed class OfflineProgressManager(
    IOfflineRepository offline,
    IReadingManager books,
    IComicReadingManager comics,
    IAnnotationManager annotations,
    IMusicManager music,
    IPodcastManager podcasts,
    IWatchlistManager watchlist,
    IClientNotifier notifier,
    ILogger<OfflineProgressManager> logger) : IOfflineProgressManager
{
    public const int MostEntries = 500;
    public static readonly TimeSpan KeysKeptFor = TimeSpan.FromDays(180);
    private const double MostSecondsAgo = 365 * 24 * 60 * 60;

    public async Task<OfflineProgressVM> SaveAsync(OfflineReporter reporter, OfflineProgressRequest request, CancellationToken cancellationToken = default)
    {
        await offline.ForgetUsedKeysAsync(DateTime.UtcNow - KeysKeptFor, cancellationToken);
        var used = await offline.GetUsedKeysAsync(reporter.ProfileId, request.Entries.Select(e => e.Key).Distinct().ToList(), cancellationToken);
        var types = await offline.GetTypesAsync(request.Entries.Where(e => e.Kind == OfflineKind.Media).Select(e => e.Id).Distinct().ToList(), reporter.Access, cancellationToken);
        var device = reporter.DeviceId is { } deviceId ? await offline.GetDeviceAsync(deviceId, cancellationToken) : null;

        var answer = new OfflineProgressVM();
        var changesWatching = false;
        foreach (var entry in request.Entries.OrderByDescending(e => Ago(e.SecondsAgo)))
        {
            if (entry.Key == Guid.Empty)
            {
                answer.Results.Add(new OfflineEntryResultVM { Key = entry.Key, State = OfflineEntryState.Invalid });
                continue;
            }
            if (used.Contains(entry.Key))
            {
                answer.Results.Add(new OfflineEntryResultVM { Key = entry.Key, State = OfflineEntryState.Saved });
                continue;
            }

            try
            {
                var type = types.GetValueOrDefault(entry.Id);
                var state = entry.Kind switch
                {
                    OfflineKind.PodcastEpisode => await SavePodcastAsync(reporter, entry),
                    OfflineKind.Recording => OfflineEntryState.Saved,
                    _ when !types.ContainsKey(entry.Id) => OfflineEntryState.NotFound,
                    _ => type switch
                    {
                        OfflineTitleType.Ebook => await SaveEbookAsync(reporter, entry, cancellationToken),
                        OfflineTitleType.Audiobook => await SaveAudiobookAsync(reporter, entry, cancellationToken),
                        OfflineTitleType.Comic => await SaveComicAsync(reporter, entry, cancellationToken),
                        OfflineTitleType.Track => await SaveTrackAsync(reporter, entry),
                        OfflineTitleType.Video => await SaveVideoAsync(reporter, device?.Id, entry, cancellationToken),
                        _ => OfflineEntryState.Invalid
                    }
                };
                changesWatching |= state == OfflineEntryState.Saved && type == OfflineTitleType.Video;
                await offline.AddUsedKeyAsync(reporter.ProfileId, entry.Key, cancellationToken);
                used.Add(entry.Key);
                answer.Results.Add(new OfflineEntryResultVM { Key = entry.Key, State = state });
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not save what profile {ProfileId} did offline with {Id}.", reporter.ProfileId, entry.Id);
                if (answer.Results.Count == 0) answer.Results.Add(new OfflineEntryResultVM { Key = entry.Key, State = OfflineEntryState.Invalid });
                break;
            }
        }
        if (changesWatching) await notifier.NotifyUserMediaStateUpdatedAsync(reporter.ProfileId);
        return answer;
    }

    private async Task<OfflineEntryState> SaveEbookAsync(OfflineReporter reporter, OfflineProgressEntry entry, CancellationToken cancellationToken)
    {
        switch (entry.Action)
        {
            case OfflineAction.Place:
                if (entry.Locator is not { } locator || !EbookRules.IsLocator(locator) || entry.Progress is not { } progress) return OfflineEntryState.Invalid;
                var saved = await books.SavePlaceAsync(reporter.ProfileId, entry.Id, new ReadingUpdate(locator, progress, entry.DeviceName, Ago(entry.SecondsAgo)), reporter.Access, cancellationToken);
                return Answer(saved != null, saved?.LastListenedAt, entry);
            case OfflineAction.Annotation:
                if (entry.AnnotationKind is not { } kind) return OfflineEntryState.Invalid;
                var annotation = new NewAnnotation(kind, entry.Locator, entry.QuotedText, entry.Note, entry.Color);
                if (AnnotationManager.ProblemWith(annotation) != null) return OfflineEntryState.Invalid;
                return Found(await annotations.AddAsync(reporter.ProfileId, entry.Id, annotation, reporter.Access, cancellationToken) != null);
            default:
                return await MarkBookAsync(reporter, entry, cancellationToken);
        }
    }

    private async Task<OfflineEntryState> SaveAudiobookAsync(OfflineReporter reporter, OfflineProgressEntry entry, CancellationToken cancellationToken)
    {
        switch (entry.Action)
        {
            case OfflineAction.Place:
                if (Position(entry) is not { } position) return OfflineEntryState.Invalid;
                var saved = await books.SaveProgressAsync(reporter.ProfileId, entry.Id, new ListeningUpdate(position, null, entry.DeviceName, Ago(entry.SecondsAgo)), reporter.Access, cancellationToken);
                return Answer(saved != null, saved?.LastListenedAt, entry);
            case OfflineAction.Bookmark:
                if (Position(entry) is not { } place) return OfflineEntryState.Invalid;
                return Found(await books.AddBookmarkAsync(reporter.ProfileId, entry.Id, place, entry.Note, reporter.Access, cancellationToken) != null);
            default:
                return await MarkBookAsync(reporter, entry, cancellationToken);
        }
    }

    private async Task<OfflineEntryState> MarkBookAsync(OfflineReporter reporter, OfflineProgressEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Action == OfflineAction.Played) return OfflineEntryState.Saved;
        if (entry.Action is not (OfflineAction.Finished or OfflineAction.Unfinished)) return OfflineEntryState.Invalid;
        var finished = entry.Action == OfflineAction.Finished;
        var saved = await books.SetFinishedAgoAsync(reporter.ProfileId, entry.Id, finished, Ago(entry.SecondsAgo), reporter.Access, cancellationToken);
        return saved != null && saved.IsFinished != finished ? OfflineEntryState.Older : Found(saved != null);
    }

    private async Task<OfflineEntryState> SaveComicAsync(OfflineReporter reporter, OfflineProgressEntry entry, CancellationToken cancellationToken)
    {
        switch (entry.Action)
        {
            case OfflineAction.Place:
                if (entry.PageIndex is not >= 0) return OfflineEntryState.Invalid;
                var saved = await comics.SavePlaceAsync(reporter.ProfileId, entry.Id, new ComicPlaceUpdate(entry.PageIndex.Value, entry.DeviceName, Ago(entry.SecondsAgo)), reporter.Access, cancellationToken);
                return Answer(saved != null, saved?.LastReadAt, entry);
            case OfflineAction.Finished or OfflineAction.Unfinished:
                var finished = entry.Action == OfflineAction.Finished;
                var marked = await comics.SetFinishedAgoAsync(reporter.ProfileId, entry.Id, finished, Ago(entry.SecondsAgo), reporter.Access, cancellationToken);
                return marked != null && marked.IsFinished != finished ? OfflineEntryState.Older : Found(marked != null);
            case OfflineAction.Played:
                return OfflineEntryState.Saved;
            default:
                return OfflineEntryState.Invalid;
        }
    }

    private async Task<OfflineEntryState> SaveTrackAsync(OfflineReporter reporter, OfflineProgressEntry entry)
    {
        if (entry.Action != OfflineAction.Played) return entry.Action == OfflineAction.Place ? OfflineEntryState.Saved : OfflineEntryState.Invalid;
        if (Seconds(entry.PlayedSeconds) is not { } played) return OfflineEntryState.Invalid;
        var outcome = await music.RecordTrackPlayAsync(reporter.ProfileId, entry.Id, (int)Math.Min(played, MostSecondsAgo), entry.Completed, reporter.Music, playedAt: At(entry.SecondsAgo));
        return Found(outcome != RecordPlayOutcome.UnknownTrack);
    }

    private async Task<OfflineEntryState> SavePodcastAsync(OfflineReporter reporter, OfflineProgressEntry entry)
    {
        bool? played = entry.Action switch
        {
            OfflineAction.Finished => true,
            OfflineAction.Unfinished => false,
            _ => null
        };
        if (entry.Action == OfflineAction.Played) return OfflineEntryState.Saved;
        if (played == null && (entry.Action != OfflineAction.Place || Position(entry) == null)) return OfflineEntryState.Invalid;
        try
        {
            return await podcasts.SaveEpisodeStateAsync(reporter.ProfileId, entry.Id, Position(entry) ?? 0, played, At(entry.SecondsAgo)) ? OfflineEntryState.Saved : OfflineEntryState.Older;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or InvalidOperationException)
        {
            return OfflineEntryState.NotFound;
        }
    }

    private async Task<OfflineEntryState> SaveVideoAsync(OfflineReporter reporter, Guid? deviceRowId, OfflineProgressEntry entry, CancellationToken cancellationToken)
    {
        var at = At(entry.SecondsAgo);
        switch (entry.Action)
        {
            case OfflineAction.Place:
                if (Position(entry) is not { } position) return OfflineEntryState.Invalid;
                if (!await offline.SaveWatchPlaceAsync(reporter.ProfileId, entry.Id, position, at, cancellationToken)) return OfflineEntryState.Older;
                await watchlist.RemoveIfFinishedAsync(reporter.ProfileId, entry.Id);
                return OfflineEntryState.Saved;
            case OfflineAction.Finished or OfflineAction.Unfinished:
                var watched = entry.Action == OfflineAction.Finished;
                if (!await offline.MarkWatchedAsync(reporter.ProfileId, entry.Id, watched, at, cancellationToken)) return OfflineEntryState.Older;
                if (watched) await watchlist.RemoveIfFinishedAsync(reporter.ProfileId, entry.Id);
                return OfflineEntryState.Saved;
            case OfflineAction.Played:
                if (Seconds(entry.PlayedSeconds) is not { } played) return OfflineEntryState.Invalid;
                if (deviceRowId is not { } device) return OfflineEntryState.Saved;
                var started = At(Math.Max(Ago(entry.StartedSecondsAgo ?? entry.SecondsAgo + played), Ago(entry.SecondsAgo)));
                await offline.AddPlayAsync(reporter.AccountId, reporter.ProfileId, device, entry.Id, new OfflinePlay(started, at, played, Position(entry) ?? played), cancellationToken);
                return OfflineEntryState.Saved;
            default:
                return OfflineEntryState.Invalid;
        }
    }

    private static OfflineEntryState Answer(bool isFound, DateTime? lastReadAt, OfflineProgressEntry entry) =>
        !isFound ? OfflineEntryState.NotFound : lastReadAt > At(entry.SecondsAgo).AddSeconds(1) ? OfflineEntryState.Older : OfflineEntryState.Saved;

    private static OfflineEntryState Found(bool isFound) => isFound ? OfflineEntryState.Saved : OfflineEntryState.NotFound;

    private static double? Position(OfflineProgressEntry entry) => Seconds(entry.PositionSeconds);

    private static double? Seconds(double? value) => value is { } seconds && double.IsFinite(seconds) && seconds >= 0 ? seconds : null;

    private static double Ago(double secondsAgo) => double.IsFinite(secondsAgo) ? Math.Clamp(secondsAgo, 0, MostSecondsAgo) : 0;

    private static DateTime At(double secondsAgo) => DateTime.UtcNow.AddSeconds(-Ago(secondsAgo));
}
