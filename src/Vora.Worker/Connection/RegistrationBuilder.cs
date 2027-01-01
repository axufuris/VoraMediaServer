using Microsoft.Extensions.Logging;
using Vora.Transcoding.Workers;
using Vora.Worker.SelfTest;

namespace Vora.Worker.Connection;

internal sealed class RegistrationBuilder(IMachine machine, ILogger<RegistrationBuilder> logger)
{
    public async Task<WorkerRegistration> DetectAsync(RunSettings settings, CancellationToken cancellationToken)
    {
        var ffmpeg = await machine.FfmpegVersionAsync(cancellationToken);
        if (ffmpeg is null)
        {
            logger.LogWarning("FFmpeg didn't run, so this worker can't transcode.");
        }
        else
        {
            logger.LogInformation("FFmpeg: {Ffmpeg}", ffmpeg);
        }

        var survey = await HardwareSurvey.RunAsync(machine, logger, cancellationToken);
        var gpus = survey.Gpus.Select(WorkerGpu.From).ToList();
        var accelerators = survey.Passed.Select(WorkerAccelerator.From).ToList();

        logger.LogInformation(
            "GPUs: {Gpus}. Passed: {Accelerators}. Slots: {MaxGpuTranscodes} GPU, {MaxCpuTranscodes} CPU.",
            gpus.Count == 0 ? "none found" : string.Join(", ", gpus.Select(gpu => $"{gpu.Name} ({gpu.Id})")),
            WorkerAccelerator.Describe(accelerators),
            settings.MaxGpuTranscodes,
            settings.MaxCpuTranscodes);
        if (accelerators.Count == 0 && settings.MaxCpuTranscodes == 0)
        {
            logger.LogWarning(
                "No GPU passed its tests and {Setting} is 0, so this worker will take no transcodes.",
                RunSettings.EnvironmentName(RunSettings.MaxCpuTranscodesKey));
        }

        var listens = settings.ListenToBooks && await machine.SpeechToolRunsAsync(cancellationToken);
        logger.LogInformation(
            "Listening to audiobooks: {Listening}.",
            listens ? "yes" : settings.ListenToBooks ? "no, whisper.cpp does not run here" : $"no, {RunSettings.EnvironmentName(RunSettings.ListenToBooksKey)} is false");

        return new WorkerRegistration(
            settings.WorkerName,
            WorkerVersion.Current.Version,
            WorkerProtocol.Version,
            gpus,
            accelerators,
            settings.MaxGpuTranscodes,
            settings.MaxCpuTranscodes,
            settings.PathMappings,
            listens);
    }
}
