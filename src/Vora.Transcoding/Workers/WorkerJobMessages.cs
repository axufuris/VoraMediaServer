using Vora.Application.Streaming.ViewModels;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding.Workers;

public enum JobHardware
{
    Cpu,
    GpuDecode,
    GpuEncode
}

public sealed record JobInput(string ServerPath, long SizeBytes, string Url);

public sealed record StartJob(
    Guid JobId,
    int LaunchId,
    Guid MediaItemId,
    PlaybackDecisionVM Decision,
    TranscodeOptions Options,
    SegmentLaunch Launch,
    string SegmentFileName,
    string PlaylistFileName,
    JobInput Source,
    JobHardware Hardware,
    string Token)
{
    public override string ToString() => $"StartJob {{ JobId = {JobId}, LaunchId = {LaunchId}, MediaItemId = {MediaItemId}, Hardware = {Hardware} }}";
}

public sealed record JobStarted(Guid JobId, IReadOnlyList<string> Arguments, WorkerAccelerator? Accelerator, bool EncodesOnGpu);

public sealed record JobProgress(Guid JobId, double? Fps, double? Speed);

public sealed record JobExited(Guid JobId, int ExitCode, string StderrTail, bool Stopped, bool HandedBack)
{
    public static JobExited HandBack(Guid jobId, string reason) => new(jobId, -1, reason, false, true);
}

public sealed record PauseJob(Guid JobId);

public sealed record ResumeJob(Guid JobId);

public sealed record StopJob(Guid JobId);
