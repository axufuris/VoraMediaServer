using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Vora.Application.Books.Files;
using Vora.Application.Comics;
using Vora.Transcoding;

namespace Vora.Infrastructure.Comics;

public sealed class FFmpegAvifDecoder(ILogger<FFmpegAvifDecoder> logger) : IAvifDecoder
{
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(30);

    public async Task<byte[]> ToPngAsync(byte[] picture, long maxPixels, CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(Path.GetTempPath(), $"vora-{Guid.NewGuid():N}.avif");
        try
        {
            await File.WriteAllBytesAsync(path, picture, cancellationToken);
            return await RunAsync(path, maxPixels, cancellationToken);
        }
        finally
        {
            Delete(path);
        }
    }

    private static string[] Arguments(string path, long maxPixels) =>
    [
        "-hide_banner", "-nostdin", "-loglevel", "error",
        "-protocol_whitelist", "file", "-threads", "2", "-max_pixels", maxPixels.ToString(CultureInfo.InvariantCulture),
        "-f", "mov", "-i", path,
        "-map", "0:v:0", "-frames:v", "1", "-pix_fmt", "rgb24", "-c:v", "png", "-compression_level", "1",
        "-f", "image2pipe", "pipe:1"
    ];

    private async Task<byte[]> RunAsync(string path, long maxPixels, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var argument in Arguments(path, maxPixels)) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            throw new BookFileException(BookFileProblem.Unsupported, "Vora can't draw AVIF pages without FFmpeg.", ex);
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeLimit);
        try
        {
            using var output = new MemoryStream();
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            await process.StandardOutput.BaseStream.CopyToAsync(output, limit.Token);
            var said = await errors;
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode == 0 && output.Length > 0) return output.ToArray();

            logger.LogDebug("FFmpeg could not draw an AVIF page: {Errors}", said);
            throw new BookFileException(BookFileProblem.Damaged, "The page's AVIF picture can't be drawn.");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new BookFileException(BookFileProblem.TooLarge, "The page's AVIF picture took longer to draw than Vora allows.");
        }
        finally
        {
            Kill(process);
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            if (process.HasExited) return;
            process.Kill(entireProcessTree: true);
            process.WaitForExit(TimeSpan.FromSeconds(5));
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
        }
    }

    private void Delete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogDebug(ex, "Could not remove {Path}.", path);
        }
    }
}
