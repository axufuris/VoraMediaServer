using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Downloads.Copies;
using Vora.Application.Media;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Enums;
using Vora.Infrastructure.Transcoding;

namespace Vora.Infrastructure.Workers;

public sealed class OfflineCopyWorker(
    IServiceScopeFactory scopes,
    IOfflineCopyEncoder encoder,
    IOfflineCopyFiles files,
    OfflineCopyReaders readers,
    TimeProvider clock,
    ILogger<OfflineCopyWorker> logger) : BackgroundService
{
    public const string CouldNotBeMade = "Vora could not make a smaller copy of this.";
    public const string FileIsGone = "The file can't be found. It may have been moved or its drive may be offline.";

    private const long KeepFreeBytes = 2_000_000_000;
    private static readonly TimeSpan BetweenLooks = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan BetweenCleanups = TimeSpan.FromMinutes(10);

    private DateTime _cleanedAt;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(BetweenLooks);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await LookAsync(stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "Could not look after the smaller copies for saving offline.");
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    internal async Task LookAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var copies = scope.ServiceProvider.GetRequiredService<IOfflineCopyRepository>();
        var all = await copies.GetAllAsync(cancellationToken);
        var now = clock.GetUtcNow().UtcDateTime;
        if (now - _cleanedAt >= BetweenCleanups)
        {
            _cleanedAt = now;
            foreach (var done in all.Where(copy => OfflineCopyUpkeep.IsDone(copy, now)).ToList()) await RemoveAsync(copies, all, done, cancellationToken);
            RemoveStrayFiles(all);
        }

        if (all.All(copy => copy.Status != OfflineCopyStatus.Waiting) || encoder.IsServerBusy()) return;

        var settings = await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
        if (settings.DisableVideoTranscoding || settings.OfflineCopyLimitGb <= 0) return;

        if (await NextAsync(copies, all, settings, cancellationToken) is { } next) await MakeAsync(scope.ServiceProvider, copies, next, settings, cancellationToken);
    }

    private async Task<OfflineCopy?> NextAsync(IOfflineCopyRepository copies, List<OfflineCopy> all, ServerSetting settings, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (OfflineCopyUpkeep.Next(all, OfflineCopyManager.LimitBytes(settings), files.FreeBytes(), KeepFreeBytes) is { } next) return next;
            if (all.FirstOrDefault(copy => copy.Status == OfflineCopyStatus.Ready && OfflineCopyUpkeep.IsCollected(copy) && !readers.IsOpen(copy.Id)) is not { } collected) return null;
            if (!await RemoveAsync(copies, all, collected, cancellationToken)) return null;
        }
    }

    private async Task MakeAsync(IServiceProvider services, IOfflineCopyRepository copies, OfflineCopy copy, ServerSetting settings, CancellationToken cancellationToken)
    {
        if (await copies.GetPartAsync(copy.MediaPartId, cancellationToken) is not { } part || !File.Exists(part.FilePath))
        {
            await EndAsync(services, copies, copy, FileIsGone, cancellationToken);
            return;
        }

        await ReadTurnAsync(services, part, cancellationToken);
        Directory.CreateDirectory(files.Folder);
        var partial = files.PartialPathOf(copy.Id);
        try
        {
            logger.LogInformation("Making a smaller copy ({Quality}) of {File} for saving offline.", copy.Quality, part.FilePath);
            var outcome = await encoder.EncodeAsync(copy.Id, part, copy.Quality, partial, settings, cancellationToken);
            if (outcome == OfflineCopyOutcome.GaveWay) return;
            if (outcome == OfflineCopyOutcome.Failed)
            {
                await EndAsync(services, copies, copy, CouldNotBeMade, cancellationToken);
                return;
            }

            await PrepareSubtitlesAsync(services, part, settings, cancellationToken);
            var path = files.PathOf(copy.Id);
            File.Move(partial, path, overwrite: true);
            var size = new FileInfo(path).Length;
            if (!await copies.FinishAsync(copy.Id, size, clock.GetUtcNow().UtcDateTime, cancellationToken))
            {
                Delete(path);
                return;
            }
            logger.LogInformation("The smaller copy of {File} is ready ({Megabytes:0} MB).", part.FilePath, size / 1_000_000d);
            await TellAsync(services, copies, copy.Id, copy.MediaItemId, cancellationToken);
        }
        finally
        {
            Delete(partial);
        }
    }

    private static async Task ReadTurnAsync(IServiceProvider services, MediaPart part, CancellationToken cancellationToken)
    {
        if (CoverImageTracks.MainVideoTrack(part.VideoTracks) is not { Rotation: null } video) return;
        var facts = await services.GetRequiredService<IMediaAnalyzerService>().ReadVideoStreamsAsync(part.FilePath, cancellationToken);
        video.Rotation = facts.FirstOrDefault(fact => fact.StreamIndex == video.StreamIndex)?.Rotation;
    }

    private async Task PrepareSubtitlesAsync(IServiceProvider services, MediaPart part, ServerSetting settings, CancellationToken cancellationToken)
    {
        var subtitles = services.GetRequiredService<ISubtitleExtractionService>();
        var folder = StreamManager.ResolveTempDirectory(settings);
        foreach (var track in OfflineCopyRules.EmbeddedText(part))
        {
            try
            {
                await subtitles.ExtractInBackgroundAsync(OfflineCopyRules.SourceOf(part, track), folder, part.Id, track.Id, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not read subtitle {TrackId} of {File} for a smaller copy.", track.Id, part.FilePath);
            }
        }
    }

    private async Task EndAsync(IServiceProvider services, IOfflineCopyRepository copies, OfflineCopy copy, string problem, CancellationToken cancellationToken)
    {
        await copies.FailAsync(copy.Id, problem, clock.GetUtcNow().UtcDateTime, cancellationToken);
        await TellAsync(services, copies, copy.Id, copy.MediaItemId, cancellationToken);
    }

    private static async Task TellAsync(IServiceProvider services, IOfflineCopyRepository copies, Guid copyId, Guid titleId, CancellationToken cancellationToken)
    {
        var notifier = services.GetRequiredService<IClientNotifier>();
        var asked = (await copies.GetAllAsync(cancellationToken)).FirstOrDefault(copy => copy.Id == copyId)?.Requests.Select(request => request.ProfileId).Distinct() ?? [];
        foreach (var profileId in asked) await notifier.NotifyDownloadReadyAsync(profileId, Vora.Application.Downloads.OfflineKind.Media, titleId);
    }

    private async Task<bool> RemoveAsync(IOfflineCopyRepository copies, List<OfflineCopy> all, OfflineCopy copy, CancellationToken cancellationToken)
    {
        if (readers.IsOpen(copy.Id) || !Delete(files.PathOf(copy.Id))) return false;
        await copies.RemoveAsync(copy.Id, cancellationToken);
        all.Remove(copy);
        return true;
    }

    private void RemoveStrayFiles(List<OfflineCopy> all)
    {
        if (!Directory.Exists(files.Folder)) return;
        var known = all.Select(copy => Path.GetFileName(files.PathOf(copy.Id))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var file in new DirectoryInfo(files.Folder).GetFiles())
        {
            if (file.Extension is not (OfflineCopyFiles.Extension or OfflineCopyFiles.PartialExtension) || known.Contains(file.Name)) continue;
            Delete(file.FullName);
        }
    }

    private bool Delete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not delete {Path} yet.", path);
            return false;
        }
    }
}
