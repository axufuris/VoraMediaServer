using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Vora.Infrastructure.Processes;
using Vora.Infrastructure.Settings;
using Vora.Transcoding;

namespace Vora.Worker.SelfTest;

internal sealed record CommandResult(int? ExitCode, string Output, string Errors, string? Problem)
{
    public bool Succeeded => Problem is null && ExitCode == 0;

    public static CommandResult NotRun(string problem) => new(null, string.Empty, string.Empty, problem);

    public string Describe()
    {
        if (Problem is not null) return Problem;
        var lastLines = ProbeOutcome.LastLines(Errors);
        var exit = string.Create(CultureInfo.InvariantCulture, $"FFmpeg exited with code {ExitCode}.");
        return lastLines.Length == 0 ? exit : $"{exit} {lastLines}";
    }
}

internal static class FfmpegCommand
{
    public static async Task<CommandResult> RunAsync(IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return CommandResult.NotRun("FFmpeg could not be started.");

            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            var finished = await process.WaitForExitWithTimeoutAsync(timeout, cancellationToken: cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!finished)
            {
                return CommandResult.NotRun(string.Create(CultureInfo.InvariantCulture, $"FFmpeg didn't finish within {timeout.TotalSeconds:0} seconds."));
            }
            return new CommandResult(process.ExitCode, await output, await errors, null);
        }
        catch (Win32Exception)
        {
            return CommandResult.NotRun("FFmpeg isn't installed.");
        }
    }
}
