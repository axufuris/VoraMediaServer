using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Vora.Transcoding;

namespace Vora.Application.Streaming;

public static class ProfileSevenConversion
{
    public const int ConvertedProfile = 8;
    private const string ProfileEightOneMode = """{"mode":2}""";
    private static readonly TimeSpan RunLimit = TimeSpan.FromSeconds(30);
    private static readonly Lazy<Task<bool>> ToolRuns = new(() => VersionAnswersAsync(ToolPaths.DoviTool));

    public static Task<bool> ToolRunsAsync() => ToolRuns.Value;

    public static bool Converts(DolbyVisionConfiguration? source) => source is { Profile: 7 };

    public static DolbyVisionConfiguration Delivered(DolbyVisionConfiguration source) =>
        Converts(source) ? source with { Profile = ConvertedProfile, Compatibility = 1, EnhancementLayerPresent = false, BaseLayerPresent = true, RpuPresent = true } : source;

    public static async Task<byte[]?> ConvertAsync(byte[] init, byte[] segment, string workDirectory, ILogger logger, CancellationToken cancellationToken)
    {
        if (CarriedRpus(init, segment) is not { } carried) return null;
        if (carried.Count == 0) return WithConvertedRpus(init, segment, carried);

        var input = Path.Combine(workDirectory, "profile7.rpu");
        var edit = Path.Combine(workDirectory, "profile81.json");
        var output = Path.Combine(workDirectory, "profile81.rpu");
        await File.WriteAllBytesAsync(input, DolbyVisionRpus.RpuFile(carried), cancellationToken);
        await File.WriteAllTextAsync(edit, ProfileEightOneMode, cancellationToken);
        if (!await RunAsync(["editor", "-i", input, "-j", edit, "-o", output], logger, cancellationToken) || !File.Exists(output)) return null;

        var converted = DolbyVisionRpus.ReadRpuFile(await File.ReadAllBytesAsync(output, cancellationToken));
        if (converted.Count != carried.Count)
        {
            logger.LogWarning("dovi_tool returned {Converted} RPUs for the {Carried} it was given.", converted.Count, carried.Count);
            return null;
        }
        return WithConvertedRpus(init, segment, converted);
    }

    public static IReadOnlyList<byte[]>? CarriedRpus(byte[] init, byte[] segment)
    {
        if (FragmentedMp4Init.HevcTrackOf(init) is not { } track) return null;
        if (FragmentedMp4Samples.TrackSamples(segment, track.TrackId) is not { } samples) return null;
        return [.. samples.Select(sample => DolbyVisionRpus.RpuOf(sample.Span, track.NalLengthSize)).OfType<byte[]>()];
    }

    public static byte[]? WithConvertedRpus(byte[] init, byte[] segment, IReadOnlyList<byte[]> converted)
    {
        if (FragmentedMp4Init.HevcTrackOf(init) is not { } track) return null;
        if (FragmentedMp4Samples.TrackSamples(segment, track.TrackId) is not { } samples) return null;
        var carried = samples.Select(sample => DolbyVisionRpus.RpuOf(sample.Span, track.NalLengthSize) is not null).ToList();
        if (carried.Count(has => has) != converted.Count) return null;

        int next = 0;
        return Rewrite(segment, track, samples, [.. carried.Select(has => has ? converted[next++] : null)]);
    }

    public static byte[]? WithoutDolbyVision(byte[] init, byte[] segment)
    {
        if (FragmentedMp4Init.HevcTrackOf(init) is not { } track) return null;
        if (FragmentedMp4Samples.TrackSamples(segment, track.TrackId) is not { } samples) return null;
        return Rewrite(segment, track, samples, [.. samples.Select(_ => (byte[]?)null)]);
    }

    private static byte[]? Rewrite(byte[] segment, HevcTrack track, IReadOnlyList<ReadOnlyMemory<byte>> samples, IReadOnlyList<byte[]?> rpus)
    {
        var rewritten = new List<byte[]>(samples.Count);
        for (int i = 0; i < samples.Count; i++)
        {
            if (DolbyVisionRpus.WithRpu(samples[i].Span, track.NalLengthSize, rpus[i]) is not { } sample) return null;
            rewritten.Add(sample);
        }
        return FragmentedMp4Samples.WithTrackSamples(segment, track.TrackId, rewritten);
    }

    private static async Task<bool> RunAsync(IReadOnlyList<string> arguments, ILogger logger, CancellationToken cancellationToken)
    {
        var info = new ProcessStartInfo { FileName = ToolPaths.DoviTool, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(info);
            if (process is null) return false;
            var output = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var error = process.StandardError.ReadToEndAsync(cancellationToken);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(RunLimit);
            try
            {
                await process.WaitForExitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                cancellationToken.ThrowIfCancellationRequested();
                logger.LogWarning("Converting Dolby Vision profile 7 to 8.1 took longer than {Seconds}s.", RunLimit.TotalSeconds);
                return false;
            }

            await output;
            if (process.ExitCode == 0) return true;
            logger.LogWarning("dovi_tool could not convert Dolby Vision profile 7 to 8.1 (exit {Code}): {Error}", process.ExitCode, (await error).Trim());
            return false;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not run dovi_tool to convert Dolby Vision profile 7 to 8.1.");
            return false;
        }
    }

    private static async Task<bool> VersionAnswersAsync(string tool)
    {
        var info = new ProcessStartInfo { FileName = tool, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        info.ArgumentList.Add("--version");
        try
        {
            using var process = Process.Start(info);
            if (process is null) return false;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await process.WaitForExitAsync(limit.Token);
            await Task.WhenAll(output, error);
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or OperationCanceledException or IOException)
        {
            return false;
        }
    }
}
