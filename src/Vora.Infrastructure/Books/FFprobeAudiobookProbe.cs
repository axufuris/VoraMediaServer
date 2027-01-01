using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Scanning;
using Vora.Infrastructure.Processes;
using Vora.Transcoding;

namespace Vora.Infrastructure.Books;

public sealed class FFprobeAudiobookProbe(ILogger<FFprobeAudiobookProbe> logger) : IAudiobookProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(2);

    private static readonly string[] Arguments = ["-v", "error", "-print_format", "json", "-show_format", "-show_chapters", "-show_streams", "-select_streams", "a"];

    public async Task<AudiobookFileFacts?> ReadAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffprobe,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in Arguments) start.ArgumentList.Add(argument);
        start.ArgumentList.Add(filePath);

        try
        {
            using var process = Process.Start(start);
            if (process == null) return null;

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Timeout);
            string json;
            try
            {
                json = await process.StandardOutput.ReadToEndAsync(limit.Token);
            }
            finally
            {
                await process.WaitForExitWithTimeoutAsync(limit.IsCancellationRequested ? TimeSpan.Zero : Timeout, logger, CancellationToken.None);
            }
            return Parse(json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not read the audio in {FilePath}.", filePath);
            return null;
        }
    }

    internal static AudiobookFileFacts? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (!root.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0) return null;

        var stream = streams[0];
        var format = root.TryGetProperty("format", out var found) ? found : default;
        var duration = Number(format, "duration") ?? Number(stream, "duration");
        if (duration == null) return null;

        return new AudiobookFileFacts(
            duration.Value,
            Text(stream, "codec_name"),
            stream.TryGetProperty("channels", out var channels) && channels.TryGetInt32(out var count) ? count : null,
            (long?)(Number(format, "bit_rate") ?? Number(stream, "bit_rate")),
            root.TryGetProperty("chapters", out var chapters) ? chapters.EnumerateArray().Select(Chapter).OfType<AudioChapter>().ToList() : []);
    }

    private static AudioChapter? Chapter(JsonElement chapter) =>
        Number(chapter, "start_time") is { } start && Number(chapter, "end_time") is { } end
            ? new AudioChapter(start, end, chapter.TryGetProperty("tags", out var tags) ? Text(tags, "title") : null)
            : null;

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value.GetString() : null;

    private static double? Number(JsonElement element, string name) =>
        double.TryParse(Text(element, name), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number : null;
}
