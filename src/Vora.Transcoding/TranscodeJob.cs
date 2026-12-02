using Vora.Application.Streaming.ViewModels;
using Vora.Infrastructure.Transcoding;

namespace Vora.Transcoding;

internal sealed record TranscodeJob(
    Guid MediaItemId,
    string SourceFile,
    string TargetDir,
    string SegmentPattern,
    string InternalPlaylistPath,
    PlaybackDecisionVM Decision,
    TranscodeOptions Options,
    SegmentLaunch Launch,
    TranscodeHardware? Hardware);

internal sealed record TranscodeCallbacks(Action<TranscodeProgressReading> Progress, Action<TranscodeExit> Exited);

internal sealed class TranscodeExit(int exitCode, Func<bool> stopped, Func<string> stderr)
{
    public int ExitCode { get; } = exitCode;

    public bool Stopped => stopped();

    public string Stderr => stderr();
}
