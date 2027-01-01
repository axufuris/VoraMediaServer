using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;

namespace Vora.Transcoding.Speech;

public sealed class SpeechToolException(string message, Exception? inner = null) : Exception(message, inner);

public static class SpeechTool
{
    private const int MostThreads = 8;
    private const int ErrorLines = 8;

    private static readonly TimeSpan LeastTime = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan VersionTime = TimeSpan.FromSeconds(10);

    public static bool IsInstalled => ToolPaths.Exists(ToolPaths.Whisper);

    public static async Task<bool> RunsAsync(ILogger logger, CancellationToken cancellationToken)
    {
        if (!IsInstalled) return false;
        try
        {
            await RunAsync(ToolPaths.Whisper, ["--version"], VersionTime, logger, cancellationToken);
            return true;
        }
        catch (SpeechToolException ex)
        {
            logger.LogWarning("whisper.cpp is installed but doesn't run: {Reason}", ex.Message);
            return false;
        }
    }

    public static int Threads(int processors) => Math.Clamp(processors / 2, 1, MostThreads);

    public static TimeSpan TimeLimit(double lengthSeconds) => LeastTime + TimeSpan.FromSeconds(lengthSeconds * 20);

    public static async Task<string> ListenAsync(string modelPath, string soundPath, string? language, string timingPreset, double lengthSeconds, string folder, ILogger logger, CancellationToken cancellationToken)
    {
        var output = Path.Combine(folder, "words");
        await RunAsync(ToolPaths.Whisper, Arguments(modelPath, soundPath, output, language, timingPreset, Threads(Environment.ProcessorCount)), TimeLimit(lengthSeconds), logger, cancellationToken);
        return output + ".json";
    }

    public static List<string> Arguments(string modelPath, string soundPath, string outputPath, string? language, string timingPreset, int threads) =>
    [
        "--model", modelPath, "--file", soundPath, "--language", language ?? "auto",
        "--threads", threads.ToString(CultureInfo.InvariantCulture), "--max-context", "0",
        "--dtw", timingPreset, "--no-flash-attn",
        "--output-json-full", "--output-file", outputPath, "--no-prints"
    ];

    public static async Task RunAsync(string tool, IEnumerable<string> arguments, TimeSpan limit, ILogger logger, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo { FileName = tool, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        var name = Path.GetFileNameWithoutExtension(tool);

        using var process = new Process { StartInfo = info };
        var errors = new Queue<string>();
        process.OutputDataReceived += (_, _) => { };
        process.ErrorDataReceived += (_, line) =>
        {
            if (string.IsNullOrWhiteSpace(line.Data)) return;
            lock (errors)
            {
                errors.Enqueue(line.Data.Trim());
                if (errors.Count > ErrorLines) errors.Dequeue();
            }
        };

        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new SpeechToolException($"{name} couldn't be started.", ex);
        }
        LowerPriority(process, name, logger);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            await StopAsync(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new SpeechToolException($"{name} took too long and was stopped.");
        }

        if (process.ExitCode == 0) return;
        string said;
        lock (errors) said = string.Join(" | ", errors);
        throw new SpeechToolException($"{name} ended with code {process.ExitCode}: {said}");
    }

    private static void LowerPriority(Process process, string name, ILogger logger)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            logger.LogDebug(ex, "Could not lower the priority of {Tool}.", name);
        }
    }

    private static async Task StopAsync(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or TimeoutException)
        {
        }
    }
}
