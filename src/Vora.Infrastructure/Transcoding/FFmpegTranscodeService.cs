using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Application.Streaming.Dtos;
using Vora.Application.Streaming.ViewModels;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Analysis;
using Vora.Infrastructure.Transcoding.Keyframes;
using Vora.Transcoding;

namespace Vora.Infrastructure.Transcoding;

public class FFmpegTranscodeService : ITranscodeService
{
    private const int SegmentSeconds = SegmentPlan.SegmentSeconds;
    private const double FallbackDurationSeconds = 4 * 60 * 60;
    private const double EncodingPathSeconds = 60 * SegmentSeconds;
    private const double BackwardRequestSeconds = 5 * SegmentSeconds;
    private static readonly TimeSpan KilledProcessExitWait = TimeSpan.FromSeconds(2);

    private static readonly ConcurrentDictionary<Guid, TranscodeProcess> _activeTranscodes = new();
    private static readonly ConcurrentDictionary<Guid, TranscodeContext> _transcodeContexts = new();
    private static readonly SemaphoreSlim _transcodeLock = new(1, 1);
    private static int _launchCounter;

    private readonly IServiceProvider _serviceProvider;
    private readonly IHardwareCapabilityService _hardware;
    private readonly IEncodeSlots _slots;
    private readonly ILogger<FFmpegTranscodeService> _logger;

    public FFmpegTranscodeService(IServiceProvider serviceProvider, IHardwareCapabilityService hardware, IEncodeSlots slots, ILogger<FFmpegTranscodeService> logger)
    {
        _serviceProvider = serviceProvider;
        _hardware = hardware;
        _slots = slots;
        _logger = logger;
    }

    /// <summary>The video encodes running now, other than the one for <paramref name="except"/> (a seek restarting a transcode doesn't count itself).</summary>
    internal static IReadOnlyList<RunningEncode> RunningEncodes(Guid except) =>
        _activeTranscodes
            .Where(running => running.Key != except && running.Value.EncodesVideo)
            .Select(running => new RunningEncode(running.Value.IsGpu))
            .ToList();

    public async Task<string> StartTranscodeSessionAsync(string sourceFilePath, string outputDirectory, PlaybackDecisionVM decision, CancellationToken cancellationToken = default)
    {
        using var scope = _serviceProvider.CreateScope();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();
        var settings = await settingsRepo.GetSettingsAsync();

        if (settings.DisableVideoTranscoding && decision.VideoStrategy == "Transcode")
        {
            throw new InvalidOperationException("Video stream transcoding is disabled on this server.");
        }

        if (!PlaybackArguments.CopiesVideo(decision) && HdrClassifier.HasNoKnownBaseLayer(decision.SourceHdrType))
        {
            await RecheckDynamicRangeAsync(sourceFilePath, decision, cancellationToken);
        }

        var targetDir = string.IsNullOrWhiteSpace(settings.TranscoderTempDirectory) ? outputDirectory : settings.TranscoderTempDirectory;
        if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

        var outputFileName = $"{decision.MediaItemId}.m3u8";
        var outputPath = Path.Combine(targetDir, outputFileName);

        var accelerator = settings.UseHardwareAcceleration
            ? await _hardware.ResolveAsync(settings.HardwareAccelerationType, settings.HardwareTranscodingDevice, cancellationToken)
            : null;

        if (decision.SourceDurationSeconds <= 0)
        {
            await MeasureUnknownDurationAsync(sourceFilePath, decision, cancellationToken);
        }
        var durationSeconds = decision.SourceDurationSeconds > 0 ? decision.SourceDurationSeconds : FallbackDurationSeconds;
        var plan = PlanSegments(sourceFilePath, decision, durationSeconds);
        int startSegment = plan.IndexAt(Math.Max(0, decision.StartPositionSeconds));

        TranscodeContext ctx;
        await _transcodeLock.WaitAsync(cancellationToken);
        try
        {
            bool encodesVideo = !PlaybackArguments.CopiesVideo(decision);
            // Held until LaunchFFmpegAsync has recorded the process, so a live TV start at the same moment sees it.
            using var slotHold = encodesVideo ? await _slots.HoldAsync(cancellationToken) : null;
            var slot = encodesVideo
                ? _slots.Assign(decision.MediaItemId, accelerator is not null && settings.UseHardwareEncoding, settings.MaxGpuTranscodes, settings.MaxCpuTranscodes)
                : new EncodeSlot(OnGpu: false, Refusal: null);
            if (slot.Refusal is { } refusal) throw new InvalidOperationException(refusal);

            await StopProcessAndCleanFilesAsync(decision.MediaItemId, targetDir);

            WriteVodPlaylist(outputPath, decision.MediaItemId, plan, startSegment);

            var hardware = accelerator is null || !encodesVideo ? null : new TranscodeHardware(accelerator, Encode: slot.OnGpu);
            if (!PlaybackArguments.CopiesVideo(decision) && PlaybackArguments.KeepsDynamicRange(decision.OutputHdrType) && PlaybackArguments.KeepsDynamicRange(decision.SourceHdrType) && !PlaybackArguments.KeepsHdr(decision, hardware))
            {
                _logger.LogInformation("{MediaItemId} was to keep {Hdr}, but this transcode runs on the CPU or a GPU without 10-bit HEVC, so it is tone-mapped to SDR H.264.",
                    decision.MediaItemId, decision.OutputHdrType);
            }
            ctx = new TranscodeContext(sourceFilePath, decision, targetDir, plan, startSegment, hardware);
            _transcodeContexts[decision.MediaItemId] = ctx;

            await LaunchFFmpegAsync(decision.MediaItemId, startSegment, settings);
        }
        finally
        {
            _transcodeLock.Release();
        }

        if (await WaitForSegmentSealedAsync(decision.MediaItemId, startSegment, ctx, TimeSpan.FromSeconds(30), cancellationToken))
        {
            // Not awaited: the player gets its playlist now; the probe only writes a log line.
            _ = LogFirstSegmentAsync(decision.MediaItemId, startSegment, SegmentFiles.SegmentPath(ctx.TargetDir, decision.MediaItemId, startSegment));
        }
        return outputPath;
    }

    /// <summary>
    /// Logs what the first segment of a start holds (codec, tag, profile, pixel format, size, audio start
    /// against video start) as <see cref="SegmentProbe"/> reads it, i.e. what the player is handed. Never throws.
    /// </summary>
    private async Task LogFirstSegmentAsync(Guid mediaItemId, int segment, string segmentPath)
    {
        try
        {
            var summary = await SegmentProbe.ProbeAsync(segmentPath, _logger);
            if (summary is not null) _logger.LogInformation("Segment {Segment} of {MediaItemId} as the player receives it: {Summary}", segment, mediaItemId, summary);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not log the first segment of {MediaItemId}.", mediaItemId);
        }
    }

    private async Task MeasureUnknownDurationAsync(string sourceFilePath, PlaybackDecisionVM decision, CancellationToken cancellationToken)
    {
        var measured = await SourceDuration.ProbeAsync(sourceFilePath, _logger, cancellationToken);
        if (measured is > 0)
        {
            _logger.LogInformation("Source duration unknown for {MediaItemId}; ffprobe measured {Seconds}s. Re-analyze the media to store it.",
                decision.MediaItemId, measured.Value);
            decision.SourceDurationSeconds = measured.Value;
            return;
        }

        _logger.LogWarning("Source duration unknown for {MediaItemId} and ffprobe could not measure it; using {Fallback}s placeholder. Re-analyze the media to populate Duration.",
            decision.MediaItemId, FallbackDurationSeconds);
    }

    private async Task RecheckDynamicRangeAsync(string sourceFilePath, PlaybackDecisionVM decision, CancellationToken cancellationToken)
    {
        var probe = await HdrClassifier.ProbeAsync(sourceFilePath, decision.SelectedVideoStreamIndex, _logger, cancellationToken);
        if (probe is null || string.Equals(probe.HdrType, decision.SourceHdrType, StringComparison.OrdinalIgnoreCase)) return;

        _logger.LogInformation("{MediaItemId} was scanned as {Scanned}, but its video is {Actual}; transcoding it as {Actual}.",
            decision.MediaItemId, decision.SourceHdrType, probe.HdrType ?? "SDR", probe.HdrType ?? "SDR");
        decision.SourceHdrType = probe.HdrType;
    }

    private SegmentPlan PlanSegments(string sourceFilePath, PlaybackDecisionVM decision, double durationSeconds)
    {
        if (decision.SourceDurationSeconds <= 0 || !PlaybackArguments.CopiesVideo(decision)) return SegmentPlan.Uniform(durationSeconds);

        var keyframes = KeyframeIndex.TryRead(sourceFilePath, decision.SelectedVideoStreamIndex ?? 0);
        var plan = keyframes is null ? null : SegmentPlan.FromKeyframes(keyframes, durationSeconds);
        if (plan is null)
        {
            _logger.LogInformation("No keyframe index for {MediaItemId}; copied video uses even {Seconds}-second segments.", decision.MediaItemId, SegmentSeconds);
            return SegmentPlan.Uniform(durationSeconds);
        }

        _logger.LogInformation("Copied video for {MediaItemId} is cut at its own keyframes: {Count} segments.", decision.MediaItemId, plan.Count);
        return plan;
    }

    public async Task<SegmentAvailability> EnsureSegmentAvailableAsync(Guid mediaItemId, int segmentIndex, CancellationToken cancellationToken = default)
    {
        if (!_transcodeContexts.TryGetValue(mediaItemId, out var ctx))
        {
            return SegmentAvailability.NotReady;
        }

        var availability = await EnsureSegmentAsync(mediaItemId, segmentIndex, ctx, cancellationToken);
        if (availability == SegmentAvailability.PastTheEnd && !ctx.ReportedPastTheEnd)
        {
            ctx.ReportedPastTheEnd = true;
            _logger.LogInformation("{MediaItemId} ends after segment {LastSegment} of the {PlannedSegments} planned; segment {SegmentIndex} and later are answered as past the end.",
                mediaItemId, ctx.FileEndsAfterSegment, ctx.Plan.Count, segmentIndex);
        }
        return availability;
    }

    private static bool IsPastTheEnd(TranscodeContext ctx, int segmentIndex) =>
        ctx.FileEndsAfterSegment is int last && segmentIndex > last;

    private async Task<SegmentAvailability> EnsureSegmentAsync(Guid mediaItemId, int segmentIndex, TranscodeContext ctx, CancellationToken cancellationToken)
    {

        // If the segment file is on disk AND sealed (FFmpeg has moved on),
        // serve it. The seal check is critical — if the file exists but
        // FFmpeg is mid-write, ASP.NET's Results.File picks up the current
        // size as Content-Length, then more bytes get appended while
        // streaming, producing "Response Content-Length mismatch: too many
        // bytes written" and a corrupt segment for the player.
        if (IsSegmentSealed(mediaItemId, segmentIndex, ctx))
        {
            return SegmentAvailability.Ready;
        }

        if (IsPastTheEnd(ctx, segmentIndex)) return SegmentAvailability.PastTheEnd;

        await ResumeAsync(mediaItemId, "the player asked for a segment it has not written yet");

        bool hasActiveProcess = IsEncoding(mediaItemId);
        if (!hasActiveProcess)
        {
            if (IsSegmentSealed(mediaItemId, segmentIndex, ctx)) return SegmentAvailability.Ready;
            if (IsPastTheEnd(ctx, segmentIndex)) return SegmentAvailability.PastTheEnd;
        }

        // What range is the current FFmpeg encoder targeting? It started at
        // ctx.CurrentStartSegment and is producing segments sequentially.
        // The leading edge on disk tells us where it's gotten to.
        int currentStart = ctx.CurrentStartSegment;
        int leadingEdge = SegmentFiles.ComputeLeadingEdge(mediaItemId, ctx.TargetDir);

        // If the requested segment is within the range the current encoder
        // will reach soon (start ≤ requested ≤ start+60, ≈4min of buffer),
        // just wait. Don't relaunch — multiple concurrent requests for
        // adjacent missing segments must not each trigger a relaunch.
        bool inEncodingPath = hasActiveProcess && segmentIndex >= currentStart
            && ctx.Plan.StartOf(segmentIndex) - ctx.Plan.StartOf(currentStart) <= EncodingPathSeconds;
        if (inEncodingPath)
        {
            if (await WaitForSegmentSealedAsync(mediaItemId, segmentIndex, ctx, TimeSpan.FromSeconds(15), cancellationToken))
            {
                return SegmentAvailability.Ready;
            }
            if (IsPastTheEnd(ctx, segmentIndex)) return SegmentAvailability.PastTheEnd;
        }

        // CRITICAL: protect resume-from-position from the player's initial
        // pre-seek probe. When the user resumes at 4:17 (segment 65),
        // FFmpeg launches at segment 65. Player loads the m3u8 and —
        // before its scheduled seekTo(260000) resolves — requests segment
        // 0 first as part of its initial buffer probe / manifest validate.
        // The naive seek-restart on backward requests would kill the
        // correctly-positioned FFmpeg and relaunch from 0, then again
        // from 65 when seekTo resolves, thrashing the encoder forever.
        //
        // Fix: until ANY segment has actually been served to the client
        // from this transcode context, treat backward requests as initial
        // probes and 404 them. The player will fail that fetch, process
        // its queued seekTo, and re-request the correct segment around
        // currentStart, which by then will be sealed. Once we've served
        // a segment, the player has begun real playback and any future
        // backward request is a legitimate user seek that deserves a
        // proper restart.
        bool isBackwardRequest = ctx.Plan.StartOf(currentStart) - ctx.Plan.StartOf(segmentIndex) > BackwardRequestSeconds;
        if (isBackwardRequest && ctx.HighestServedSegment < 0)
        {
            _logger.LogInformation("Suppressing pre-seek-probe restart for {MediaItemId} segment={SegmentIndex} currentStart={CurrentStart} (no segments served yet)",
                mediaItemId, segmentIndex, currentStart);
            return SegmentAvailability.NotReady;
        }

        // Far-forward seek (or genuine backward seek into untranscoded
        // region): kill the current encoder and relaunch FFmpeg seeking
        // to the requested segment's start time. This is how Plex/
        // Jellyfin handle seeks past the current encoding position.
        _logger.LogInformation("Seek-restart triggered for {MediaItemId} segment={SegmentIndex} currentStart={CurrentStart} leadingEdge={LeadingEdge}",
            mediaItemId, segmentIndex, currentStart, leadingEdge);

        await RelaunchAtSegmentAsync(mediaItemId, segmentIndex, cancellationToken);

        if (await WaitForSegmentSealedAsync(mediaItemId, segmentIndex, ctx, TimeSpan.FromSeconds(30), cancellationToken))
        {
            return SegmentAvailability.Ready;
        }
        return IsPastTheEnd(ctx, segmentIndex) ? SegmentAvailability.PastTheEnd : SegmentAvailability.NotReady;
    }

    private static bool IsSegmentSealed(Guid mediaItemId, int segmentIndex, TranscodeContext ctx)
    {
        var segmentPath = SegmentFiles.SegmentPath(ctx.TargetDir, mediaItemId, segmentIndex);
        if (ctx.Plan.FollowsKeyframes) SegmentFiles.PublishFinishedSegments(ctx.TargetDir, SegmentFiles.SegmentListPath(ctx.TargetDir, mediaItemId));
        return File.Exists(segmentPath);
    }

    private async Task<bool> WaitForSegmentSealedAsync(Guid mediaItemId, int segmentIndex, TranscodeContext ctx, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (ct.IsCancellationRequested) return false;
            if (IsSegmentSealed(mediaItemId, segmentIndex, ctx)) return true;
            if (!IsEncoding(mediaItemId))
            {
                // FFmpeg exited — give the OS a tick to flush, check once
                // more, then fail. Without this we'd race the buffer flush
                // on the very last segment of the movie.
                await Task.Delay(200, ct);
                return IsSegmentSealed(mediaItemId, segmentIndex, ctx);
            }
            await Task.Delay(150, ct);
        }
        return false;
    }

    public async Task StopTranscodeSessionAsync(Guid mediaItemId)
    {
        await _transcodeLock.WaitAsync();
        try
        {
            _transcodeContexts.TryRemove(mediaItemId, out var ctx);
            var targetDir = ctx?.TargetDir;
            if (string.IsNullOrEmpty(targetDir))
            {
                using var scope = _serviceProvider.CreateScope();
                var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();
                var settings = await settingsRepo.GetSettingsAsync();
                targetDir = string.IsNullOrWhiteSpace(settings.TranscoderTempDirectory)
                    ? "/transcode"
                    : settings.TranscoderTempDirectory;
            }
            await StopProcessAndCleanFilesAsync(mediaItemId, targetDir);
        }
        finally
        {
            _transcodeLock.Release();
        }
    }

    public int GetActiveTranscodeCount() => _activeTranscodes.Count;

    public TranscodeStatusDto? GetStatus(Guid mediaItemId)
    {
        if (!_transcodeContexts.TryGetValue(mediaItemId, out var ctx) || ctx.Summary is not { } summary) return null;

        var progress = ctx.Progress;
        return new TranscodeStatusDto(
            summary.VideoEncoder,
            summary.EncodeHardware,
            summary.DecodeHardwareName,
            summary.VideoBitrateKbps,
            summary.VideoPeakKbps,
            summary.ToneMapping,
            summary.AudioEncoder,
            summary.AudioChannels,
            summary.AudioBitrateKbps,
            progress?.Fps,
            progress?.Speed,
            IsEncoding(mediaItemId),
            ctx.RetriedOnCpu,
            _activeTranscodes.TryGetValue(mediaItemId, out var entry) && entry.Paused);
    }

    public bool IsMediaTranscoding(Guid mediaItemId) => _activeTranscodes.ContainsKey(mediaItemId);

    public void NotifySegmentServed(Guid mediaItemId, int segmentIndex)
    {
        if (_transcodeContexts.TryGetValue(mediaItemId, out var ctx))
        {
            ctx.LastActivityAt = DateTime.UtcNow;
            ctx.LastServedSegment = segmentIndex;
            if (segmentIndex > ctx.HighestServedSegment)
            {
                ctx.HighestServedSegment = segmentIndex;
            }
        }
    }

    public void TouchSession(Guid mediaItemId)
    {
        if (_transcodeContexts.TryGetValue(mediaItemId, out var ctx))
        {
            ctx.LastActivityAt = DateTime.UtcNow;
        }
    }

    public Task ThrottleAsync(CancellationToken cancellationToken = default) => ThrottleAsync(TranscodeHost.Detect(), cancellationToken);

    internal async Task ThrottleAsync(Vora.Transcoding.TranscodeHost host, CancellationToken cancellationToken)
    {
        if (_activeTranscodes.IsEmpty) return;

        var settings = await LoadSettingsAsync();
        bool pausable = host.HasJellyfinFfmpeg;
        foreach (var (mediaItemId, entry) in _activeTranscodes.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_transcodeContexts.TryGetValue(mediaItemId, out var ctx)) continue;

            bool canPause = pausable && settings.TranscoderThrottleBuffer > 0 && !PlaybackArguments.CopiesVideo(ctx.Decision);
            int leadingEdge = canPause ? SegmentFiles.FirstMissingSegment(mediaItemId, ctx.TargetDir, ctx.CurrentStartSegment) - 1 : -1;
            switch (TranscodeThrottle.Decide(settings.TranscoderThrottleBuffer, canPause, entry.Paused, ctx.Plan, ctx.LastServedSegment, leadingEdge))
            {
                case ThrottleStep.Pause:
                    await SetPausedAsync(mediaItemId, entry, pause: true,
                        $"it is {TranscodeThrottle.SecondsAhead(ctx.Plan, ctx.LastServedSegment, leadingEdge):0} s ahead of the player");
                    break;
                case ThrottleStep.Resume:
                    await SetPausedAsync(mediaItemId, entry, pause: false, "the player is catching up");
                    break;
            }
        }
    }

    private async Task ResumeAsync(Guid mediaItemId, string reason)
    {
        if (_activeTranscodes.TryGetValue(mediaItemId, out var entry) && entry.Paused)
        {
            await SetPausedAsync(mediaItemId, entry, pause: false, reason);
        }
    }

    private async Task SetPausedAsync(Guid mediaItemId, TranscodeProcess entry, bool pause, string reason)
    {
        await entry.Control.WaitAsync();
        try
        {
            if (entry.Paused == pause || entry.Stopping || entry.Process.HasExited) return;
            await entry.Process.StandardInput.WriteAsync(pause ? PauseKey : ResumeKey);
            await entry.Process.StandardInput.FlushAsync();
            entry.Paused = pause;
            _logger.LogInformation(pause ? "Paused the transcode of {MediaItemId}: {Reason}." : "Resumed the transcode of {MediaItemId}: {Reason}.", mediaItemId, reason);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
        {
            _logger.LogDebug(ex, "Could not {Action} the transcode of {MediaItemId}.", pause ? "pause" : "resume", mediaItemId);
        }
        finally
        {
            entry.Control.Release();
        }
    }

    private const string PauseKey = "p";
    private const string ResumeKey = "u";

    public async Task EvictIdleSessionsAsync(TimeSpan maxIdle)
    {
        var cutoff = DateTime.UtcNow - maxIdle;
        var stale = _transcodeContexts
            .Where(kv => kv.Value.LastActivityAt < cutoff)
            .Select(kv => kv.Key)
            .ToList();

        foreach (var mediaItemId in stale)
        {
            _logger.LogInformation("Evicting idle transcode session {MediaItemId} (no activity since cutoff).", mediaItemId);
            await StopTranscodeSessionAsync(mediaItemId);
        }
    }

    public async Task ReapOrphanedTranscodeFilesAsync(string targetDir, TimeSpan maxAge)
    {
        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir)) return;
        var cutoff = DateTime.UtcNow - maxAge;

        await _transcodeLock.WaitAsync();
        try
        {
            var playlists = Directory.EnumerateFiles(targetDir, "*.m3u8").ToList();
            foreach (var playlist in playlists)
            {
                var name = Path.GetFileNameWithoutExtension(playlist);
                if (name.StartsWith("_ffmpeg_")) continue;
                if (!Guid.TryParse(name, out var mediaItemId)) continue;
                if (_transcodeContexts.ContainsKey(mediaItemId) || _activeTranscodes.ContainsKey(mediaItemId)) continue;

                if (GetNewestArtifactWriteTimeUtc(targetDir, mediaItemId, playlist) > cutoff) continue;

                _logger.LogInformation("Reaping orphaned transcode artifacts for {MediaItemId} in {Dir}.", mediaItemId, targetDir);
                await StopProcessAndCleanFilesAsync(mediaItemId, targetDir);
            }
        }
        finally
        {
            _transcodeLock.Release();
        }
    }

    private static DateTime GetNewestArtifactWriteTimeUtc(string targetDir, Guid mediaItemId, string playlistPath)
    {
        var newest = File.GetLastWriteTimeUtc(playlistPath);
        foreach (var f in Directory.EnumerateFiles(targetDir, $"{mediaItemId}_*.ts"))
        {
            var written = File.GetLastWriteTimeUtc(f);
            if (written > newest) newest = written;
        }
        return newest;
    }

    private async Task RelaunchAtSegmentAsync(Guid mediaItemId, int newStartSegment, CancellationToken ct)
    {
        await _transcodeLock.WaitAsync(ct);
        try
        {
            if (!_transcodeContexts.TryGetValue(mediaItemId, out var ctx))
            {
                throw new InvalidOperationException("No transcode context to relaunch.");
            }

            // If another concurrent request already relaunched at or before
            // this segment, just let that run. Avoids thrash when the player
            // fires multiple parallel chunk requests after a seek.
            if (ctx.CurrentStartSegment == newStartSegment && _activeTranscodes.ContainsKey(mediaItemId))
            {
                return;
            }

            // Kill the existing process but DO NOT wipe existing .ts files —
            // they're already-encoded ranges the user may seek back to.
            await KillProcessOnlyAsync(mediaItemId);
            if (ctx.Plan.FollowsKeyframes) SegmentFiles.SettleUnfinishedSegments(mediaItemId, ctx.TargetDir);

            var settings = await LoadSettingsAsync();
            ctx.CurrentStartSegment = newStartSegment;
            ctx.LaunchedAt = DateTime.UtcNow;
            ctx.LastActivityAt = DateTime.UtcNow;
            await LaunchFFmpegAsync(mediaItemId, newStartSegment, settings);
        }
        finally
        {
            _transcodeLock.Release();
        }
    }

    private async Task StopProcessAndCleanFilesAsync(Guid mediaItemId, string? targetDir)
    {
        await KillProcessOnlyAsync(mediaItemId);

        if (string.IsNullOrEmpty(targetDir) || !Directory.Exists(targetDir)) return;

        try
        {
            var playlist = Path.Combine(targetDir, $"{mediaItemId}.m3u8");
            if (File.Exists(playlist))
            {
                try { File.Delete(playlist); } catch { /* keep going */ }
            }
            var ffmpegInternal = Path.Combine(targetDir, $"_ffmpeg_{mediaItemId}.m3u8");
            if (File.Exists(ffmpegInternal))
            {
                try { File.Delete(ffmpegInternal); } catch { /* keep going */ }
            }
            // FFmpeg HLS muxer with +temp_file writes to <name>.tmp first then renames
            var ffmpegInternalTmp = Path.Combine(targetDir, $"_ffmpeg_{mediaItemId}.m3u8.tmp");
            if (File.Exists(ffmpegInternalTmp))
            {
                try { File.Delete(ffmpegInternalTmp); } catch { /* keep going */ }
            }
            var segmentPrefix = $"{mediaItemId}_";
            foreach (var f in Directory.EnumerateFiles(targetDir, $"{segmentPrefix}*.ts"))
            {
                try { File.Delete(f); } catch { /* keep going */ }
            }
            foreach (var f in Directory.EnumerateFiles(targetDir, $"{segmentPrefix}*.ts.tmp"))
            {
                try { File.Delete(f); } catch { /* keep going */ }
            }
            foreach (var f in Directory.EnumerateFiles(targetDir, $"{segmentPrefix}*.m4s"))
            {
                try { File.Delete(f); } catch { /* keep going */ }
            }
            SegmentFiles.DeleteUnfinishedSegments(mediaItemId, targetDir);
            SegmentFiles.DeleteQuietly(SegmentFiles.SegmentListPath(targetDir, mediaItemId));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Failed to wipe transcode output for {MediaItemId} in {Dir}", mediaItemId, targetDir);
        }
    }

    private Task KillProcessOnlyAsync(Guid mediaItemId)
    {
        if (_activeTranscodes.TryRemove(mediaItemId, out var entry))
        {
            entry.Stopping = true;
            try
            {
                if (!entry.Process.HasExited)
                {
                    entry.Process.Kill(entireProcessTree: true);
                    entry.Process.WaitForExit(KilledProcessExitWait);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to kill FFmpeg process for {MediaItemId}.", mediaItemId);
            }
            finally
            {
                entry.Process.Dispose();
            }
        }
        return Task.CompletedTask;
    }

    private static void WriteVodPlaylist(string outputPath, Guid mediaItemId, SegmentPlan plan, int startSegment) =>
        File.WriteAllText(outputPath, VodPlaylist(mediaItemId, plan, startSegment));

    internal static string VodPlaylist(Guid mediaItemId, SegmentPlan plan, int startSegment)
    {
        var sb = new StringBuilder();
        sb.AppendLine("#EXTM3U");
        sb.AppendLine("#EXT-X-VERSION:6");
        sb.AppendLine($"#EXT-X-TARGETDURATION:{plan.TargetDuration}");
        sb.AppendLine("#EXT-X-PLAYLIST-TYPE:VOD");
        sb.AppendLine("#EXT-X-MEDIA-SEQUENCE:0");
        sb.AppendLine("#EXT-X-INDEPENDENT-SEGMENTS");
        // EXT-X-START tells the HLS player to begin playback at this
        // timeline offset. Without it, the player starts at position 0
        // and requests segment _0.ts first — which hangs forever when
        // FFmpeg launched at a non-zero startSegment (the user clicked
        // Resume). With it, hls.js / ExoPlayer fetch the segment at
        // startOffsetSeconds directly and skip the segment-0 probe.
        // PRECISE=YES means the player should not snap to a nearby
        // keyframe — every segment starts on one, forced by
        // force_key_frames when encoding and taken from the file's own
        // keyframes when copying, so PRECISE matches the actual content.
        if (startSegment > 0)
        {
            sb.AppendLine($"#EXT-X-START:TIME-OFFSET={plan.StartOf(startSegment).ToString("0.000", CultureInfo.InvariantCulture)},PRECISE=YES");
        }
        for (int i = 0; i < plan.Count; i++)
        {
            sb.AppendLine($"#EXTINF:{plan.DurationOf(i).ToString("0.000", CultureInfo.InvariantCulture)},");
            sb.AppendLine($"{mediaItemId}_{i}.ts");
        }
        sb.AppendLine("#EXT-X-ENDLIST");
        return sb.ToString();
    }

    private async Task<ServerSetting> LoadSettingsAsync()
    {
        using var scope = _serviceProvider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>().GetSettingsAsync();
    }

    private static bool IsEncoding(Guid mediaItemId) =>
        _activeTranscodes.ContainsKey(mediaItemId)
        || (_transcodeContexts.TryGetValue(mediaItemId, out var ctx) && ctx.RetryingOnCpu);

    private Task LaunchFFmpegAsync(Guid mediaItemId, int startSegment, ServerSetting settings)
    {
        if (!_transcodeContexts.TryGetValue(mediaItemId, out var ctx))
        {
            throw new InvalidOperationException("No transcode context to launch.");
        }

        var segmentPattern = Path.Combine(ctx.TargetDir, ctx.Plan.FollowsKeyframes ? $"{mediaItemId}_%d{SegmentFiles.UnfinishedSegmentExtension}" : $"{mediaItemId}_%d.ts");
        var internalPlaylist = ctx.Plan.FollowsKeyframes ? SegmentFiles.SegmentListPath(ctx.TargetDir, mediaItemId) : Path.Combine(ctx.TargetDir, $"_ffmpeg_{mediaItemId}.m3u8");
        var hardware = ctx.Hardware;
        var arguments = BuildFFmpegArguments(ctx.SourceFile, segmentPattern, internalPlaylist, ctx.Decision, settings, hardware, ctx.Plan.LaunchAt(startSegment), TranscodeHost.Detect());
        var launch = new TranscodeLaunch(Interlocked.Increment(ref _launchCounter), startSegment, hardware);
        ctx.LaunchId = launch.Id;
        ctx.Summary = TranscodeSummary.From(arguments);
        ctx.Progress = null;

        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            },
            EnableRaisingEvents = true
        };
        foreach (var arg in arguments) process.StartInfo.ArgumentList.Add(arg);

        var entry = new TranscodeProcess(process, isGpu: hardware?.Encode == true, encodesVideo: !PlaybackArguments.CopiesVideo(ctx.Decision));
        var stderrBuffer = new StringBuilder();
        process.ErrorDataReceived += (_, args) =>
        {
            if (args.Data == null) return;
            if (TranscodeProgress.TryRead(args.Data, out var fps, out var speed))
            {
                if (ctx.LaunchId == launch.Id) ctx.Progress = new TranscodeProgressReading(fps, speed);
                return;
            }
            lock (stderrBuffer) stderrBuffer.AppendLine(args.Data);
        };
        var cmdLine = $"ffmpeg {string.Join(" ", arguments)}";
        process.Exited += (_, _) => OnFFmpegExited(mediaItemId, entry, launch, stderrBuffer, cmdLine);

        process.Start();
        process.BeginErrorReadLine();
        _activeTranscodes[mediaItemId] = entry;
        _logger.LogInformation("FFmpeg transcode launched for {MediaItemId} startSegment={StartSegment}: {Command}",
            mediaItemId, startSegment, cmdLine);
        return Task.CompletedTask;
    }

    private void OnFFmpegExited(Guid mediaItemId, TranscodeProcess entry, TranscodeLaunch launch, StringBuilder stderrBuffer, string cmdLine)
    {
        int exitCode;
        try { exitCode = entry.Process.ExitCode; } catch (InvalidOperationException) { exitCode = -1; }
        bool failed = exitCode != 0 && !entry.Stopping;

        if (exitCode == 0 && !entry.Stopping
            && _transcodeContexts.TryGetValue(mediaItemId, out var finished) && finished.LaunchId == launch.Id)
        {
            RecordWhereTheFileEnds(mediaItemId, finished, launch.StartSegment);
        }

        TranscodeContext? retryContext = null;
        if (failed && launch.Hardware is not null
            && _transcodeContexts.TryGetValue(mediaItemId, out var ctx) && ctx.LaunchId == launch.Id)
        {
            retryContext = ctx;
            ctx.Hardware = null;
            ctx.RetryingOnCpu = true;
            ctx.RetriedOnCpu = true;
        }

        if (!_activeTranscodes.TryRemove(new KeyValuePair<Guid, TranscodeProcess>(mediaItemId, entry)))
        {
            if (retryContext is not null) retryContext.RetryingOnCpu = false;
            return;
        }

        if (failed)
        {
            string stderr;
            lock (stderrBuffer) stderr = stderrBuffer.ToString();
            _logger.LogError(
                "FFmpeg transcode exited with code {ExitCode} for {MediaItemId}. Command: {Command}\nStderr: {Stderr}",
                exitCode, mediaItemId, cmdLine, stderr);
        }
        entry.Process.Dispose();

        if (retryContext is not null)
        {
            _ = RetryOnCpuAsync(mediaItemId, launch, retryContext);
        }
    }

    private static void RecordWhereTheFileEnds(Guid mediaItemId, TranscodeContext ctx, int startSegment)
    {
        if (ctx.Plan.FollowsKeyframes) SegmentFiles.PublishFinishedSegments(ctx.TargetDir, SegmentFiles.SegmentListPath(ctx.TargetDir, mediaItemId));
        ctx.FileEndsAfterSegment = Math.Max(SegmentFiles.ComputeLeadingEdge(mediaItemId, ctx.TargetDir), startSegment - 1);
    }

    private async Task RetryOnCpuAsync(Guid mediaItemId, TranscodeLaunch launch, TranscodeContext ctx)
    {
        await _transcodeLock.WaitAsync();
        try
        {
            bool stillCurrent = _transcodeContexts.TryGetValue(mediaItemId, out var current)
                && ReferenceEquals(current, ctx)
                && ctx.LaunchId == launch.Id
                && !_activeTranscodes.ContainsKey(mediaItemId);
            if (!stillCurrent) return;

            if (ctx.Plan.FollowsKeyframes) SegmentFiles.SettleUnfinishedSegments(mediaItemId, ctx.TargetDir);
            var resumeAt = SegmentFiles.FirstMissingSegment(mediaItemId, ctx.TargetDir, launch.StartSegment);
            if (resumeAt >= ctx.Plan.Count) return;

            _logger.LogWarning("{Hardware} transcode failed for {MediaItemId}; retrying on the CPU from segment {Segment}.",
                HardwareArguments.Label(launch.Hardware?.Accelerator.Type ?? HardwareAccelerationType.Auto), mediaItemId, resumeAt);

            var settings = await LoadSettingsAsync();
            ctx.CurrentStartSegment = resumeAt;
            ctx.LaunchedAt = DateTime.UtcNow;
            await LaunchFFmpegAsync(mediaItemId, resumeAt, settings);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Could not restart the transcode for {MediaItemId} on the CPU.", mediaItemId);
        }
        finally
        {
            ctx.RetryingOnCpu = false;
            _transcodeLock.Release();
        }
    }

    internal static void PublishFinishedSegments(string targetDir, string segmentListPath) =>
        SegmentFiles.PublishFinishedSegments(targetDir, segmentListPath);

    internal static List<string> BuildFFmpegArguments(
        string sourceFile,
        string segmentPattern,
        string internalPlaylistPath,
        PlaybackDecisionVM decision,
        ServerSetting settings,
        Vora.Transcoding.TranscodeHardware? hardware,
        SegmentLaunch launch,
        Vora.Transcoding.TranscodeHost host) =>
        PlaybackArguments.Build(sourceFile, segmentPattern, internalPlaylistPath, decision, TranscodeOptions.From(settings), hardware, launch, host);

    internal static bool KeepsHdr(PlaybackDecisionVM decision, Vora.Transcoding.TranscodeHardware? hardware) =>
        PlaybackArguments.KeepsHdr(decision, hardware);

    internal static string? SubtitleInput(string? externalPath) => PlaybackArguments.SubtitleInput(externalPath);

    internal sealed record TranscodeHost(bool HasJellyfinFfmpeg, bool CanUseGpuHdrTonemap)
        : Vora.Transcoding.TranscodeHost(HasJellyfinFfmpeg, CanUseGpuHdrTonemap);

    internal sealed record TranscodeHardware(HardwareAccelerator Accelerator, bool Encode)
        : Vora.Transcoding.TranscodeHardware(Accelerator, Encode);

    private sealed record TranscodeLaunch(int Id, int StartSegment, TranscodeHardware? Hardware);

    private sealed class TranscodeProcess(Process process, bool isGpu, bool encodesVideo)
    {
        private volatile bool _stopping;
        private volatile bool _paused;

        public Process Process { get; } = process;
        public bool IsGpu { get; } = isGpu;
        public bool EncodesVideo { get; } = encodesVideo;
        public SemaphoreSlim Control { get; } = new(1, 1);
        public bool Stopping
        {
            get => _stopping;
            set => _stopping = value;
        }
        public bool Paused
        {
            get => _paused;
            set => _paused = value;
        }
    }

    private sealed class TranscodeContext
    {
        private volatile bool _retryingOnCpu;

        public TranscodeContext(string sourceFile, PlaybackDecisionVM decision, string targetDir, SegmentPlan plan, int currentStartSegment, TranscodeHardware? hardware)
        {
            Hardware = hardware;
            SourceFile = sourceFile;
            Decision = decision;
            TargetDir = targetDir;
            Plan = plan;
            CurrentStartSegment = currentStartSegment;
            LaunchedAt = DateTime.UtcNow;
            LastActivityAt = DateTime.UtcNow;
            HighestServedSegment = -1;
            LastServedSegment = -1;
        }
        public string SourceFile { get; }
        public PlaybackDecisionVM Decision { get; }
        public string TargetDir { get; }
        public SegmentPlan Plan { get; }
        public int CurrentStartSegment { get; set; }
        public TranscodeHardware? Hardware { get; set; }
        public int LaunchId { get; set; }
        public TranscodeSummary? Summary { get; set; }
        public TranscodeProgressReading? Progress { get; set; }
        public bool RetriedOnCpu { get; set; }
        public bool RetryingOnCpu
        {
            get => _retryingOnCpu;
            set => _retryingOnCpu = value;
        }
        public DateTime LaunchedAt { get; set; }
        public DateTime LastActivityAt { get; set; }
        // Highest .ts segment index the chunk handler has actually served
        // to the client. -1 means nothing has been served yet — which lets
        // us distinguish player initial-probe requests for segment 0
        // (suppress) from a real user seek backward (allow restart).
        public int HighestServedSegment { get; set; }
        public int LastServedSegment { get; set; }
        public int? FileEndsAfterSegment { get; set; }
        public bool ReportedPastTheEnd { get; set; }
    }
}
