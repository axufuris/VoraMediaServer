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

internal sealed record TranscodeCallbacks(Action<TranscodeProgressReading> Progress, Action<TranscodeExit> Exited, Action<TranscodeStarted>? Started = null);

internal sealed record TranscodeStarted(IReadOnlyList<string> Arguments, string Hardware);

internal sealed class TranscodeExit(int exitCode, Func<bool> stopped, Func<string> stderr, bool handedBack = false)
{
    public int ExitCode { get; } = exitCode;

    public bool Stopped => stopped();

    public string Stderr => stderr();

    public bool HandedBack { get; } = handedBack;
}
