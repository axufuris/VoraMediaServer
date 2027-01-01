using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.ReadAlong;
using Vora.Application.Workers;
using Vora.Transcoding;
using Vora.Transcoding.Speech;
using Vora.Transcoding.Workers;

namespace Vora.Infrastructure.Books;

public sealed class WhisperSpeechReader(ILogger<WhisperSpeechReader> logger, IWorkerListening? workers = null) : ISpeechReader
{
    public bool IsAvailable => SpeechTool.IsInstalled || workers?.CanListen == true;

    public async Task<IReadOnlyList<SpokenWord>> ReadAsync(SpeechRequest request, CancellationToken cancellationToken = default)
    {
        var folder = Directory.CreateTempSubdirectory("vora-speech-").FullName;
        try
        {
            var (list, skip) = FFmpegAudiobookSegments.ConcatFrom(request.Audio, request.StartSeconds);
            var listPath = Path.Combine(folder, "files.txt");
            var soundPath = Path.Combine(folder, "sound.wav");
            await File.WriteAllTextAsync(listPath, list, cancellationToken);
            await SpeechTool.RunAsync(ToolPaths.Ffmpeg, SoundArguments(listPath, skip, request.LengthSeconds, soundPath), SpeechTool.TimeLimit(request.LengthSeconds), logger, cancellationToken);

            if (await AskWorkersAsync(request, soundPath, cancellationToken) is { } heard) return heard;
            if (!SpeechTool.IsInstalled) throw new SpeechReaderException("No worker could listen to the audiobook, and this server has no whisper.cpp.");

            var words = await SpeechTool.ListenAsync(request.ModelPath, soundPath, request.Language, request.Model.TimingPreset, request.LengthSeconds, folder, logger, cancellationToken);
            return WhisperOutput.Words(await File.ReadAllBytesAsync(words, cancellationToken), request.StartSeconds);
        }
        catch (SpeechToolException ex)
        {
            throw new SpeechReaderException(ex.Message, ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException || IsUnreadable(ex))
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

    private async Task<IReadOnlyList<SpokenWord>?> AskWorkersAsync(SpeechRequest request, string soundPath, CancellationToken cancellationToken)
    {
        if (workers is null) return null;
        var model = request.Model;
        var work = new ListeningWork(soundPath, request.LengthSeconds, request.ModelPath, new SpeechModelFile(model.FileName, model.SizeBytes, model.Sha256, model.TimingPreset), request.Language);
        if (await workers.ListenAsync(work, cancellationToken) is not { } json) return null;
        try
        {
            return WhisperOutput.Words(json, request.StartSeconds);
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            logger.LogWarning(ex, "A worker sent words that can't be read, so this server listens itself.");
            return null;
        }
    }

    private static bool IsUnreadable(Exception ex) => ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException;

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
