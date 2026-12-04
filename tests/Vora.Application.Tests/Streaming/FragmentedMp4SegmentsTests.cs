using System.Diagnostics;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Streaming;
using Xunit;

namespace Vora.Application.Tests.Streaming;

public class FragmentedMp4SegmentsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vora-fmp4-" + Guid.NewGuid().ToString("N"));

    public FragmentedMp4SegmentsTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch (IOException) { }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task A_finished_HEVC_segment_becomes_an_hvc1_init_segment_and_a_media_segment()
    {
        var id = Guid.NewGuid();
        var transportStream = Path.Combine(_directory, $"{id}_2.ts");
        Assert.SkipUnless(await EncodeHevcTransportStreamAsync(transportStream), "ffmpeg with libx265 is not available.");

        var log = new CollectingLogger();
        var packaged = await FragmentedMp4Segments.EnsureAsync(_directory, id, 2, log, CancellationToken.None);

        packaged.Should().BeTrue(string.Join(" | ", log.Messages));
        File.Exists(Path.Combine(_directory, FragmentedMp4Segments.InitFileName(id))).Should().BeTrue();
        File.Exists(Path.Combine(_directory, FragmentedMp4Segments.SegmentFileName(id, 2))).Should().BeTrue();
        Directory.EnumerateDirectories(_directory).Should().BeEmpty("the work folder is removed");

        var joined = Path.Combine(_directory, "joined.mp4");
        await using (var output = File.Create(joined))
        {
            foreach (var part in new[] { FragmentedMp4Segments.InitFileName(id), FragmentedMp4Segments.SegmentFileName(id, 2) })
            {
                await using var input = File.OpenRead(Path.Combine(_directory, part));
                await input.CopyToAsync(output);
            }
        }
        var tags = await RunAsync("ffprobe", "-v", "error", "-show_entries", "stream=codec_name,codec_tag_string", "-of", "csv=p=0", joined);
        tags.Should().Contain("hevc,hvc1").And.Contain("aac,mp4a");
    }

    [Fact]
    public async Task A_segment_that_is_not_on_disk_is_not_packaged()
    {
        var packaged = await FragmentedMp4Segments.EnsureAsync(_directory, Guid.NewGuid(), 0, NullLogger.Instance, CancellationToken.None);

        packaged.Should().BeFalse();
    }

    private sealed class CollectingLogger : ILogger
    {
        public List<string> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => Messages.Add(formatter(state, exception));
    }

    private static async Task<bool> EncodeHevcTransportStreamAsync(string path)
    {
        try
        {
            var output = await RunAsync("ffmpeg", "-hide_banner", "-loglevel", "error", "-y",
                "-f", "lavfi", "-i", "testsrc=size=320x180:rate=24:duration=2",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
                "-c:v", "libx265", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "-x265-params", "keyint=24:log-level=none",
                "-c:a", "aac", "-f", "mpegts", path);
            return File.Exists(path) && new FileInfo(path).Length > 0 && !output.Contains("Unknown encoder");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return false;
        }
    }

    private static async Task<string> RunAsync(string fileName, params string[] arguments)
    {
        var info = new ProcessStartInfo { FileName = fileName, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var argument in arguments) info.ArgumentList.Add(argument);
        using var process = Process.Start(info)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return await output + await error;
    }
}
