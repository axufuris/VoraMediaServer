using Microsoft.Extensions.Logging;
using Vora.Application.Settings;

namespace Vora.Worker.SelfTest;

internal sealed class SelfTestRunner(IMachine machine, WorkerSettings settings, SelfTestTimings timings, ILogger<SelfTestRunner> logger)
{
    public async Task<SelfTestReport> RunAsync(CancellationToken cancellationToken)
    {
        var ffmpeg = await machine.FfmpegVersionAsync(cancellationToken);
        var survey = await HardwareSurvey.RunAsync(machine, logger, cancellationToken);

        List<HardwareAccelerator?> encoders = [null, .. survey.Passed];
        var transcodes = await new TranscodeTest(machine, timings).RunAsync(settings.TempDirectory, encoders, cancellationToken);

        return new SelfTestReport(WorkerVersion.Current, ffmpeg, machine.DetectHost(), survey.Gpus, survey.Tests, survey.AutoPick, transcodes);
    }
}
