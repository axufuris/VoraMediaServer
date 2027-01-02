using Microsoft.Extensions.Logging;
using Vora.Application.Downloads.Copies;
using Vora.Application.Settings;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Transcoding;

namespace Vora.Infrastructure.Transcoding;

public enum OfflineCopyOutcome
{
    Made,
    GaveWay,
    Failed
}

public interface IOfflineCopyEncoder
{
    bool IsServerBusy();
    Task<OfflineCopyOutcome> EncodeAsync(Guid copyId, MediaPart part, OfflineQuality quality, string outputFile, ServerSetting settings, CancellationToken cancellationToken);
}

public sealed class OfflineCopyEncoder(
    IEnumerable<IEncodeSource> sources,
    IEncodeSlots slots,
    IHardwareCapabilityService hardware,
    OfflineCopyProgress progress,
    ILogger<OfflineCopyEncoder> logger) : IOfflineCopyEncoder
{
    private const double LeastOfTheLength = 0.9;
    private const int LoggedCharacters = 4000;
    private static readonly TimeSpan LongestSilence = TimeSpan.FromMinutes(30);

    internal TimeSpan Tick { get; init; } = TimeSpan.FromSeconds(3);
    internal Func<TranscodeHost> Host { get; init; } = TranscodeHost.Detect;
    internal Func<Guid, IReadOnlyList<string>, ITranscodeRun> Run { get; init; } = (id, arguments) => new LocalTranscodeRun(id, arguments, logger);

    public bool IsServerBusy() => sources.Any(source => source.RunningEncodes(Guid.Empty).Count > 0);

    public async Task<OfflineCopyOutcome> EncodeAsync(Guid copyId, MediaPart part, OfflineQuality quality, string outputFile, ServerSetting settings, CancellationToken cancellationToken)
    {
        var accelerator = await HardwareEncoderChoice.ResolveAsync(settings, hardware, cancellationToken);
        EncodeSlot slot;
        using (await slots.HoldAsync(cancellationToken)) slot = slots.Assign(copyId, accelerator != null, settings.MaxGpuTranscodes, settings.MaxCpuTranscodes);
        if (slot.Refusal != null) return OfflineCopyOutcome.GaveWay;

        var onGpu = slot.OnGpu && accelerator != null ? new TranscodeHardware(accelerator, Encode: true) : null;
        var outcome = await RunAsync(copyId, part, quality, outputFile, settings, onGpu, cancellationToken);
        if (outcome != OfflineCopyOutcome.Failed || onGpu == null) return outcome;

        logger.LogWarning("The graphics card could not make the smaller copy of {File}. Trying again on the processor.", part.FilePath);
        return await RunAsync(copyId, part, quality, outputFile, settings, null, cancellationToken);
    }

    private async Task<OfflineCopyOutcome> RunAsync(Guid copyId, MediaPart part, OfflineQuality quality, string outputFile, ServerSetting settings, TranscodeHardware? onGpu, CancellationToken cancellationToken)
    {
        var host = Host();
        var arguments = CopyArguments.Build(part.FilePath, outputFile, OfflineCopyRules.Decision(part, quality), OfflineCopyRules.Audio(part), TranscodeOptions.From(settings), onGpu, host);
        var length = part.Duration?.TotalSeconds ?? 0;
        var ended = new TaskCompletionSource<TranscodeExit>(TaskCreationOptions.RunContinuationsAsynchronously);
        var position = 0d;
        var heardAt = Environment.TickCount64;

        using var run = Run(copyId, arguments);
        progress.Report(copyId, 0);
        try
        {
            run.Start(new TranscodeCallbacks(
                reading =>
                {
                    Volatile.Write(ref heardAt, Environment.TickCount64);
                    if (reading.Seconds is not { } seconds) return;
                    Volatile.Write(ref position, seconds);
                    if (length > 0) progress.Report(copyId, seconds / length);
                },
                exit => ended.TrySetResult(exit)));

            var paused = false;
            while (await Task.WhenAny(ended.Task, Task.Delay(Tick, cancellationToken)) != ended.Task)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    run.Stop();
                    cancellationToken.ThrowIfCancellationRequested();
                }

                if (IsServerBusy() != paused)
                {
                    if (!host.HasJellyfinFfmpeg)
                    {
                        logger.LogInformation("Stopped making the smaller copy of {File}, because somebody is watching something that has to be converted. It starts again later.", part.FilePath);
                        run.Stop();
                        return OfflineCopyOutcome.GaveWay;
                    }
                    if (await run.SetPausedAsync(!paused)) paused = !paused;
                }

                if (paused) Volatile.Write(ref heardAt, Environment.TickCount64);
                if (Environment.TickCount64 - Volatile.Read(ref heardAt) > LongestSilence.TotalMilliseconds)
                {
                    logger.LogError("Making the smaller copy of {File} stopped moving and was ended.", part.FilePath);
                    run.Stop();
                    return OfflineCopyOutcome.Failed;
                }
            }

            var exit = await ended.Task;
            if (exit.ExitCode != 0)
            {
                logger.LogError("FFmpeg ended with code {ExitCode} making the smaller copy of {File}.\nArguments: {Arguments}\n{Output}", exit.ExitCode, part.FilePath, string.Join(' ', arguments), Tail(exit.Stderr));
                return OfflineCopyOutcome.Failed;
            }
            if (!File.Exists(outputFile) || Volatile.Read(ref position) is > 0 and var reached && reached < length * LeastOfTheLength)
            {
                logger.LogError("The smaller copy of {File} ended after {Seconds:0} of {Length:0} seconds.\n{Output}", part.FilePath, position, length, Tail(exit.Stderr));
                return OfflineCopyOutcome.Failed;
            }
            return OfflineCopyOutcome.Made;
        }
        finally
        {
            progress.Clear();
        }
    }

    private static string Tail(string text) => text.Length <= LoggedCharacters ? text : text[^LoggedCharacters..];
}
