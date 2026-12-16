using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Transcoding;

namespace Vora.Application.Iptv;

public sealed record LiveSegmentPart(byte[] Data, byte[]? Initialization = null);

public interface ILiveSegmentRemuxer
{
    Task<byte[]?> ToTransportStreamAsync(LiveSegmentPart video, LiveSegmentPart? audio, CancellationToken cancellationToken = default);
}

public sealed class FfmpegSegmentRemuxer : ILiveSegmentRemuxer
{
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(15);

    private readonly ILogger<FfmpegSegmentRemuxer> _logger;

    public FfmpegSegmentRemuxer(ILogger<FfmpegSegmentRemuxer> logger)
    {
        _logger = logger;
    }

    public async Task<byte[]?> ToTransportStreamAsync(LiveSegmentPart video, LiveSegmentPart? audio, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(Path.GetTempPath(), "vora-live-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var arguments = new List<string> { "-hide_banner", "-nostats", "-loglevel", "error", "-copyts" };
            arguments.AddRange(["-i", await WriteAsync(folder, "video", video, cancellationToken)]);
            if (audio is null)
            {
                arguments.AddRange(["-map", "0:v:0", "-map", "0:a:0?"]);
            }
            else
            {
                if (PackedAudio.StartTicks(audio.Data) is { } start)
                {
                    arguments.AddRange(["-itsoffset", (start / (double)TransportStreamJoiner.ClockRate).ToString("0.######", CultureInfo.InvariantCulture)]);
                }
                arguments.AddRange(["-i", await WriteAsync(folder, "audio", audio, cancellationToken), "-map", "0:v:0", "-map", "1:a:0"]);
            }
            arguments.AddRange(["-c", "copy", "-f", "mpegts", "-mpegts_copyts", "1", "pipe:1"]);
            return await RunAsync(arguments, cancellationToken);
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _logger.LogDebug("Could not remove the live segment folder {Folder}.", folder);
            }
        }
    }

    private static async Task<string> WriteAsync(string folder, string name, LiveSegmentPart part, CancellationToken cancellationToken)
    {
        var file = Path.Combine(folder, name);
        await using var stream = File.Create(file);
        if (part.Initialization is { } initialization) await stream.WriteAsync(initialization, cancellationToken);
        await stream.WriteAsync(part.Data, cancellationToken);
        return file;
    }

    private async Task<byte[]?> RunAsync(List<string> arguments, CancellationToken cancellationToken)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(ToolPaths.Ffmpeg)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        foreach (var argument in arguments) process.StartInfo.ArgumentList.Add(argument);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(RunLimit);
        try
        {
            process.Start();
        }
        catch (Win32Exception ex)
        {
            _logger.LogWarning("FFmpeg could not be started to remux a live segment ({Error}).", ex.Message);
            return null;
        }

        try
        {
            var errors = process.StandardError.ReadToEndAsync(limit.Token);
            using var output = new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(output, limit.Token);
            await process.WaitForExitAsync(limit.Token);
            if (process.ExitCode == 0) return output.ToArray();

            _logger.LogDebug("FFmpeg could not remux a live segment: {Error}", await errors);
            return null;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogDebug("FFmpeg took too long to remux a live segment.");
            return null;
        }
        finally
        {
            try
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                _logger.LogDebug("FFmpeg had already exited.");
            }
        }
    }
}

public static class PackedAudio
{
    private const string TimestampOwner = "com.apple.streaming.transportStreamTimestamp";
    private const int HeaderLength = 10;
    private const long TimestampMask = (1L << 33) - 1;

    public static long? StartTicks(byte[] data)
    {
        if (data.Length < HeaderLength || data[0] != 'I' || data[1] != 'D' || data[2] != '3') return null;

        var version = data[3];
        var end = Math.Min(data.Length, HeaderLength + Syncsafe(data, 6));
        var at = HeaderLength;
        if ((data[5] & 0x40) != 0) at += version == 4 ? Syncsafe(data, at) : BigEndian(data, at) + 4;

        while (at + HeaderLength <= end)
        {
            var frameSize = version == 4 ? Syncsafe(data, at + 4) : BigEndian(data, at + 4);
            var body = at + HeaderLength;
            if (frameSize <= 0 || body + frameSize > end) return null;

            if (Encoding.ASCII.GetString(data, at, 4) == "PRIV")
            {
                var zero = Array.IndexOf(data, (byte)0, body, frameSize);
                if (zero > body && body + frameSize - (zero + 1) >= 8 && Encoding.ASCII.GetString(data, body, zero - body) == TimestampOwner)
                {
                    long value = 0;
                    for (var index = 0; index < 8; index++) value = (value << 8) | data[zero + 1 + index];
                    return value & TimestampMask;
                }
            }
            at = body + frameSize;
        }
        return null;
    }

    private static int Syncsafe(byte[] data, int at) =>
        at + 4 > data.Length ? 0 : ((data[at] & 0x7F) << 21) | ((data[at + 1] & 0x7F) << 14) | ((data[at + 2] & 0x7F) << 7) | (data[at + 3] & 0x7F);

    private static int BigEndian(byte[] data, int at) =>
        at + 4 > data.Length ? 0 : (data[at] << 24) | (data[at + 1] << 16) | (data[at + 2] << 8) | data[at + 3];
}
