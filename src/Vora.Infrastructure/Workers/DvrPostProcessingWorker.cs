using System.Diagnostics;
using Vora.Application.Integrations;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Vora.Application.Analysis;
using Vora.Application.Iptv;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Processes;
using Vora.Infrastructure.Transcoding;
using Vora.Transcoding;

namespace Vora.Infrastructure.Workers;

public class DvrPostProcessingWorker : BackgroundService
{
    private static readonly TimeSpan FfmpegTimeout = TimeSpan.FromHours(6);
    private static readonly TimeSpan ComskipTimeout = TimeSpan.FromHours(3);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IHardwareCapabilityService _hardware;
    private readonly IEncodeSlots _slots;
    private readonly DvrEncodes _encodes;
    private readonly DvrConversions _conversions;
    private readonly ILogger<DvrPostProcessingWorker> _logger;
    private readonly IOutgoingWebhookPublisher? _webhooks;

    public DvrPostProcessingWorker(IServiceScopeFactory scopeFactory, IHardwareCapabilityService hardware, IEncodeSlots slots, DvrEncodes encodes, DvrConversions conversions, ILogger<DvrPostProcessingWorker> logger, IOutgoingWebhookPublisher? webhooks = null)
    {
        _webhooks = webhooks;
        _scopeFactory = scopeFactory;
        _hardware = hardware;
        _slots = slots;
        _encodes = encodes;
        _conversions = conversions;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("DVR Post-Processing Worker is starting.");

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        try
        {
            await ResumeInterruptedRecordingsAsync();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[DVR] Could not return recordings a restart interrupted to post-processing.");
        }

        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await ProcessCompletedRecordingsAsync();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _logger.LogError(ex, "[DVR] Error during post-processing pass.");
                }
            }
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("DVR Post-Processing Worker is stopping.");
        }
    }

    private async Task ResumeInterruptedRecordingsAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();

        foreach (var session in await repo.GetSessionsInPostProcessingAsync())
        {
            await ResumeInterruptedAsync(session, repo);
        }
    }

    internal async Task ResumeInterruptedAsync(IptvRecordingSession session, IIptvRepository repo)
    {
        string? original = session.OutputFilePath;
        if (string.IsNullOrWhiteSpace(original))
        {
            await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed);
            return;
        }

        string converted = Path.ChangeExtension(original, ".mp4");
        if (File.Exists(original))
        {
            if (converted != original) DeleteQuietly(converted);
            _logger.LogInformation("[DVR Post-Processor] '{Title}' was being converted when the server stopped; converting it again.", session.Title);
            await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed);
            return;
        }

        if (File.Exists(converted))
        {
            _logger.LogInformation("[DVR Post-Processor] '{Title}' was converted before the server stopped; keeping the converted recording.", session.Title);
            await FinalizeSessionInDatabaseAsync(session.Id, converted, "[]", repo);
            return;
        }

        await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed);
    }

    private void DeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "[DVR Post-Processor] Could not delete {Path}.", path);
        }
    }

    private async Task ProcessCompletedRecordingsAsync()
    {
        using var scope = _scopeFactory.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IIptvRepository>();
        var notifier = scope.ServiceProvider.GetRequiredService<IClientNotifier>();
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISystemSettingsRepository>();

        var pendingSessions = await repo.GetCompletedRawSessionsAsync();

        foreach (var session in pendingSessions)
        {
            if (string.IsNullOrWhiteSpace(session.OutputFilePath) || !File.Exists(session.OutputFilePath)) continue;

            await ProcessSingleRecordingAsync(session, repo, settingsRepo, notifier);
        }
    }

    private async Task ProcessSingleRecordingAsync(IptvRecordingSession session, IIptvRepository repo, ISystemSettingsRepository settingsRepo, IClientNotifier notifier)
    {
        // A conversion takes a GPU or CPU slot like any other encode. When none is free the recording is
        // left as it is, and the next pass (a minute on) asks again.
        var settings = await settingsRepo.GetSettingsAsync();
        var encoder = await HardwareEncoderChoice.ResolveAsync(settings, _hardware);
        DvrEncodes.Encode? encoding = null;
        if (!settings.DisableVideoTranscoding)
        {
            using var hold = await _slots.HoldAsync();
            var slot = _slots.Assign(session.Id, gpuReady: encoder is not null, settings.MaxGpuTranscodes, settings.MaxCpuTranscodes);
            if (slot.Refusal is { } refusal)
            {
                _logger.LogDebug("[DVR Post-Processor] {Title} waits for a transcode slot: {Refusal}", session.Title, refusal);
                return;
            }

            if (!slot.OnGpu) encoder = null;
            encoding = _encodes.Begin(session.Id, slot.OnGpu);
        }

        try
        {
            using var conversion = _conversions.Begin(session.Id);
            await ConvertRecordingAsync(session, repo, notifier, settings, encoder, encoding, conversion.Token);
        }
        finally
        {
            encoding?.Dispose();
        }
    }

    private async Task ConvertRecordingAsync(IptvRecordingSession session, IIptvRepository repo, IClientNotifier notifier, ServerSetting settings, HardwareAccelerator? encoder, DvrEncodes.Encode? encoding, CancellationToken stop)
    {
        string originalPath = session.OutputFilePath!;
        string newPath = Path.ChangeExtension(originalPath, ".mp4");

        _logger.LogInformation($"[DVR Post-Processor] Starting conversion for '{session.Title}'");

        await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.PostProcessing);
        await notifier.NotifyDvrSessionsUpdatedAsync();

        try
        {
            bool transcodeSuccess;
            try
            {
                transcodeSuccess = await TranscodeRecordingAsync(originalPath, newPath, settings, encoder, encoding, stop);
            }
            finally
            {
                // The conversion is over: the slot is free for a viewer while comskip runs.
                encoding?.Dispose();
            }

            stop.ThrowIfCancellationRequested();
            if (transcodeSuccess && File.Exists(newPath))
            {
                await FinishConvertedRecordingAsync(session, originalPath, newPath, repo, notifier, stop);
            }
            else
            {
                _logger.LogError($"[DVR Post-Processor] FFmpeg failed for '{session.Title}'");
                await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            _logger.LogInformation("[DVR Post-Processor] '{Title}' was deleted while it was being converted; the conversion was stopped.", session.Title);
            DeleteQuietly(newPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, $"[DVR Post-Processor] Fatal error processing '{session.Title}'");
            await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.Completed);
        }
        finally
        {
            await notifier.NotifyDvrSessionsUpdatedAsync();
        }
    }

    internal async Task FinishConvertedRecordingAsync(IptvRecordingSession session, string originalPath, string newPath, IIptvRepository repo, IClientNotifier notifier, CancellationToken stop)
    {
        try
        {
            File.Delete(originalPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "[DVR Post-Processor] '{Title}' was converted to {Converted}, but the original recording {Original} could not be deleted. The recording now plays from the MP4; delete the original by hand.",
                session.Title, newPath, originalPath);
        }

        string markersJson = await RunComskipAndGetMarkersAsync(session, newPath, repo, notifier, stop);
        stop.ThrowIfCancellationRequested();

        var finished = await FinalizeSessionInDatabaseAsync(session.Id, newPath, markersJson, repo);
        _logger.LogInformation($"[DVR Post-Processor] Successfully finished '{session.Title}'.");
        if (finished != null) PublishRecordingFinished(finished);
    }

    private async Task<bool> TranscodeRecordingAsync(string inputPath, string outputPath, ServerSetting settings, HardwareAccelerator? encoder, DvrEncodes.Encode? encoding, CancellationToken stop)
    {
        if (settings.DisableVideoTranscoding)
        {
            _logger.LogInformation("[DVR Post-Processor] Transcoding disabled. Remuxing to MP4...");
        }
        else
        {
            _logger.LogInformation("[DVR Post-Processor] Transcoding with {Encoder}.", encoder is null ? "the CPU" : HardwareArguments.Label(encoder.Type));
        }

        if (await RunFfmpegTranscodeAsync(BuildFfmpegArgs(inputPath, outputPath, settings, encoder), stop)) return true;
        if (encoder is null) return false;

        _logger.LogWarning("[DVR Post-Processor] {Encoder} encode failed; retrying on the CPU.", HardwareArguments.Label(encoder.Type));
        encoding?.MovedToCpu();
        return await RunFfmpegTranscodeAsync(BuildFfmpegArgs(inputPath, outputPath, settings, encoder: null), stop);
    }

    // An antenna recording is usually interlaced MPEG-2 (1080i), and an MP4 that kept the fields
    // combs on every movement. Only frames flagged interlaced are deinterlaced, so progressive
    // material, and a broadcast that switches between 1080i and 720p, passes through untouched.
    internal const string DeinterlaceFilter = "yadif=deint=interlaced";

    internal static List<string> BuildFfmpegArgs(string inputPath, string outputPath, ServerSetting settings, HardwareAccelerator? encoder)
    {
        if (settings.DisableVideoTranscoding)
        {
            return ["-i", inputPath, "-c", "copy", "-movflags", "+faststart", "-y", outputPath];
        }

        bool useHevc = settings.EnableHevcEncoding > 0;
        string preset = X264Presets.Name(settings.BackgroundX264Preset);
        string qsvPreset = preset is "ultrafast" or "superfast" ? "veryfast" : preset;

        var args = new List<string>();
        if (encoder is not null) args.AddRange(HardwareArguments.InitDevices(encoder));
        var videoFilter = encoder?.Type switch
        {
            HardwareAccelerationType.Vaapi => $"{DeinterlaceFilter},format=nv12,hwupload",
            HardwareAccelerationType.Rockchip or HardwareAccelerationType.Amf => $"{DeinterlaceFilter},format=nv12",
            _ => DeinterlaceFilter
        };
        args.AddRange(["-i", inputPath, "-vf", videoFilter]);
        args.AddRange(encoder?.Type switch
        {
            HardwareAccelerationType.Nvidia when encoder.Device is { } gpu => ["-c:v", useHevc ? "hevc_nvenc" : "h264_nvenc", "-gpu", gpu, "-preset", "p4", "-cq", "28"],
            HardwareAccelerationType.Nvidia => ["-c:v", useHevc ? "hevc_nvenc" : "h264_nvenc", "-preset", "p4", "-cq", "28"],
            HardwareAccelerationType.QuickSync => ["-c:v", useHevc ? "hevc_qsv" : "h264_qsv", "-preset", qsvPreset, "-global_quality", "28"],
            HardwareAccelerationType.Vaapi => ["-c:v", useHevc ? "hevc_vaapi" : "h264_vaapi", "-qp", "28"],
            HardwareAccelerationType.Rockchip => ["-c:v", useHevc ? "hevc_rkmpp" : "h264_rkmpp", "-rc_mode", "CQP", "-qp_init", "28"],
            HardwareAccelerationType.Amf => ["-c:v", useHevc ? "hevc_amf" : "h264_amf", "-usage", "transcoding", "-quality", "balanced", "-rc", "cqp", "-qp_i", "28", "-qp_p", "28"],
            _ => ["-c:v", useHevc ? "libx265" : "libx264", "-preset", preset, "-crf", "23"]
        });
        // Stereo, as timeshift: a 5.1(side) source would otherwise be written
        // with channel count 0, which Android can't decode.
        args.AddRange(["-c:a", "aac", "-ac", "2", "-b:a", "128k", "-movflags", "+faststart", "-y", outputPath]);
        return args;
    }

    private async Task<bool> RunFfmpegTranscodeAsync(IReadOnlyList<string> args, CancellationToken stop)
    {
        var processInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var arg in args) processInfo.ArgumentList.Add(arg);

        using var process = Process.Start(processInfo);
        if (process == null) return false;

        var errorRead = process.StandardError.ReadToEndAsync(CancellationToken.None);

        await process.WaitForExitWithTimeoutAsync(FfmpegTimeout, _logger, stop);
        stop.ThrowIfCancellationRequested();
        string errorOutput = await errorRead;

        if (process.ExitCode != 0)
        {
            _logger.LogError("[DVR Post-Processor] FFmpeg Transcode Failed!\nArguments: {Arguments}\nExit Code: {ExitCode}\nFFmpeg Output: {Output}",
                string.Join(" ", args), process.ExitCode, errorOutput);
            return false;
        }

        return true;
    }

    private async Task<string> RunComskipAndGetMarkersAsync(IptvRecordingSession session, string videoPath, IIptvRepository repo, IClientNotifier notifier, CancellationToken stop)
    {
        _logger.LogInformation($"[DVR Post-Processor] Running Comskip on '{session.Title}'...");
        await repo.UpdateSessionStatusAsync(session.Id, IptvRecordingSessionStatus.DetectingCommercials);
        await notifier.NotifyDvrSessionsUpdatedAsync();

        string edlPath = Path.ChangeExtension(videoPath, ".edl");
        string txtPath = Path.ChangeExtension(videoPath, ".txt");
        string logPath = Path.ChangeExtension(videoPath, ".log");
        string logoPath = Path.ChangeExtension(videoPath, ".logo.txt");
        string iniPath = ComskipIniPath(videoPath);

        string markersJson = "[]";

        try
        {
            await File.WriteAllTextAsync(iniPath, "output_edl=1\noutput_default=0\n");

            using var comskipProc = Process.Start(ComskipStartInfo(videoPath));
            if (comskipProc != null) await comskipProc.WaitForExitWithTimeoutAsync(ComskipTimeout, _logger, stop);
            stop.ThrowIfCancellationRequested();

            if (File.Exists(edlPath))
            {
                markersJson = MarkersFromEdl(await File.ReadAllLinesAsync(edlPath));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning($"Comskip failed or is not installed: {ex.Message}. Skipping commercial detection.");
        }
        finally
        {
            try { if (File.Exists(edlPath)) File.Delete(edlPath); } catch { }
            try { if (File.Exists(txtPath)) File.Delete(txtPath); } catch { }
            try { if (File.Exists(logPath)) File.Delete(logPath); } catch { }
            try { if (File.Exists(logoPath)) File.Delete(logoPath); } catch { }
            try { if (File.Exists(iniPath)) File.Delete(iniPath); } catch { }
        }

        return markersJson;
    }

    internal static string ComskipIniPath(string videoPath) => Path.ChangeExtension(videoPath, ".comskip.ini");

    internal static ProcessStartInfo ComskipStartInfo(string videoPath)
    {
        var comskipInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Comskip,
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(videoPath)
        };
        comskipInfo.ArgumentList.Add("--quiet");
        comskipInfo.ArgumentList.Add($"--ini={ComskipIniPath(videoPath)}");
        comskipInfo.ArgumentList.Add(videoPath);
        return comskipInfo;
    }

    internal static string MarkersFromEdl(IEnumerable<string> lines)
    {
        var markers = new List<object>();

        foreach (var line in lines)
        {
            var parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 &&
                double.TryParse(parts[0], CultureInfo.InvariantCulture, out double start) &&
                double.TryParse(parts[1], CultureInfo.InvariantCulture, out double end))
            {
                markers.Add(new { start = start, end = end });
            }
        }

        return JsonSerializer.Serialize(markers);
    }

    private void PublishRecordingFinished(IptvRecordingSession session)
    {
        if (_webhooks == null || !_webhooks.Wants(OutgoingWebhookEvents.RecordingFinished)) return;
        _webhooks.Publish(OutgoingWebhookEvents.RecordingFinished, new RecordingEventData(
            session.Id,
            session.Title,
            session.EpisodeTitle,
            session.SeasonNumber,
            session.EpisodeNumber,
            session.Schedule?.Channel?.Name,
            session.StartTime,
            session.EndTime));
    }

    private async Task<IptvRecordingSession?> FinalizeSessionInDatabaseAsync(Guid sessionId, string newPath, string markersJson, IIptvRepository repo)
    {
        var dbSession = await repo.GetSessionByIdAsync(sessionId);
        if (dbSession != null)
        {
            dbSession.Status = IptvRecordingSessionStatus.Completed;
            dbSession.OutputFilePath = newPath;
            dbSession.CommercialMarkersJson = markersJson;
            var fileInfo = new FileInfo(newPath);
            dbSession.FileSizeBytes = fileInfo.Exists ? fileInfo.Length : 0;
            await repo.UpdateSessionAsync(dbSession);
        }
        return dbSession;
    }
}
