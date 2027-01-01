using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Books;
using Vora.Application.Books.ReadAlong;
using Vora.Transcoding;

namespace Vora.Infrastructure.Books;

public sealed class WhisperSpeechReader(ILogger<WhisperSpeechReader> logger) : ISpeechReader
{
    private const int MostThreads = 8;
    private const int ErrorLines = 8;

    private static readonly TimeSpan LeastTime = TimeSpan.FromMinutes(10);

    public bool IsAvailable => ToolPaths.Exists(ToolPaths.Whisper);

    public static int Threads(int processors) => Math.Clamp(processors / 2, 1, MostThreads);

    public async Task<IReadOnlyList<SpokenWord>> ReadAsync(SpeechRequest request, CancellationToken cancellationToken = default)
    {
        var folder = Directory.CreateTempSubdirectory("vora-speech-").FullName;
        try
        {
            var (list, skip) = FFmpegAudiobookSegments.ConcatFrom(request.Audio, request.StartSeconds);
            var listPath = Path.Combine(folder, "files.txt");
            var soundPath = Path.Combine(folder, "sound.wav");
            await File.WriteAllTextAsync(listPath, list, cancellationToken);

            var limit = LeastTime + TimeSpan.FromSeconds(request.LengthSeconds * 20);
            await RunAsync(ToolPaths.Ffmpeg, SoundArguments(listPath, skip, request.LengthSeconds, soundPath), limit, cancellationToken);
            await RunAsync(ToolPaths.Whisper, SpeechArguments(request, soundPath, Path.Combine(folder, "words"), Threads(Environment.ProcessorCount)), limit, cancellationToken);
            return WhisperOutput.Words(await File.ReadAllBytesAsync(Path.Combine(folder, "words.json"), cancellationToken), request.StartSeconds);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            throw new SpeechReaderException("The audiobook couldn't be turned into words.", ex);
        }
        finally
        {
            Remove(folder);
        }
    }

    public static List<string> SoundArguments(string listPath, double skipSeconds, double lengthSeconds, string soundPath) =>
    [
        "-hide_banner", "-nostdin", "-loglevel", "error", "-y",
        "-copyts", "-f", "concat", "-safe", "0", "-i", listPath, "-t", Number(lengthSeconds),
        "-map", "0:a:0", "-vn", "-sn", "-dn", "-map_metadata", "-1", "-af", FFmpegAudiobookSegments.CutTo(skipSeconds), "-ac", "1", "-ar", "16000", "-c:a", "pcm_s16le", soundPath
    ];

    public static List<string> SpeechArguments(SpeechRequest request, string soundPath, string outputPath, int threads) =>
    [
        "--model", request.ModelPath, "--file", soundPath, "--language", request.Language ?? "auto",
        "--threads", threads.ToString(CultureInfo.InvariantCulture), "--max-context", "0",
        "--dtw", request.Model.TimingPreset, "--no-flash-attn",
        "--output-json-full", "--output-file", outputPath, "--no-prints"
    ];

    private async Task RunAsync(string tool, List<string> arguments, TimeSpan limit, CancellationToken cancellationToken)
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
            throw new SpeechReaderException($"{name} couldn't be started.", ex);
        }
        LowerPriority(process);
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
            throw new SpeechReaderException($"{name} took too long and was stopped.");
        }

        if (process.ExitCode == 0) return;
        string said;
        lock (errors) said = string.Join(" | ", errors);
        throw new SpeechReaderException($"{name} ended with code {process.ExitCode}: {said}");
    }

    private void LowerPriority(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            logger.LogDebug(ex, "Could not lower the priority of {Tool}.", process.StartInfo.FileName);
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

    private void Remove(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not remove {Folder}.", folder);
        }
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
