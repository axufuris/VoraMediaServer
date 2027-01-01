using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Vora.Application.Voices;
using Vora.Transcoding;

namespace Vora.Infrastructure.Voices;

public sealed class FFmpegVoiceEncoder : IVoiceEncoder
{
    private static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(60);

    public async Task<byte[]> ToMp3Async(float[] samples, int samplesPerSecond, CancellationToken cancellationToken = default)
    {
        var start = new ProcessStartInfo
        {
            FileName = ToolPaths.Ffmpeg,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        string[] arguments =
        [
            "-hide_banner", "-loglevel", "quiet", "-f", "f32le", "-ar", samplesPerSecond.ToString(CultureInfo.InvariantCulture), "-ac", "1", "-i", "pipe:0",
            "-c:a", "libmp3lame", "-b:a", "64k", "-f", "mp3", "pipe:1"
        ];
        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = start };
        process.Start();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeLimit);
        try
        {
            using var output = new MemoryStream();
            var reading = process.StandardOutput.BaseStream.CopyToAsync(output, limit.Token);
            await process.StandardInput.BaseStream.WriteAsync(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), limit.Token);
            process.StandardInput.Close();
            await reading;
            await process.WaitForExitAsync(limit.Token);
            return process.ExitCode == 0 && output.Length > 0 ? output.ToArray() : throw new InvalidOperationException("FFmpeg could not encode the spoken text.");
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
        }
    }
}
