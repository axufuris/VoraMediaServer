using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Media;
using Vora.Application.Media.Dtos;
using Vora.Domain.Entities.Library;
using Vora.Application.Settings;
using Vora.Application.Tasks;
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
    Task<bool> HasProvidersAsync(CancellationToken cancellationToken = default);
    Task<OnlineMarkerOutcome> LookUpAsync(Guid mediaItemId, bool force, CancellationToken cancellationToken = default);
    Task<int> SyncAsync(Guid? libraryId, bool force, CancellationToken cancellationToken = default);
    Task<int> ShareAsync(CancellationToken cancellationToken = default);
    Task<bool> NeedsMarkersOnPlaybackAsync(Guid mediaItemId);
    Task FindOnPlaybackIfNeededAsync(Guid mediaItemId);
    Task<TimeSpan?> ScheduledSyncTimeAsync();
    Task<bool> IsSharingAsync(CancellationToken cancellationToken = default);
}

public class OnlineMarkerManager : IOnlineMarkerManager
{
    public const string EnabledSettingKey = "is_enabled";
    public const string PrioritySettingKey = "priority";
    public const string RefreshDaysSettingKey = "refresh_days";
    public const string SyncTimeSettingKey = "sync_time";

    private const int DefaultPriority = 100;
    private const int DefaultRefreshDays = 30;
    private const int ShareBatchSize = 200;
    private const int MaxShareBatches = 25;
    private static readonly TimeSpan DefaultSyncTime = new(3, 0, 0);

    private readonly IReadOnlyList<IMarkerProvider> _providers;
    private readonly IMediaRepository _mediaRepository;
    private readonly ISystemSettingsRepository _settings;
    private readonly IClientNotifier _notifier;
    private readonly ITaskQueueManager _taskQueue;
    private readonly ITaskProgressReporter _progress;
    private readonly ILogger<OnlineMarkerManager> _logger;

    public OnlineMarkerManager(
        IEnumerable<IMarkerProvider> providers,
        IMediaRepository mediaRepository,
        ISystemSettingsRepository settings,
        IClientNotifier notifier,
        ITaskQueueManager taskQueue,
        ITaskProgressReporter progress,
        ILogger<OnlineMarkerManager> logger)
    {
        _providers = providers.ToList();
        _mediaRepository = mediaRepository;
        _settings = settings;
        _notifier = notifier;
        _taskQueue = taskQueue;
        _progress = progress;
        _logger = logger;
    }

    public async Task<bool> HasProvidersAsync(CancellationToken cancellationToken = default) =>
        (await EnabledProvidersAsync()).Count > 0;

    public async Task<OnlineMarkerOutcome> LookUpAsync(Guid mediaItemId, bool force, CancellationToken cancellationToken = default)
    {
        var target = await _mediaRepository.GetOnlineMarkerTargetAsync(mediaItemId);
        if (target == null || !target.LooksUpOnline || target.AreMarkersLocked) return OnlineMarkerOutcome.Skipped;
        if (!force && target.OnlineMarkersCheckedAt != null) return OnlineMarkerOutcome.Skipped;

        var providers = await EnabledProvidersAsync();
        if (providers.Count == 0) return OnlineMarkerOutcome.Skipped;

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

        var online = OnlineMarkerMerge.FromSegments(segments, target.Duration);
        var stored = await _mediaRepository.GetMarkersAsync(mediaItemId);
        var hadOnline = stored.Any(m => m.Origin == MarkerOrigin.Online);

        if (online.Count == 0 && unavailable) return OnlineMarkerOutcome.Unavailable;

        if (online.Count > 0 || hadOnline)
        {
            var merged = OnlineMarkerMerge.WithOnline(stored, online);
            await _mediaRepository.ReplaceMarkersAsync(mediaItemId, merged, markAnalyzed: false);
            await _notifier.NotifyMediaAnalysisUpdatedAsync(mediaItemId);
        }

        await _mediaRepository.SetOnlineMarkersCheckedAtAsync(mediaItemId, DateTime.UtcNow);
        return online.Count > 0 ? OnlineMarkerOutcome.Found : OnlineMarkerOutcome.NotFound;
    }

    public async Task<int> SyncAsync(Guid? libraryId, bool force, CancellationToken cancellationToken = default)
    {
        if (!await HasProvidersAsync(cancellationToken)) return 0;

        var refreshDays = await RefreshDaysAsync();
        DateTime? checkedBefore = force ? DateTime.UtcNow : refreshDays > 0 ? DateTime.UtcNow.AddDays(-refreshDays) : null;
        var ids = await _mediaRepository.GetOnlineMarkerSyncTargetIdsAsync(libraryId, checkedBefore);
        if (ids.Count == 0) return 0;

        var titles = await _mediaRepository.GetDisplayTitlesByIdsAsync(ids);
        var found = 0;
        var done = 0;

        foreach (var id in ids)
        {
            cancellationToken.ThrowIfCancellationRequested();
            done++;
            _progress.Report($"Syncing online markers — {(titles.TryGetValue(id, out var title) ? title : "…")} ({done}/{ids.Count})");

            var outcome = await LookUpAsync(id, force: true, cancellationToken);
            if (outcome == OnlineMarkerOutcome.Found) found++;
            if (outcome == OnlineMarkerOutcome.Unavailable && !await AnyProviderAnswersAsync())
            {
                _logger.LogInformation("Stopped syncing online markers after {Done} of {Total} titles: no marker provider is answering.", done, ids.Count);
                break;
            }
        }

        _logger.LogInformation("Online marker sync looked up {Done} title(s) and found markers for {Found}.", done, found);
        return found;
    }

    public async Task<int> ShareAsync(CancellationToken cancellationToken = default)
    {
        var sharers = new List<(IMarkerProvider Provider, MarkerSharing Sharing)>();
        foreach (var provider in await EnabledProvidersAsync())
        {
            var sharing = await provider.GetSharingAsync(cancellationToken);
            if (sharing != MarkerSharing.Off) sharers.Add((provider, sharing));
        }
        if (sharers.Count == 0) return 0;

        var includeDetected = sharers.Any(s => s.Sharing == MarkerSharing.HandEditedAndDetected);
        var shared = 0;
        var attempted = new HashSet<Guid>();

        for (var batch = 0; batch < MaxShareBatches; batch++)
        {
            var candidates = (await _mediaRepository.GetMarkersToShareAsync(includeDetected, ShareBatchSize))
                .Where(c => attempted.Add(c.MarkerId))
                .ToList();
            if (candidates.Count == 0) break;

            var settled = new List<Guid>();
            var stop = false;
            foreach (var candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                _progress.Report($"Sharing markers ({shared + settled.Count + 1})");

                var request = new MarkerShareRequest { Media = QueryFor(candidate), Segment = SegmentFor(candidate) };
                var anyUnavailable = false;
                foreach (var (provider, sharing) in sharers)
                {
                    if (candidate.Origin == MarkerOrigin.Detected && sharing != MarkerSharing.HandEditedAndDetected) continue;
                    var status = await provider.ShareMarkerAsync(request, cancellationToken);
                    if (status == MarkerShareStatus.Unavailable) anyUnavailable = true;
                }

                if (anyUnavailable)
                {
                    stop = true;
                    break;
                }
                settled.Add(candidate.MarkerId);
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

    public async Task<bool> NeedsMarkersOnPlaybackAsync(Guid mediaItemId)
    {
        var target = await _mediaRepository.GetOnlineMarkerTargetAsync(mediaItemId);
        if (target == null || !target.FindMarkersOnPlayback || target.AreMarkersLocked) return false;
        if (!(target.IsMovie || target.IsEpisode) || !target.LibraryType.DetectsMarkers()) return false;

        return target.MarkerSource switch
        {
            MarkerSource.Off => false,
            MarkerSource.ServerDetection => target.MarkersAnalyzedAt == null,
            MarkerSource.OnlineOnly => target.OnlineMarkersCheckedAt == null,
            _ => target.OnlineMarkersCheckedAt == null || target.MarkersAnalyzedAt == null,
        };
    }

    public async Task FindOnPlaybackIfNeededAsync(Guid mediaItemId)
    {
        try
        {
            if (await NeedsMarkersOnPlaybackAsync(mediaItemId)) _taskQueue.QueueFindMarkersOnPlayback(mediaItemId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not check whether {MediaItemId} needs markers on playback.", mediaItemId);
        }
    }

    public async Task<TimeSpan?> ScheduledSyncTimeAsync()
    {
        var providers = await EnabledProvidersAsync();
        if (providers.Count == 0) return null;
        var configured = await _settings.GetPluginSettingAsync(providers[0].Id, SyncTimeSettingKey);
        return TimeSpan.TryParse(configured, CultureInfo.InvariantCulture, out var parsed) && parsed >= TimeSpan.Zero && parsed < TimeSpan.FromDays(1)
            ? parsed
            : DefaultSyncTime;
    }

    public async Task<bool> IsSharingAsync(CancellationToken cancellationToken = default)
    {
        foreach (var provider in await EnabledProvidersAsync())
        {
            if (await provider.GetSharingAsync(cancellationToken) != MarkerSharing.Off) return true;
        }
        return false;
    }

    public static MarkerLookupQuery QueryFor(OnlineMarkerTargetDto target) => new()
    {
        IsEpisode = target.IsEpisode,
        TmdbId = target.TmdbId,
        TvdbId = target.TvdbId,
        ImdbId = target.ImdbId,
        TvdbEpisodeId = target.EpisodeTvdbId,
        PreferTmdbNumbering = target.EpisodeOrder == EpisodeOrdering.Tmdb,
        Season = target.SeasonNumber,
        Episode = target.EpisodeNumber,
        Duration = target.Duration,
    };

    private static MarkerLookupQuery QueryFor(MarkerShareCandidateDto candidate) => new()
    {
        IsEpisode = candidate.IsEpisode,
        TmdbId = candidate.TmdbId,
        TvdbId = candidate.TvdbId,
        ImdbId = candidate.ImdbId,
        TvdbEpisodeId = candidate.EpisodeTvdbId,
        PreferTmdbNumbering = candidate.EpisodeOrder == EpisodeOrdering.Tmdb,
        Season = candidate.SeasonNumber,
        Episode = candidate.EpisodeNumber,
        Duration = candidate.Duration,
    };

    private static OnlineSegment SegmentFor(MarkerShareCandidateDto candidate)
    {
        var type = OnlineMarkerMerge.SegmentOf(candidate.Type) ?? OnlineSegmentType.Intro;
        var runsToEnd = type is OnlineSegmentType.Credits or OnlineSegmentType.Preview
            && candidate.Duration is { } duration
            && duration - candidate.End < TimeSpan.FromSeconds(1);
        return new OnlineSegment { Type = type, Start = candidate.Start, End = runsToEnd ? null : candidate.End };
    }

    private async Task<List<IMarkerProvider>> EnabledProvidersAsync()
    {
        var enabled = new List<(IMarkerProvider Provider, int Priority)>();
        foreach (var provider in _providers)
        {
            if (await _settings.GetPluginSettingAsync(provider.Id, EnabledSettingKey) == "false") continue;
            var priority = int.TryParse(await _settings.GetPluginSettingAsync(provider.Id, PrioritySettingKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                ? parsed
                : DefaultPriority;
            enabled.Add((provider, priority));
        }
        return enabled.OrderBy(p => p.Priority).ThenBy(p => p.Provider.Id, StringComparer.Ordinal).Select(p => p.Provider).ToList();
    }

    private async Task<int> RefreshDaysAsync()
    {
        var providers = await EnabledProvidersAsync();
        var days = new List<int>();
        foreach (var provider in providers)
        {
            var configured = await _settings.GetPluginSettingAsync(provider.Id, RefreshDaysSettingKey);
            days.Add(int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? Math.Max(0, parsed) : DefaultRefreshDays);
        }
        var positive = days.Where(d => d > 0).ToList();
        return positive.Count == 0 ? 0 : positive.Min();
    }

    private async Task<bool> AnyProviderAnswersAsync() =>
        (await EnabledProvidersAsync()).Any(p => !p.IsPaused);
}
