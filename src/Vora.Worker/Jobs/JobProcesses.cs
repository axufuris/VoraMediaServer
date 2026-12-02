using Microsoft.Extensions.Logging;
using Vora.Transcoding;
using Vora.Transcoding.Workers;

namespace Vora.Worker.Jobs;

internal interface IJobProcesses
{
    ITranscodeRun Prepare(TranscodeJob job, string? sourceToken);
}

internal sealed class FfmpegJobProcesses(ILogger<FfmpegJobProcesses> logger) : IJobProcesses
{
    private readonly LocalTranscodeExecutor _executor = new(logger);

    public ITranscodeRun Prepare(TranscodeJob job, string? sourceToken)
    {
        if (sourceToken is null) return _executor.Prepare(job);

        var arguments = PlaybackArguments.Build(job.SourceFile, job.SegmentPattern, job.InternalPlaylistPath, job.Decision, job.Options, job.Hardware, job.Launch, TranscodeHost.Detect());
        return new LocalTranscodeRun(job.MediaItemId, WithSourceToken(arguments, job.SourceFile, sourceToken), logger);
    }

    public static List<string> WithSourceToken(List<string> arguments, string source, string token)
    {
        var at = arguments.FindIndex(argument => argument == "-i");
        while (at >= 0 && (at + 1 >= arguments.Count || arguments[at + 1] != source))
        {
            at = arguments.FindIndex(at + 1, argument => argument == "-i");
        }
        if (at < 0) return arguments;

        arguments.InsertRange(at, ["-headers", $"{WorkerProtocol.JobTokenHeader}: {token}\r\n"]);
        return arguments;
    }

    public static IReadOnlyList<string> Redacted(IReadOnlyList<string> arguments, string token) =>
        arguments.Select(argument => argument.Contains(token, StringComparison.Ordinal) ? argument.Replace(token, "***", StringComparison.Ordinal) : argument).ToList();
}
