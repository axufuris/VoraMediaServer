using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Application.Plugins;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Plugins.Dtos;
using Vora.Plugins.Interfaces;

namespace Vora.Application.Analysis.OnlineMarkers;

public enum OnlineMarkerOutcome
{
    Skipped,
    Found,
    NotFound,
    Unavailable
}

public interface IOnlineMarkerManager
{
    Task<OnlineMarkerOutcome> LookUpAsync(Guid mediaItemId, DateTime? askedBefore, CancellationToken cancellationToken = default);
    Task<int> SyncAsync(Guid? libraryId, CancellationToken cancellationToken = default);
    Task QueueSyncIfOnlineAsync(Guid libraryId, string? libraryName = null);
    Task<int> ShareAsync(CancellationToken cancellationToken = default);
    Task<bool> IsSharingAsync(CancellationToken cancellationToken = default);
    Task<bool> HasDailyWorkAsync(CancellationToken cancellationToken = default);
    Task FindOnPlaybackIfNeededAsync(Guid mediaItemId);
}

public class OnlineMarkerManager : IOnlineMarkerManager
{
    public const string PlaybackLibrariesCacheKey = "online-markers:find-on-playback";

    private const int ShareBatchSize = 200;
    private const int MaxShareBatches = 25;
    private const int UnavailableInARowBeforeStop = 20;
    private static readonly TimeSpan PlaybackLibrariesCacheTime = TimeSpan.FromMinutes(10);

    private readonly IReadOnlyList<IMarkerProvider> _providers;
    private readonly IMediaRepository _mediaRepository;
    private readonly ILibraryRepository _libraryRepository;
    private readonly ISystemSettingsRepository _settings;
    private readonly IClientNotifier _notifier;
    private readonly ITaskQueueManager _taskQueue;
    private readonly ITaskProgressReporter _progress;
    private readonly IMemoryCache _cache;
    private readonly ILogger<OnlineMarkerManager> _logger;

    public OnlineMarkerManager(
        IEnumerable<IMarkerProvider> providers,
        IMediaRepository mediaRepository,
        ILibraryRepository libraryRepository,
        ISystemSettingsRepository settings,
        IClientNotifier notifier,
        ITaskQueueManager taskQueue,
        ITaskProgressReporter progress,
        IMemoryCache cache,
        ILogger<OnlineMarkerManager> logger)
    {
        _providers = providers.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
        _mediaRepository = mediaRepository;
        _libraryRepository = libraryRepository;
        _settings = settings;
        _notifier = notifier;
        _taskQueue = taskQueue;
        _progress = progress;
        _cache = cache;
        _logger = logger;
    }

    public async Task<OnlineMarkerOutcome> LookUpAsync(Guid mediaItemId, DateTime? askedBefore, CancellationToken cancellationToken = default) =>
        await LookUpAsync(mediaItemId, askedBefore, await ProvidersOnAsync(), cancellationToken);

    public async Task<int> SyncAsync(Guid? libraryId, CancellationToken cancellationToken = default)
    {
        var providers = await ProvidersOnAsync();
        if (providers.Count == 0) return 0;

        var refreshDays = (await _settings.GetSettingsAsync()).OnlineMarkersRefreshDays;
        DateTime? askedBefore = refreshDays > 0 ? DateTime.UtcNow.AddDays(-refreshDays) : null;
        var ids = await _mediaRepository.GetOnlineMarkerSyncTargetIdsAsync(libraryId, askedBefore);
        if (ids.Count == 0) return 0;

        var titles = await _mediaRepository.GetDisplayTitlesByIdsAsync(ids);
        var found = 0;
        var done = 0;
        var unavailableInARow = 0;

        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            done++;
            _progress.Report($"Syncing online markers — {(titles.TryGetValue(id, out var title) ? title : "…")} ({done}/{ids.Count})");

            var outcome = await LookUpAsync(id, askedBefore, providers, cancellationToken);
            if (outcome == OnlineMarkerOutcome.Found) found++;
            if (outcome != OnlineMarkerOutcome.Unavailable)
            {
                if (outcome != OnlineMarkerOutcome.Skipped) unavailableInARow = 0;
                continue;
            }
            if (providers.All(p => p.IsPaused) || ++unavailableInARow >= UnavailableInARowBeforeStop)
            {
                _logger.LogInformation("Stopped syncing online markers after {Done} of {Total} titles: no marker provider is answering. The rest are asked on the next run.", done, ids.Count);
                break;
            }
        }

        _logger.LogInformation("Online marker sync looked up {Done} title(s) and found markers for {Found}.", done, found);
        return found;
    }

    public async Task<int> ShareAsync(CancellationToken cancellationToken = default)
    {
        var sharers = await SharersAsync(cancellationToken);
        if (sharers.Count == 0) return 0;

        var shared = 0;
        var attempted = new HashSet<(Guid, MarkerType, TimeSpan, TimeSpan)>();

        for (var batch = 0; batch < MaxShareBatches; batch++)
        {
            var candidates = (await _mediaRepository.GetMarkersToShareAsync(ShareBatchSize))
                .Where(c => attempted.Add((c.MediaItemId, c.Type, c.Start, c.End)))
                .ToList();
            if (candidates.Count == 0) break;

            var settled = new List<MarkerShareCandidateDto>();
            var stop = false;
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _progress.Report($"Sharing markers ({shared + settled.Count + 1})");

                var request = new MarkerShareRequest { Media = QueryFor(candidate.Title), Segment = SegmentFor(candidate) };
                foreach (var sharer in sharers)
                {
                    if (await sharer.ShareMarkerAsync(request, cancellationToken) == MarkerShareStatus.Unavailable) stop = true;
                }
                if (stop) break;
                settled.Add(candidate);
            }

            if (settled.Count > 0)
            {
                await _mediaRepository.MarkMarkersSharedAsync(settled, DateTime.UtcNow);
                shared += settled.Count;
            }
            if (stop)
            {
                _logger.LogInformation("Stopped sharing markers after {Shared}: a marker provider is not answering. The rest are sent on the next run.", shared);
                break;
            }
        }

        return shared;
    }

    public async Task QueueSyncIfOnlineAsync(Guid libraryId, string? libraryName = null)
    {
        if ((await ProvidersOnAsync()).Count == 0) return;
        if ((await LibraryMarkerSettingsAsync()).Any(l => l.Id == libraryId && l.LooksUpOnline))
        {
            _taskQueue.QueueSyncOnlineMarkers(libraryId, libraryName);
        }
    }

    public async Task<bool> IsSharingAsync(CancellationToken cancellationToken = default) =>
        (await SharersAsync(cancellationToken)).Count > 0;

    public async Task<bool> HasDailyWorkAsync(CancellationToken cancellationToken = default)
    {
        if ((await ProvidersOnAsync()).Count == 0) return false;
        return (await LibraryMarkerSettingsAsync()).Any(l => l.LooksUpOnline) || await IsSharingAsync(cancellationToken);
    }

    public async Task FindOnPlaybackIfNeededAsync(Guid mediaItemId)
    {
        try
        {
            if (!await AnyLibraryFindsOnPlaybackAsync()) return;

            var target = await _mediaRepository.GetOnlineMarkerTargetAsync(mediaItemId);
            if (target == null || !target.FindMarkersOnPlayback || !target.LooksUpOnline || target.AreMarkersLocked) return;
            if (target.OnlineMarkersCheckedAt != null || (await ProvidersOnAsync()).Count == 0) return;

            _taskQueue.QueueFindMarkersOnPlayback(mediaItemId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check whether {MediaItemId} needs markers on playback.", mediaItemId);
        }
    }

    public static MarkerLookupQuery QueryFor(MarkerTitleDto title) => new()
    {
        IsEpisode = title.IsEpisode,
        ExternalIds = title.ExternalIds,
        EpisodeIds = title.EpisodeIds,
        Season = title.SeasonNumber,
        Episode = title.EpisodeNumber,
        Numbering = title.EpisodeOrder == EpisodeOrdering.Tmdb ? EpisodeNumbering.Tmdb : EpisodeNumbering.Tvdb,
        Duration = title.HoldsSeveralEpisodes ? null : title.Duration,
        FilePath = title.FilePath,
    };

    private async Task<OnlineMarkerOutcome> LookUpAsync(Guid mediaItemId, DateTime? askedBefore, IReadOnlyList<IMarkerProvider> providers, CancellationToken cancellationToken)
    {
        if (providers.Count == 0) return OnlineMarkerOutcome.Skipped;

        var target = await _mediaRepository.GetOnlineMarkerTargetAsync(mediaItemId);
        if (target == null || !target.LooksUpOnline || target.AreMarkersLocked) return OnlineMarkerOutcome.Skipped;
        if (target.OnlineMarkersCheckedAt is { } askedAt && (askedBefore == null || askedAt >= askedBefore)) return OnlineMarkerOutcome.Skipped;
        if (target.Duration is not { } length || length <= TimeSpan.Zero) return OnlineMarkerOutcome.Skipped;

        var query = QueryFor(target);
        var segments = new List<OnlineSegment>();
        var unavailable = false;

        foreach (var provider in providers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            MarkerLookupResult result;
            try
            {
                result = await provider.FindMarkersAsync(query, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Marker provider {ProviderId} threw for {MediaItemId}.", provider.Id, mediaItemId);
                unavailable = true;
                continue;
            }

            if (result.Status == MarkerLookupStatus.Unavailable) unavailable = true;
            segments.AddRange(result.Segments.Where(s => segments.All(taken => taken.Type != s.Type)));
        }

        var online = OnlineMarkerMerge.FromSegments(segments, target.Duration).Where(m => target.Wants(m.Type) && target.TakesOnline(m.Type)).ToList();
        if (online.Count == 0 && unavailable) return OnlineMarkerOutcome.Unavailable;

        var title = Path.GetFileName(target.FilePath) ?? mediaItemId.ToString();
        if (online.Count > 0)
        {
            _logger.LogInformation("Online markers for {Title}: {Types}.", title, string.Join(", ", online.Select(m => m.Type)));
        }
        else
        {
            _logger.LogInformation("No online markers for {Title}.", title);
        }

        if (online.Count > 0)
        {
            var stored = await _mediaRepository.GetMarkersAsync(mediaItemId);
            await _mediaRepository.ReplaceMarkersAsync(mediaItemId, OnlineMarkerMerge.WithOnline(stored, online), markAnalyzed: false);
            await _notifier.NotifyMediaAnalysisUpdatedAsync(mediaItemId);
        }

        await _mediaRepository.SetOnlineMarkersCheckedAtAsync(mediaItemId, DateTime.UtcNow);
        return online.Count > 0 ? OnlineMarkerOutcome.Found : OnlineMarkerOutcome.NotFound;
    }

    private static OnlineSegment SegmentFor(MarkerShareCandidateDto candidate)
    {
        var type = OnlineMarkerMerge.SegmentOf(candidate.Type) ?? OnlineSegmentType.Intro;
        var runsToEnd = type is OnlineSegmentType.Credits or OnlineSegmentType.Preview
            && candidate.Title.Duration is { } duration
            && duration - candidate.End < TimeSpan.FromSeconds(1);
        return new OnlineSegment { Type = type, Start = candidate.Start, End = runsToEnd ? null : candidate.End };
    }

    private async Task<List<IMarkerProvider>> ProvidersOnAsync()
    {
        var on = new List<IMarkerProvider>();
        foreach (var provider in _providers)
        {
            if (await _settings.IsPluginOnAsync(provider.Id)) on.Add(provider);
        }
        return on;
    }

    private async Task<List<IMarkerSharing>> SharersAsync(CancellationToken cancellationToken)
    {
        var sharers = new List<IMarkerSharing>();
        foreach (var provider in await ProvidersOnAsync())
        {
            if (provider is IMarkerSharing sharer && await sharer.IsSharingAsync(cancellationToken)) sharers.Add(sharer);
        }
        return sharers;
    }

    private async Task<bool> AnyLibraryFindsOnPlaybackAsync() =>
        await _cache.GetOrCreateAsync(PlaybackLibrariesCacheKey, async entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = PlaybackLibrariesCacheTime;
            return (await LibraryMarkerSettingsAsync()).Any(l => l.FindMarkersOnPlayback && l.LooksUpOnline);
        });

    private Task<IEnumerable<LibraryMarkerSettingsDto>> LibraryMarkerSettingsAsync() =>
        _libraryRepository.GetAllProjectedAsync(l => new LibraryMarkerSettingsDto
        {
            Id = l.Id,
            Type = l.Type,
            MarkerSource = l.MarkerSource,
            EnableIntroDetection = l.EnableIntroDetection,
            EnableCreditsDetection = l.EnableCreditsDetection,
            FindMarkersOnPlayback = l.FindMarkersOnPlayback,
        });
}
