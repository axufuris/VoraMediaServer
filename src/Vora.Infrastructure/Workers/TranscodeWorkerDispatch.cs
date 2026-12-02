using Microsoft.Extensions.Logging;
using Vora.Application.Streaming.ViewModels;
using Vora.Application.Workers;
using Vora.Domain.Entities.Settings;
using Vora.Transcoding;
using Vora.Transcoding.Workers;

namespace Vora.Infrastructure.Workers;

internal sealed record WorkerPlacementChoice(ConnectedWorker Worker, JobHardware Hardware)
{
    public WorkerSlot Slot => Hardware == JobHardware.GpuEncode ? WorkerSlot.Gpu : WorkerSlot.Cpu;

    public bool OnGpu => Hardware == JobHardware.GpuEncode;

    public string SlotName => OnGpu ? "GPU" : "CPU";
}

public sealed class TranscodeWorkerDispatch(IWorkerRegistry registry, IWorkerJobs jobs, IWorkerChannel channel, ILogger<TranscodeWorkerDispatch> logger)
{
    internal WorkerPlacementChoice? Place(Guid mediaItemId, string sourceFile, PlaybackDecisionVM decision, ServerSetting settings, IReadOnlyCollection<Guid> avoid)
    {
        if (!CanRunOnWorker(sourceFile, decision)) return null;

        bool encodesVideo = !PlaybackArguments.CopiesVideo(decision);
        bool gpu = encodesVideo && settings.UseHardwareAcceleration && settings.UseHardwareEncoding;
        var request = new PlacementRequest(gpu ? WorkerSlot.Gpu : WorkerSlot.Cpu, gpu && PlaybackArguments.WantsHdr(decision), null, avoid);
        var worker = WorkerPlacement.Choose(registry.Connected(), jobs.Loads(mediaItemId), request);
        if (worker is null) return null;

        var hardware = gpu
            ? JobHardware.GpuEncode
            : encodesVideo && settings.UseHardwareAcceleration ? JobHardware.GpuDecode : JobHardware.Cpu;
        return new WorkerPlacementChoice(worker, hardware);
    }

    internal WorkerPlacementChoice? PlaceOnItsCpu(Guid mediaItemId, Guid workerId)
    {
        var worker = WorkerPlacement.Choose(
            registry.Connected().Where(connected => connected.Id == workerId).ToList(),
            jobs.Loads(mediaItemId),
            new PlacementRequest(WorkerSlot.Cpu, false, workerId, []));
        return worker is null ? null : new WorkerPlacementChoice(worker, JobHardware.Cpu);
    }

    internal ITranscodeExecutor ExecutorFor(WorkerPlacementChoice choice, int launchId) =>
        new WorkerTranscodeExecutor(choice, launchId, jobs, channel, logger);

    internal static bool CanRunOnWorker(string sourceFile, PlaybackDecisionVM decision) =>
        Path.IsPathFullyQualified(sourceFile)
        && File.Exists(sourceFile)
        && !(decision.RequiresSubtitleBurnIn && !PlaybackArguments.CopiesVideo(decision) && !string.IsNullOrWhiteSpace(decision.SelectedSubtitleExternalPath));
}
