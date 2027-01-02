using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Settings;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;
using Vora.Transcoding;

namespace Vora.Application.Iptv;

public interface IDvrRecordingService
{
    Task<bool> StartRecordingAsync(Guid sessionId);
    Task ResumeRecordingAsync(Guid sessionId);
    Task StopRecordingAsync(Guid sessionId);
    Task StopEarlyAsync(Guid sessionId);
}

public class DvrRecordingService : IDvrRecordingService
{
    private sealed class ActiveRecording : IDisposable
    {
        private readonly object _gate = new();
        private readonly ILogger _logger;
        private Process? _process;
        private bool _stopRequested;
        private bool _stoppedByViewer;

        public ActiveRecording(ILogger logger) => _logger = logger;

        public CancellationTokenSource Cts { get; } = new();

        public TaskCompletionSource Ended { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public DvrStreamRuns Runs { get; } = new();

        public long BytesBeforeRestart { get; init; }

        public bool CutShortByRestart { get; init; }

        public bool StopRequested
        {
            get { lock (_gate) { return _stopRequested; } }
        }

        public bool StoppedByViewer
        {
            get { lock (_gate) { return _stoppedByViewer; } }
        }

        public void AttachProcess(Process process)
        {
            lock (_gate)
            {
                _process = process;
            }
        }

        public void EndCurrentProcess()
        {
            lock (_gate)
            {
                KillAndDisposeLocked();
            }
        }

        public void RequestStop(bool byViewer)
        {
            lock (_gate)
            {
                if (_stopRequested) return;
                _stopRequested = true;
                _stoppedByViewer = byViewer;
            }

            try
            {
                Cts.Cancel();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            lock (_gate)
            {
                KillAndDisposeLocked();
            }
        }

        private void KillAndDisposeLocked()
        {
            var process = _process;
            if (process is null) return;
            _process = null;

            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[DVR] Failed to kill ffmpeg process during teardown.");
            }

            process.Dispose();
        }

        public void Dispose()
        {
            EndCurrentProcess();
            Cts.Dispose();
        }
    }

    private static readonly TimeSpan StopWait = TimeSpan.FromSeconds(30);
    private const int LoggedErrorLength = 1500;
    private const long SmallestKeptRecordingBytes = 5 * 1024 * 1024;
    private static readonly TimeSpan UnreachableAfterRestartDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MissingFileWait = TimeSpan.FromHours(1);
    private const string EndedEarlyReason = "Stream exited prematurely or generated empty file.";
    public const string KeptEndingReason = "The channel's stream kept ending after a few seconds, so the recording stopped.";
    public const string InterruptedReason = "The server stopped during the recording, and too little had been recorded to keep.";
    public const string CutShortReason = "The server restarted during this recording, so part of it is missing.";
    public const string StoppedBeforeRecordingReason = "Stopped before anything was recorded.";

    private readonly ConcurrentDictionary<Guid, ActiveRecording> _activeRecordings = new();
    private readonly ConcurrentDictionary<string, Guid> _outputPaths = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _missingFiles = new();
    private readonly IServiceProvider _serviceProvider;
    private readonly ITunerRegistry _tunerRegistry;
    private readonly ILiveInputResolver _liveInputs;
    private readonly StoragePathsOptions _storagePaths;
    private readonly ILogger<DvrRecordingService> _logger;
    private readonly TimeProvider _clock;

    public DvrRecordingService(IServiceProvider serviceProvider, ITunerRegistry tunerRegistry, ILiveInputResolver liveInputs, IOptions<StoragePathsOptions> storagePaths, ILogger<DvrRecordingService> logger, TimeProvider? clock = null)
    {
        _serviceProvider = serviceProvider;
        _tunerRegistry = tunerRegistry;
        _liveInputs = liveInputs;
        _storagePaths = storagePaths.Value;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    private static string DvrLeaseKey(Guid sessionId) => $"dvr:{sessionId}";

    public async Task<bool> StartRecordingAsync(Guid sessionId)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();

        var session = await repo.GetSessionByIdAsync(sessionId);
        if (session == null || session.Schedule?.Channel?.StreamUrl == null)
        {
            await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Failed, errorMessage: "Invalid session or missing stream URL.");
            return false;
        }

        var user = await repo.GetUserWithQuotaAsync(session.Schedule.UserId);
        if (user.DvrStorageQuotaBytes > 0)
        {
            long currentUsage = await repo.GetDvrUsageBytesAsync(user.Id);
            if (currentUsage >= user.DvrStorageQuotaBytes)
            {
                await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Failed, errorMessage: "DVR Storage Quota exceeded.");
                return false;
            }
        }

        var settingsRepo = scope.ServiceProvider.GetRequiredService<Vora.Application.Settings.ISystemSettingsRepository>();
        var settings = await settingsRepo.GetSettingsAsync();

        string dvrBaseDir = Vora.Application.Settings.StorageRoots.IptvDvr(_storagePaths, settings.DvrStoragePath);
        if (!Directory.Exists(dvrBaseDir)) Directory.CreateDirectory(dvrBaseDir);

        var activeRec = new ActiveRecording(_logger);
        if (!_activeRecordings.TryAdd(sessionId, activeRec))
        {
            activeRec.Dispose();
            _logger.LogWarning($"[DVR] Recording session {sessionId} is already active.");
            return false;
        }

        string? outputPath = null;
        var launched = false;
        try
        {
            var (upstream, secret) = await ResolveUpstreamAsync(scope.ServiceProvider, repo, session.Schedule.Channel);
            if (!await TryAcquireTunerAsync(sessionId, session.Schedule.Channel.PlaylistId, repo))
            {
                _logger.LogWarning($"[DVR] No tuners available on playlist for session {sessionId}. Marking as conflict.");
                await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Conflict, errorMessage: "No tuners available at start time.");
                return false;
            }

            outputPath = DvrRecordingFileName.PickPath(dvrBaseDir, session.Title, DateTime.UtcNow, path => _outputPaths.TryAdd(path, sessionId));
            var recordingTo = outputPath;
            await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Recording, outputPath: recordingTo);
            _ = Task.Run(() => RecordingLoopAsync(sessionId, upstream, secret, recordingTo, session.EndTime, activeRec));
            launched = true;
        }
        catch (IptvSourceException ex)
        {
            _logger.LogWarning("[DVR] Session {SessionId} can't reach its provider: {Error}", sessionId, ex.Message);
            await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Failed, errorMessage: ex.Message);
            return false;
        }
        finally
        {
            if (!launched)
            {
                if (outputPath is not null) _outputPaths.TryRemove(outputPath, out _);
                Abandon(sessionId, activeRec);
            }
        }

        await scope.ServiceProvider.GetRequiredService<IClientNotifier>().NotifyDvrSessionsUpdatedAsync();
        return true;
    }

    public async Task ResumeRecordingAsync(Guid sessionId)
    {
        if (_activeRecordings.ContainsKey(sessionId)) return;

        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
        if ((await repo.GetSessionByIdAsync(sessionId))?.OutputFilePath is not { Length: > 0 } outputPath) return;
        if (IsWaitingForFile(sessionId, outputPath) || !File.Exists(outputPath)) return;

        var activeRec = new ActiveRecording(_logger) { CutShortByRestart = true, BytesBeforeRestart = new FileInfo(outputPath).Length };
        if (!_activeRecordings.TryAdd(sessionId, activeRec))
        {
            activeRec.Dispose();
            return;
        }

        var launched = false;
        try
        {
            launched = await TryRelaunchAsync(sessionId, outputPath, activeRec);
        }
        catch (IptvSourceException ex)
        {
            _logger.LogWarning("[DVR] Session {SessionId} can't reach its provider to go on after the restart, trying again shortly: {Error}", sessionId, ex.Message);
        }
        finally
        {
            if (!launched) Abandon(sessionId, activeRec);
        }

        if (launched) await scope.ServiceProvider.GetRequiredService<IClientNotifier>().NotifyDvrSessionsUpdatedAsync();
    }

    private async Task<bool> TryRelaunchAsync(Guid sessionId, string outputPath, ActiveRecording activeRec)
    {
        using var scope = _serviceProvider.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
        var session = await repo.GetSessionByIdAsync(sessionId);
        if (session is not { Status: IptvRecordingSessionStatus.Recording, Schedule.Channel.StreamUrl: not null }) return false;

        var (upstream, secret) = await ResolveUpstreamAsync(scope.ServiceProvider, repo, session.Schedule.Channel);
        if (!await TryAcquireTunerAsync(sessionId, session.Schedule.Channel.PlaylistId, repo))
        {
            _logger.LogWarning("[DVR] No tuner is free for session {SessionId} to go on after the restart, trying again shortly.", sessionId);
            return false;
        }

        await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Recording, errorMessage: CutShortReason);
        _logger.LogInformation("[DVR] Recording the rest of session {SessionId}, which a restart interrupted.", sessionId);
        _outputPaths.TryAdd(outputPath, sessionId);
        _ = Task.Run(() => RecordingLoopAsync(sessionId, upstream, secret, outputPath, session.EndTime, activeRec));
        return true;
    }

    private static async Task<(IptvUpstream Upstream, string? Secret)> ResolveUpstreamAsync(IServiceProvider services, IIptvRepository repo, IptvChannel scheduled)
    {
        var channel = await repo.GetChannelWithPlaylistAsync(scheduled.Id) ?? scheduled;
        var resolver = services.GetRequiredService<IIptvUpstreamResolver>();
        IptvPlaylist? playlist = channel.Playlist;
        return (resolver.Resolve(playlist, channel), playlist is null ? null : resolver.PasswordFor(playlist));
    }

    private async Task<bool> TryAcquireTunerAsync(Guid sessionId, Guid playlistId, IIptvRepository repo) =>
        _tunerRegistry.TryAcquire(playlistId, await repo.GetConnectionLimitAsync(playlistId), DvrLeaseKey(sessionId), TunerLeaseKind.Dvr);

    private void Abandon(Guid sessionId, ActiveRecording activeRec)
    {
        _tunerRegistry.Release(DvrLeaseKey(sessionId));
        _activeRecordings.TryRemove(sessionId, out _);
        activeRec.Dispose();
        activeRec.Ended.TrySetResult();
    }

    private bool IsWaitingForFile(Guid sessionId, string outputPath)
    {
        if (File.Exists(outputPath))
        {
            _missingFiles.TryRemove(sessionId, out _);
            return false;
        }

        var now = _clock.GetUtcNow();
        if (_missingFiles.TryAdd(sessionId, now))
        {
            _logger.LogWarning("[DVR] The file of recording session {SessionId} can't be found. Waiting for it in case the recordings folder isn't connected yet: {Path}", sessionId, outputPath);
        }

        return !Directory.Exists(Path.GetDirectoryName(outputPath)) || now - _missingFiles.GetValueOrDefault(sessionId, now) < MissingFileWait;
    }

    private async Task RecordingLoopAsync(Guid sessionId, IptvUpstream upstream, string? secret, string outputPath, DateTime endTime, ActiveRecording activeRec)
    {
        try
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
            var dvrManager = scope.ServiceProvider.GetRequiredService<IDvrManager>();
            var notifier = scope.ServiceProvider.GetRequiredService<IClientNotifier>();

            try
            {
                await RunRecordingAsync(sessionId, upstream, secret, outputPath, endTime, activeRec);
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation($"[DVR] Recording session {sessionId} was cancelled.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, $"[DVR] Fatal error in resilient recording loop for Session {sessionId}");
                await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Failed, errorMessage: "Internal recording loop failed.");
            }
            finally
            {
                await CompleteSessionAsync(sessionId, outputPath, activeRec, repo, dvrManager, notifier, EndedEarlyReason);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"[DVR] Unexpected failure finalizing recording session {sessionId}");
        }
        finally
        {
            _tunerRegistry.Release(DvrLeaseKey(sessionId));
            _activeRecordings.TryRemove(sessionId, out _);
            _outputPaths.TryRemove(outputPath, out _);
            activeRec.Dispose();
            activeRec.Ended.TrySetResult();
        }
    }

    private async Task RunRecordingAsync(Guid sessionId, IptvUpstream upstream, string? secret, string outputPath, DateTime endTime, ActiveRecording activeRec)
    {
        var token = activeRec.Cts.Token;
        using var fs = new FileStream(outputPath, FileMode.Append, FileAccess.Write, FileShare.Read);

        while (DateTime.UtcNow < endTime && !token.IsCancellationRequested)
        {
            var input = await _liveInputs.ResolveAsync(upstream, token);
            var started = DateTime.UtcNow;
            var lengthBefore = fs.Length;
            var process = new Process { StartInfo = BuildRecordingProcessInfo(input, upstream.Policy) };
            activeRec.AttachProcess(process);
            process.Start();
            if (input.Joined) LiveInputFeed.Start(process, (destination, feedToken) => _liveInputs.FeedAsync(input, upstream.Policy, destination, cancellationToken: feedToken), _logger);

            var stderrTask = DrainStandardErrorAsync(process, token);

            try
            {
                await process.StandardOutput.BaseStream.CopyToAsync(fs, token);
            }
            catch (OperationCanceledException) { }

            activeRec.EndCurrentProcess();
            var stderr = await stderrTask;
            var nothingSinceRestart = activeRec.CutShortByRestart && !activeRec.Runs.EverRanLong && fs.Length == lengthBefore;
            if (!nothingSinceRestart) activeRec.Runs.Ended(DateTime.UtcNow - started);

            if (token.IsCancellationRequested || DateTime.UtcNow >= endTime) break;

            if (!string.IsNullOrWhiteSpace(stderr))
            {
                _logger.LogWarning("[DVR] FFmpeg stopped reading the stream for session {SessionId}: {Output}", sessionId, LastPart(IptvUrlRedactor.Redact(stderr, secret)));
            }

            if (nothingSinceRestart)
            {
                _logger.LogWarning("[DVR] The channel of session {SessionId} sends nothing yet after the restart. Trying again in {Seconds} seconds.", sessionId, (int)UnreachableAfterRestartDelay.TotalSeconds);
                await Task.Delay(UnreachableAfterRestartDelay, token);
                continue;
            }

            if (activeRec.Runs.KeepsEnding)
            {
                _logger.LogWarning("[DVR] The stream for session {SessionId} ended within {Seconds} seconds {Count} times in a row; the recording stops here.", sessionId, (int)DvrStreamRuns.ShortRun.TotalSeconds, DvrStreamRuns.ShortRunsInARowLimit);
                break;
            }

            _logger.LogWarning($"[DVR] Stream dropped prematurely for Session {sessionId}. Reconnecting in 3 seconds...");
            await Task.Delay(3000, token);
        }
    }

    internal static ProcessStartInfo BuildRecordingProcessInfo(LiveInput input, IptvRequestPolicy policy)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardInput = input.Joined,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-nostats");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("warning");
        foreach (var argument in input.FfmpegArguments(policy)) psi.ArgumentList.Add(argument);
        psi.ArgumentList.Add("-fflags");
        psi.ArgumentList.Add("+genpts");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("copy");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("mpegts");
        psi.ArgumentList.Add("pipe:1");
        return psi;
    }

    private static async Task<string> DrainStandardErrorAsync(Process process, CancellationToken token)
    {
        try
        {
            return await process.StandardError.ReadToEndAsync(token);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string LastPart(string output)
    {
        var trimmed = output.Trim();
        return trimmed.Length <= LoggedErrorLength ? trimmed : trimmed[^LoggedErrorLength..];
    }

    public Task StopRecordingAsync(Guid sessionId) => StopAsync(sessionId, byViewer: false);

    public Task StopEarlyAsync(Guid sessionId) => StopAsync(sessionId, byViewer: true);

    private async Task StopAsync(Guid sessionId, bool byViewer)
    {
        if (!_activeRecordings.TryGetValue(sessionId, out var activeRec))
        {
            if (await TrySettleInterruptedAsync(sessionId, byViewer)) return;
            if (!_activeRecordings.TryGetValue(sessionId, out activeRec)) return;
        }

        _logger.LogInformation(byViewer ? "[DVR] Stopping recording session {SessionId} early, as asked." : "[DVR] Stopping recording session {SessionId}.", sessionId);
        activeRec.RequestStop(byViewer);
        try
        {
            await activeRec.Ended.Task.WaitAsync(StopWait);
        }
        catch (TimeoutException)
        {
            _logger.LogWarning("[DVR] Recording session {SessionId} had not finished {Seconds} seconds after it was stopped.", sessionId, (int)StopWait.TotalSeconds);
            return;
        }

        await TrySettleInterruptedAsync(sessionId, byViewer);
    }

    private async Task<bool> TrySettleInterruptedAsync(Guid sessionId, bool byViewer)
    {
        var settling = new ActiveRecording(_logger) { CutShortByRestart = true };
        settling.RequestStop(byViewer);
        if (!_activeRecordings.TryAdd(sessionId, settling))
        {
            settling.Dispose();
            return false;
        }

        try
        {
            using var scope = _serviceProvider.CreateScope();
            var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
            var session = await repo.GetSessionByIdAsync(sessionId);
            if (session?.Status != IptvRecordingSessionStatus.Recording) return true;
            if (!byViewer && session.OutputFilePath is { Length: > 0 } path && IsWaitingForFile(sessionId, path)) return true;
            _missingFiles.TryRemove(sessionId, out _);

            _logger.LogWarning("[DVR] Nothing is recording session {SessionId} any more, most likely because the server restarted; settling it with what was recorded.", sessionId);
            var dvrManager = scope.ServiceProvider.GetRequiredService<IDvrManager>();
            var notifier = scope.ServiceProvider.GetRequiredService<IClientNotifier>();
            await CompleteSessionAsync(sessionId, session.OutputFilePath, settling, repo, dvrManager, notifier, InterruptedReason);
            return true;
        }
        finally
        {
            _activeRecordings.TryRemove(sessionId, out _);
            settling.Dispose();
            settling.Ended.TrySetResult();
        }
    }

    private async Task CompleteSessionAsync(Guid sessionId, string? outputPath, ActiveRecording activeRec, IIptvRepository repo, IDvrManager dvrManager, IClientNotifier notifier, string tooLittleReason)
    {
        var session = await repo.GetSessionByIdAsync(sessionId);
        var recordedBytes = File.Exists(outputPath) ? new FileInfo(outputPath).Length : 0;

        if (activeRec.Runs.HoldsOnlyARepeatedClip && activeRec.BytesBeforeRestart <= SmallestKeptRecordingBytes)
        {
            DeleteRecordingFile(outputPath);
            await FailAsync(sessionId, session, repo, KeptEndingReason);
        }
        else if (recordedBytes > SmallestKeptRecordingBytes)
        {
            _logger.LogInformation($"[DVR] Recording {sessionId} completed.");
            await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Completed, errorMessage: activeRec.CutShortByRestart ? CutShortReason : null);
            if (session != null && !activeRec.StoppedByViewer) await dvrManager.EnforceRetentionPolicyAsync(session.ScheduleId);
        }
        else if (activeRec.StoppedByViewer)
        {
            DeleteRecordingFile(outputPath);
            await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Cancelled, errorMessage: StoppedBeforeRecordingReason);
        }
        else
        {
            await FailAsync(sessionId, session, repo, tooLittleReason);
        }

        await notifier.NotifyDvrSessionsUpdatedAsync();
    }

    private void DeleteRecordingFile(string? outputPath)
    {
        try
        {
            if (File.Exists(outputPath)) File.Delete(outputPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("[DVR] Could not delete the recording file {Path}: {Error}", outputPath, ex.Message);
        }
    }

    private async Task FailAsync(Guid sessionId, IptvRecordingSession? session, IIptvRepository repo, string failureReason)
    {
        _logger.LogWarning("[DVR] Recording {SessionId} failed: {Reason}", sessionId, failureReason);
        await repo.UpdateSessionStatusAsync(sessionId, IptvRecordingSessionStatus.Failed, errorMessage: failureReason);

        using var scope = _serviceProvider.CreateScope();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<Vora.Application.Settings.ISystemSettingsRepository>();
        var settings = await settingsRepo.GetSettingsAsync();
        if (settings.DvrNotifyOnFailure)
        {
            var alerts = scope.ServiceProvider.GetRequiredService<Vora.Application.Notifications.IAdminNotificationManager>();
            var title = session != null ? $"Recording failed: {session.Title}" : "Recording failed";
            await alerts.RaiseAsync(AdminNotificationSeverity.Error, title, failureReason, session != null ? $"{{\"sessionId\":\"{session.Id}\"}}" : null);
        }
    }
}
